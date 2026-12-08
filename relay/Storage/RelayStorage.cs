using System.Security.Cryptography;
using System.Text.Json;
using Azure;
using Azure.Core;
using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Queues;
using Microsoft.Extensions.Configuration;

namespace FormInbox.Relay.Storage;

/// <summary>Container, queue and table names. Fixed in production; tests use their own.</summary>
public sealed record StorageNames(
    string Submissions = "submissions",
    string Queue = RelayStorage.QueueName,
    string RateLimits = "ratelimits",
    string State = "relay-state");

/// <summary>Blob (submissions and files), queue (pointers) and table (rate counters) in the one storage account.</summary>
public sealed class RelayStorage
{
    public const string QueueName = "submissions";
    private const string ConnectionSetting = "AzureWebJobsStorage";
    private const string EnvelopeFileName = "envelope.json";

    private readonly BlobContainerClient state;
    private volatile bool created;
    private byte[]? salt;

    public RelayStorage(BlobServiceClient blobs, QueueServiceClient queues, TableServiceClient tables, StorageNames? names = null)
    {
        Names = names ?? new StorageNames();
        Submissions = blobs.GetBlobContainerClient(Names.Submissions);
        state = blobs.GetBlobContainerClient(Names.State);
        Queue = queues.GetQueueClient(Names.Queue);
        RateLimits = tables.GetTableClient(Names.RateLimits);
    }

    public StorageNames Names { get; }
    public BlobContainerClient Submissions { get; }
    public QueueClient Queue { get; }
    public TableClient RateLimits { get; }

    /// <summary>
    /// Locally the <c>AzureWebJobsStorage</c> connection string (Azurite). In Azure identity-based settings only:
    /// <c>AzureWebJobsStorage__blobServiceUri</c>, <c>__queueServiceUri</c>, <c>__tableServiceUri</c>,
    /// <c>__credential=managedidentity</c> and <c>__clientId</c>. No connection strings or keys.
    /// </summary>
    public static RelayStorage FromConfiguration(IConfiguration config)
    {
        // The Functions queue trigger expects base64 messages by default.
        var queueOptions = new QueueClientOptions { MessageEncoding = QueueMessageEncoding.Base64 };
        var connectionString = config[ConnectionSetting];
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            return new RelayStorage(new BlobServiceClient(connectionString), new QueueServiceClient(connectionString, queueOptions), new TableServiceClient(connectionString));
        }

        var section = config.GetSection(ConnectionSetting);
        TokenCredential credential = Credentials.Create(section["clientId"] ?? config["AZURE_CLIENT_ID"]);
        Uri Endpoint(string key) => Uri.TryCreate(section[key], UriKind.Absolute, out var uri)
            ? uri
            : throw new InvalidOperationException($"Set {ConnectionSetting}__{key} (or {ConnectionSetting} locally).");
        return new RelayStorage(
            new BlobServiceClient(Endpoint("blobServiceUri"), credential),
            new QueueServiceClient(Endpoint("queueServiceUri"), credential, queueOptions),
            new TableServiceClient(Endpoint("tableServiceUri"), credential));
    }

    public async Task EnsureCreatedAsync(CancellationToken ct)
    {
        if (created) return;
        await Task.WhenAll(
            Submissions.CreateIfNotExistsAsync(cancellationToken: ct),
            state.CreateIfNotExistsAsync(cancellationToken: ct),
            Queue.CreateIfNotExistsAsync(cancellationToken: ct),
            RateLimits.CreateIfNotExistsAsync(ct));
        created = true;
    }

    public BlobClient FileBlob(Guid submissionId, int index) => Submissions.GetBlobClient($"{submissionId:D}/file-{index}");

    public BlobClient EnvelopeBlob(Guid submissionId) => Submissions.GetBlobClient($"{submissionId:D}/{EnvelopeFileName}");

    public string EnvelopePath(Guid submissionId) => $"{Names.Submissions}/{submissionId:D}/{EnvelopeFileName}";

    /// <summary>The submission id of an envelope blob name, or null for any other blob.</summary>
    public static Guid? SubmissionIdOfEnvelope(string blobName) =>
        blobName.EndsWith("/" + EnvelopeFileName, StringComparison.Ordinal)
        && Guid.TryParse(blobName.AsSpan(0, blobName.Length - EnvelopeFileName.Length - 1), out var id) ? id : null;

    public async Task WriteEnvelopeAsync(Envelope envelope, CancellationToken ct) =>
        await EnvelopeBlob(envelope.SubmissionId).UploadAsync(BinaryData.FromObjectAsJson(envelope, RelayJson.Options), overwrite: true, ct);

    public async Task<bool> EnvelopeExistsAsync(Guid submissionId, CancellationToken ct) =>
        (await EnvelopeBlob(submissionId).ExistsAsync(ct)).Value;

    public async Task<Envelope?> ReadEnvelopeAsync(Guid submissionId, CancellationToken ct)
    {
        try
        {
            var result = await EnvelopeBlob(submissionId).DownloadContentAsync(ct);
            return result.Value.Content.ToObjectFromJson<Envelope>(RelayJson.Options);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task<byte[]?> ReadFileAsync(Guid submissionId, int index, CancellationToken ct)
    {
        try
        {
            return (await FileBlob(submissionId, index).DownloadContentAsync(ct)).Value.Content.ToArray();
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task EnqueueAsync(Guid submissionId, string formKey, DateTimeOffset createdUtc, CancellationToken ct)
    {
        var message = new PointerMessage(submissionId, formKey, EnvelopePath(submissionId), createdUtc);
        await Queue.SendMessageAsync(JsonSerializer.Serialize(message, RelayJson.Options), ct);
    }

    /// <summary>Deletes the envelope and every file of a submission.</summary>
    public async Task DeleteSubmissionAsync(Guid submissionId, CancellationToken ct)
    {
        await foreach (var blob in Submissions.GetBlobsAsync(new GetBlobsOptions { Prefix = $"{submissionId:D}/" }, ct))
        {
            await Submissions.DeleteBlobIfExistsAsync(blob.Name, cancellationToken: ct);
        }
    }

    /// <summary>Random salt for hashing client IPs, created on first use and kept in a blob.</summary>
    public async Task<byte[]> GetSaltAsync(CancellationToken ct)
    {
        if (salt is not null) return salt;
        await EnsureCreatedAsync(ct);
        var blob = state.GetBlobClient("ratelimit-salt");
        try
        {
            return salt = (await blob.DownloadContentAsync(ct)).Value.Content.ToArray();
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
        }

        var fresh = RandomNumberGenerator.GetBytes(32);
        try
        {
            await blob.UploadAsync(new BinaryData(fresh), new BlobUploadOptions { Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All } }, ct);
            return salt = fresh;
        }
        catch (RequestFailedException ex) when (ex.Status is 409 or 412)
        {
            // Another instance won the race; use its salt.
            return salt = (await blob.DownloadContentAsync(ct)).Value.Content.ToArray();
        }
    }
}
