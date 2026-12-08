using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Azure.Core;
using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Specialized;
using Azure.Storage.Queues;
using FormInbox.Relay.Dataverse;
using FormInbox.Relay.Intake;
using FormInbox.Relay.Processing;
using FormInbox.Relay.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace FormInbox.Relay.Tests;

/// <summary>
/// The relay wired to Azurite (127.0.0.1:10400-10402, its own containers per test) and a fake Dataverse.
/// </summary>
public sealed class TestRelay : IAsyncDisposable
{
    public const string AzuriteConnection =
        "DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;" +
        "AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;" +
        "BlobEndpoint=http://127.0.0.1:10400/devstoreaccount1;QueueEndpoint=http://127.0.0.1:10401/devstoreaccount1;" +
        "TableEndpoint=http://127.0.0.1:10402/devstoreaccount1;";

    public const string Site = "https://www.example.be";
    public const string FormKey = "k7Qm2xP9aB3d"; // gitleaks:allow (test value)
    public const string ApiKey = "test-api-key-0123456789"; // gitleaks:allow (test value)

    public static readonly Guid WebFormId = Guid.Parse("6f1c1b8e-1d5a-4c3e-9a51-2b0d7a2c1e01");

    private TestRelay(RelayStorage storage)
    {
        Storage = storage;
        Time = new TestTime();
        Dataverse = new FakeDataverse();
        var client = new DataverseClient(
            new HttpClient(Dataverse),
            new FakeCredential(),
            new DataverseOptions { Url = new Uri("https://contoso.crm4.dynamics.com"), Delay = (_, _) => Task.CompletedTask },
            Logs.CreateLogger<DataverseClient>());
        Intake = new IntakeHandler(new WebFormCache(client, Time), new RateLimiter(storage, Time), storage, Time, Logs.CreateLogger<IntakeHandler>());
        Worker = new SubmissionWorker(storage, client, Logs.CreateLogger<SubmissionWorker>());
        Sweeper = new BlobSweeper(storage, client, Time, Logs.CreateLogger<BlobSweeper>());
    }

    public RelayStorage Storage { get; }
    public TestTime Time { get; }
    public FakeDataverse Dataverse { get; }
    public TestLogs Logs { get; } = new();
    public IntakeHandler Intake { get; }
    public SubmissionWorker Worker { get; }
    public BlobSweeper Sweeper { get; }

    public static async Task<TestRelay> StartAsync(Action<JsonObject>? configureForm = null)
    {
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var names = new StorageNames($"sub{suffix}", $"q{suffix}", $"rate{suffix}", $"state{suffix}");
        var retry = new Action<Azure.Core.RetryOptions>(r => { r.MaxRetries = 0; r.NetworkTimeout = TimeSpan.FromSeconds(5); });
        var blobOptions = new BlobClientOptions(); retry(blobOptions.Retry);
        var queueOptions = new QueueClientOptions { MessageEncoding = QueueMessageEncoding.Base64 }; retry(queueOptions.Retry);
        var tableOptions = new TableClientOptions(); retry(tableOptions.Retry);
        var storage = new RelayStorage(
            new BlobServiceClient(AzuriteConnection, blobOptions),
            new QueueServiceClient(AzuriteConnection, queueOptions),
            new TableServiceClient(AzuriteConnection, tableOptions),
            names);
        try
        {
            await storage.EnsureCreatedAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "Azurite isn't reachable on 127.0.0.1:10400-10402. Start it with `docker compose up -d` from the repository root.", ex);
        }

        var relay = new TestRelay(storage);
        var form = new JsonObject
        {
            ["fmint_webformid"] = WebFormId.ToString(),
            ["fmint_name"] = "Contact form",
            ["fmint_formkey"] = FormKey,
            ["fmint_allowedorigins"] = Site + "\nhttps://booking.example.be:8443",
            ["fmint_allownoorigin"] = false,
            ["fmint_thankyouurl"] = Site + "/thanks",
            ["fmint_errorurl"] = Site + "/oops?lang=nl",
            ["fmint_apikeyhash"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ApiKey))),
            ["statecode"] = 0,
        };
        configureForm?.Invoke(form);
        relay.Dataverse.Put(Schema.WebForms, WebFormId, form);
        return relay;
    }

    /// <summary>A browser post from the allowed site.</summary>
    public Task<RelayResult> PostDirectAsync(HttpContent content, string? origin = Site, string formKey = FormKey, string ip = "203.0.113.7") =>
        PostAsync(formKey, content, headers =>
        {
            if (origin is not null) headers.Origin = origin;
            headers["X-Forwarded-For"] = ip;
        });

    public Task<RelayResult> PostApiAsync(HttpContent content, string? apiKey = ApiKey, string? idempotencyKey = null) =>
        PostAsync(FormKey, content, headers =>
        {
            if (apiKey is not null) headers[IntakeHandler.ApiKeyHeader] = apiKey;
            if (idempotencyKey is not null) headers[IntakeHandler.IdempotencyKeyHeader] = idempotencyKey;
            headers["X-Forwarded-For"] = "198.51.100.20";
        });

    public async Task<RelayResult> PostAsync(string formKey, HttpContent content, Action<IHeaderDictionary> headers)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        var request = context.Request;
        request.Method = "POST";
        request.ContentType = content.Headers.ContentType?.ToString();
        var body = new MemoryStream();
        await content.CopyToAsync(body);
        body.Position = 0;
        request.Body = body;
        request.ContentLength = body.Length;
        headers(request.Headers);
        return await Intake.HandleAsync(request, formKey, CancellationToken.None);
    }

    /// <summary>Takes every message off the queue.</summary>
    public async Task<List<string>> DrainQueueAsync()
    {
        var messages = new List<string>();
        while (true)
        {
            var batch = (await Storage.Queue.ReceiveMessagesAsync(maxMessages: 32)).Value;
            if (batch.Length == 0) return messages;
            foreach (var message in batch)
            {
                messages.Add(message.MessageText);
                await Storage.Queue.DeleteMessageAsync(message.MessageId, message.PopReceipt);
            }
        }
    }

    /// <summary>Runs the worker for every queued message, like the queue trigger (without redelivery).</summary>
    public async Task ProcessQueueAsync()
    {
        foreach (var message in await DrainQueueAsync()) await Worker.ProcessAsync(message, CancellationToken.None);
    }

    public async Task<List<string>> BlobNamesAsync()
    {
        var names = new List<string>();
        await foreach (var blob in Storage.Submissions.GetBlobsAsync()) names.Add(blob.Name);
        return names;
    }

    public async ValueTask DisposeAsync()
    {
        await Storage.Submissions.DeleteIfExistsAsync();
        await Storage.Submissions.GetParentBlobServiceClient().GetBlobContainerClient(Storage.Names.State).DeleteIfExistsAsync();
        await Storage.Queue.DeleteIfExistsAsync();
        await Storage.RateLimits.DeleteAsync();
    }
}

public sealed class TestTime : TimeProvider
{
    public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Collects log events so tests can check event names (and that no values leak into logs).</summary>
public sealed class TestLogs
{
    private readonly List<(LogLevel Level, string EventName, string Message)> entries = [];

    public IReadOnlyList<(LogLevel Level, string EventName, string Message)> Entries
    {
        get { lock (entries) return entries.ToList(); }
    }

    public ILogger<T> CreateLogger<T>() => new Logger<T>(this);

    private void Add(LogLevel level, EventId id, string message)
    {
        lock (entries) entries.Add((level, id.Name ?? "", message));
    }

    private sealed class Logger<T>(TestLogs logs) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            logs.Add(logLevel, eventId, formatter(state, exception));
    }
}
