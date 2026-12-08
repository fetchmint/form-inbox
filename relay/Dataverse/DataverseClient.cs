using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace FormInbox.Relay.Dataverse;

public sealed class DataverseOptions
{
    /// <summary>Environment URL, e.g. https://contoso.crm4.dynamics.com (setting <c>Dataverse__Url</c>).</summary>
    public Uri? Url { get; set; }

    public int MaxAttempts { get; set; } = 4;
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>A longer Retry-After isn't waited out here: the queue redelivers the message later.</summary>
    public TimeSpan MaxRetryAfter { get; set; } = TimeSpan.FromSeconds(30);

    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;
}

public enum WriteOutcome
{
    Done,
    /// <summary>Create-only write (If-None-Match: *) found an existing row.</summary>
    AlreadyExists,
    /// <summary>Update (If-Match: etag) lost a race: the row changed since it was read.</summary>
    Conflict,
    NotFound,
}

/// <summary>
/// The handful of Dataverse Web API calls the relay makes: plain HttpClient plus a managed-identity token.
/// Transient failures (429 honouring Retry-After, 5xx, timeouts, network errors) are retried with backoff and
/// then surface as a transient <see cref="DataverseException"/> so the queue redelivers the message.
/// </summary>
public sealed class DataverseClient
{
    private readonly HttpClient http;
    private readonly TokenCredential credential;
    private readonly DataverseOptions options;
    private readonly ILogger logger;
    private readonly SemaphoreSlim tokenLock = new(1, 1);
    private AccessToken token;

    public DataverseClient(HttpClient http, TokenCredential credential, DataverseOptions options, ILogger<DataverseClient> logger)
    {
        this.http = http;
        this.credential = credential;
        this.options = options;
        this.logger = logger;
    }

    public static DataverseClient FromConfiguration(IConfiguration config, ILogger<DataverseClient> logger)
    {
        var options = new DataverseOptions
        {
            Url = Uri.TryCreate(config["Dataverse:Url"], UriKind.Absolute, out var url) ? url : null,
        };
        var http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            Timeout = TimeSpan.FromSeconds(100),
        };
        return new DataverseClient(http, Credentials.Create(config["AZURE_CLIENT_ID"]), options, logger);
    }

    private Uri Environment => options.Url ?? throw new InvalidOperationException("The setting Dataverse__Url is missing.");

    private Uri ApiBase => new(Environment.GetLeftPart(UriPartial.Authority) + "/api/data/v9.2/");

    /// <summary>GET a single row; null on 404.</summary>
    public async Task<JsonObject?> GetAsync(string relativeUrl, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, relativeUrl, null, null, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureSuccessAsync(response, ct);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))?.AsObject();
    }

    /// <summary>GET a collection (<c>entityset?$select=...&amp;$filter=...</c>).</summary>
    public async Task<IReadOnlyList<JsonObject>> QueryAsync(string relativeUrl, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, relativeUrl, null, null, ct);
        await EnsureSuccessAsync(response, ct);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
        return body?["value"]?.AsArray().OfType<JsonObject>().ToList() ?? [];
    }

    /// <summary>Create-only upsert: <c>PATCH set(id)</c> with <c>If-None-Match: *</c>. 412 means it already exists.</summary>
    public async Task<WriteOutcome> CreateAsync(string entitySet, Guid id, JsonObject body, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Patch, $"{OData.Name(entitySet)}({id:D})", body.ToJsonString(), ("If-None-Match", "*"), ct);
        if (response.StatusCode == HttpStatusCode.PreconditionFailed) return WriteOutcome.AlreadyExists;
        await EnsureSuccessAsync(response, ct);
        return WriteOutcome.Done;
    }

    /// <summary>Update-only: <c>PATCH set(id)</c> with <c>If-Match: etag</c>. 412 means the row changed since it was read.</summary>
    public async Task<WriteOutcome> UpdateAsync(string entitySet, Guid id, JsonObject body, string etag, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Patch, $"{OData.Name(entitySet)}({id:D})", body.ToJsonString(), ("If-Match", etag), ct);
        if (response.StatusCode == HttpStatusCode.PreconditionFailed) return WriteOutcome.Conflict;
        if (response.StatusCode == HttpStatusCode.NotFound) return WriteOutcome.NotFound;
        await EnsureSuccessAsync(response, ct);
        return WriteOutcome.Done;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string relativeUrl, string? json, (string Name, string Value)? condition, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            HttpResponseMessage? response = null;
            Exception? failure = null;
            try
            {
                using var request = new HttpRequestMessage(method, new Uri(ApiBase, relativeUrl));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetTokenAsync(ct));
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                request.Headers.Add("OData-MaxVersion", "4.0");
                request.Headers.Add("OData-Version", "4.0");
                if (condition is { } c) request.Headers.TryAddWithoutValidation(c.Name, c.Value);
                if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                response = await http.SendAsync(request, ct);
            }
            catch (HttpRequestException ex)
            {
                failure = ex;
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                failure = ex; // HttpClient timeout
            }

            if (response is not null && !IsTransient(response.StatusCode)) return response;

            var status = (int?)response?.StatusCode;
            var delay = RetryDelay(response, attempt);
            response?.Dispose();
            if (attempt >= options.MaxAttempts || delay > options.MaxRetryAfter)
            {
                throw new DataverseException(status, failure?.GetType().Name ?? "Transient", isTransient: true, detail: null);
            }

            logger.DataverseRetry(attempt, status ?? 0, (long)delay.TotalMilliseconds);
            await options.Delay(delay, ct);
        }
    }

    private static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout || (int)status >= 500;

    private TimeSpan RetryDelay(HttpResponseMessage? response, int attempt)
    {
        if (response?.StatusCode == HttpStatusCode.TooManyRequests && response.Headers.RetryAfter is { } retryAfter)
        {
            var wait = retryAfter.Delta ?? (retryAfter.Date - DateTimeOffset.UtcNow) ?? TimeSpan.Zero;
            return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
        }

        var backoff = options.BaseDelay * Math.Pow(2, attempt - 1);
        return backoff * (1 + Random.Shared.NextDouble() * 0.25);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        string? code = null, message = null;
        try
        {
            var error = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))?["error"];
            code = (string?)error?["code"];
            message = (string?)error?["message"];
        }
        catch (System.Text.Json.JsonException)
        {
            // Not an OData error body; the status code says enough.
        }

        if (message is { Length: > 1000 }) message = message[..1000];
        throw new DataverseException((int)response.StatusCode, code, isTransient: false, detail: message);
    }

    private async Task<string> GetTokenAsync(CancellationToken ct)
    {
        if (token.ExpiresOn > DateTimeOffset.UtcNow.AddMinutes(5)) return token.Token;
        await tokenLock.WaitAsync(ct);
        try
        {
            if (token.ExpiresOn <= DateTimeOffset.UtcNow.AddMinutes(5))
            {
                var scope = Environment.GetLeftPart(UriPartial.Authority) + "/.default";
                token = await credential.GetTokenAsync(new TokenRequestContext([scope]), ct);
            }

            return token.Token;
        }
        finally
        {
            tokenLock.Release();
        }
    }
}
