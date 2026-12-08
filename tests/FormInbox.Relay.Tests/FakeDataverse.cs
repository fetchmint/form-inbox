using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FormInbox.Relay.Tests;

/// <summary>
/// An in-memory Dataverse Web API: keeps rows per entity set, honours If-None-Match/If-Match, records every
/// request and can be told to fail.
/// </summary>
public sealed partial class FakeDataverse : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, Row>> tables = new();
    private readonly List<Failure> failures = [];
    private readonly object gate = new();

    private sealed class Row(JsonObject data)
    {
        public JsonObject Data { get; set; } = data;
        public int Version { get; set; } = 1;
        public string ETag => $"W/\"{Version}\"";
    }

    private sealed class Failure(Func<HttpRequestMessage, bool> when, int remaining, HttpStatusCode status, string? message, string? retryAfter)
    {
        public Func<HttpRequestMessage, bool> When { get; } = when;
        public int Remaining { get; set; } = remaining;
        public HttpStatusCode Status { get; } = status;
        public string? Message { get; } = message;
        public string? RetryAfter { get; } = retryAfter;
    }

    public List<string> Requests { get; } = [];

    /// <summary>The next <paramref name="count"/> matching requests fail with <paramref name="status"/>.</summary>
    public void Fail(int count, HttpStatusCode status = HttpStatusCode.ServiceUnavailable, Func<HttpRequestMessage, bool>? when = null, string? retryAfter = null, string? message = null)
    {
        lock (gate) failures.Add(new Failure(when ?? (_ => true), count, status, message, retryAfter));
    }

    /// <summary>Every matching request is refused for good, with an OData error message.</summary>
    public void Refuse(Func<HttpRequestMessage, bool> when, HttpStatusCode status, string message) =>
        Fail(int.MaxValue, status, when, message: message);

    public static Func<HttpRequestMessage, bool> To(string entitySet, string? method = null) =>
        r => r.RequestUri!.AbsolutePath.Contains("/" + entitySet, StringComparison.Ordinal) && (method is null || r.Method.Method == method);

    public void Put(string entitySet, Guid id, JsonObject data) => Table(entitySet)[id] = new Row(data);

    public JsonObject? Get(string entitySet, Guid id) => Table(entitySet).TryGetValue(id, out var row) ? row.Data : null;

    public IReadOnlyCollection<JsonObject> All(string entitySet) => Table(entitySet).Values.Select(r => r.Data).ToList();

    private ConcurrentDictionary<Guid, Row> Table(string entitySet) => tables.GetOrAdd(entitySet, _ => new());

    [GeneratedRegex(@"^/api/data/v9\.2/([a-z_]+)(?:\(([0-9a-f-]{36})\))?$")]
    private static partial Regex PathPattern();

    [GeneratedRegex("fmint_formkey eq '((?:[^']|'')*)'")]
    private static partial Regex FormKeyFilter();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (gate) Requests.Add($"{request.Method} {request.RequestUri!.PathAndQuery}");
        if (request.Headers.Authorization?.Parameter != FakeCredential.TokenValue) return Status(HttpStatusCode.Unauthorized);

        Failure? failure;
        lock (gate)
        {
            failure = failures.FirstOrDefault(f => f.Remaining > 0 && f.When(request));
            if (failure is not null) failure.Remaining--;
        }

        if (failure is not null)
        {
            var failed = failure.Message is null ? Status(failure.Status) : Error(failure.Status, failure.Message);
            if (failure.RetryAfter is not null) failed.Headers.TryAddWithoutValidation("Retry-After", failure.RetryAfter);
            return failed;
        }

        var match = PathPattern().Match(request.RequestUri.AbsolutePath);
        if (!match.Success) return Status(HttpStatusCode.NotFound);
        var set = match.Groups[1].Value;
        Guid? id = match.Groups[2].Success ? Guid.Parse(match.Groups[2].Value) : null;

        if (request.Method == HttpMethod.Get && id is null) return Query(set, Uri.UnescapeDataString(request.RequestUri.Query));
        if (request.Method == HttpMethod.Get) return Retrieve(set, id!.Value);
        if (request.Method == HttpMethod.Patch && id is not null)
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
            return Patch(set, id.Value, body, request);
        }

        return Status(HttpStatusCode.MethodNotAllowed);
    }

    private HttpResponseMessage Query(string set, string query)
    {
        IEnumerable<Row> rows = Table(set).Values;
        var key = FormKeyFilter().Match(query);
        if (key.Success)
        {
            var value = key.Groups[1].Value.Replace("''", "'", StringComparison.Ordinal);
            rows = rows.Where(r => string.Equals((string?)r.Data["fmint_formkey"], value, StringComparison.OrdinalIgnoreCase));
        }

        if (query.Contains("statecode eq 0", StringComparison.Ordinal)) rows = rows.Where(r => ((int?)r.Data["statecode"] ?? 0) == 0);
        var array = new JsonArray(rows.Select(r => (JsonNode)WithETag(r)).ToArray());
        return Json(HttpStatusCode.OK, new JsonObject { ["value"] = array });
    }

    private HttpResponseMessage Retrieve(string set, Guid id) =>
        Table(set).TryGetValue(id, out var row) ? Json(HttpStatusCode.OK, WithETag(row)) : Error(HttpStatusCode.NotFound, "Does not exist");

    private HttpResponseMessage Patch(string set, Guid id, JsonObject body, HttpRequestMessage request)
    {
        var createOnly = request.Headers.TryGetValues("If-None-Match", out var none) && none.Contains("*");
        var ifMatch = request.Headers.TryGetValues("If-Match", out var match) ? match.First() : null;
        lock (gate)
        {
            var table = Table(set);
            if (table.TryGetValue(id, out var row))
            {
                if (createOnly) return Error(HttpStatusCode.PreconditionFailed, "A record with matching key values already exists.");
                if (ifMatch is not null && ifMatch != "*" && ifMatch != row.ETag) return Error(HttpStatusCode.PreconditionFailed, "The version of the existing record doesn't match.");
                foreach (var (name, value) in body) row.Data[name] = value?.DeepClone();
                row.Version++;
                return Status(HttpStatusCode.NoContent);
            }

            if (ifMatch is not null) return Error(HttpStatusCode.NotFound, "Does not exist");
            table[id] = new Row((JsonObject)body.DeepClone());
            return Status(HttpStatusCode.NoContent);
        }
    }

    private static JsonObject WithETag(Row row)
    {
        var copy = (JsonObject)row.Data.DeepClone();
        copy["@odata.etag"] = row.ETag;
        return copy;
    }

    private static HttpResponseMessage Status(HttpStatusCode status) => new(status);

    private static HttpResponseMessage Json(HttpStatusCode status, JsonObject body) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Error(HttpStatusCode status, string message) =>
        Json(status, new JsonObject { ["error"] = new JsonObject { ["code"] = "0x80040000", ["message"] = message } });
}

public sealed class FakeCredential : Azure.Core.TokenCredential
{
    public const string TokenValue = "fake-token";

    public override Azure.Core.AccessToken GetToken(Azure.Core.TokenRequestContext requestContext, CancellationToken cancellationToken) =>
        new(TokenValue, DateTimeOffset.UtcNow.AddHours(1));

    public override ValueTask<Azure.Core.AccessToken> GetTokenAsync(Azure.Core.TokenRequestContext requestContext, CancellationToken cancellationToken) =>
        ValueTask.FromResult(GetToken(requestContext, cancellationToken));
}
