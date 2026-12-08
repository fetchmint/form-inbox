using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FormInbox.Relay.Dataverse;

namespace FormInbox.Relay.Intake;

/// <summary>The Web form settings the relay needs. Missing or zero limits fall back to the defaults.</summary>
public sealed record WebForm
{
    public const string DefaultExtensions = ".pdf .jpg .jpeg .png .docx .xlsx .txt";

    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required string FormKey { get; init; }
    public IReadOnlySet<string> AllowedOrigins { get; init; } = new HashSet<string>();
    public bool AllowNoOrigin { get; init; }
    public string? ThankYouUrl { get; init; }
    public string? ErrorUrl { get; init; }
    public int MaxRequestMb { get; init; } = 20;
    public int MaxFields { get; init; } = 100;
    public int MaxFiles { get; init; } = 5;
    public int MaxFileKb { get; init; } = 3750;
    public int RateLimit { get; init; } = 5;
    public int DailyCap { get; init; } = 500;
    public IReadOnlySet<string> AllowedExtensions { get; init; } = FileTypes.ParseExtensions(DefaultExtensions);
    public string? ApiKeyHash { get; init; }

    public long MaxRequestBytes => MaxRequestMb * 1024L * 1024L;
    public long MaxFileBytes => MaxFileKb * 1024L;

    internal const string Columns =
        "fmint_webformid,fmint_name,fmint_formkey,fmint_allowedorigins,fmint_allownoorigin,fmint_thankyouurl,fmint_errorurl," +
        "fmint_maxrequestmb,fmint_maxfields,fmint_maxfiles,fmint_maxfilekb,fmint_ratelimit,fmint_dailycap,fmint_allowedextensions,fmint_apikeyhash";

    public static WebForm FromRow(JsonObject row)
    {
        string? Text(string column) => row[column] is JsonValue v && v.TryGetValue(out string? s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
        int Number(string column, int fallback, int max = int.MaxValue) =>
            row[column] is JsonValue v && v.TryGetValue(out int i) && i > 0 ? Math.Min(i, max) : fallback;

        return new WebForm
        {
            Id = Guid.Parse(Text("fmint_webformid") ?? throw new InvalidOperationException("Web form row without id.")),
            Name = Text("fmint_name") ?? "Web form",
            FormKey = Text("fmint_formkey") ?? "",
            AllowedOrigins = Origins.ParseList(Text("fmint_allowedorigins")),
            AllowNoOrigin = row["fmint_allownoorigin"] is JsonValue b && b.TryGetValue(out bool allow) && allow,
            ThankYouUrl = Text("fmint_thankyouurl"),
            ErrorUrl = Text("fmint_errorurl"),
            MaxRequestMb = Number("fmint_maxrequestmb", 20, max: 100), // the Functions host caps request bodies at 100 MB
            MaxFields = Number("fmint_maxfields", 100),
            MaxFiles = Number("fmint_maxfiles", 5),
            MaxFileKb = Number("fmint_maxfilekb", 3750),
            RateLimit = Number("fmint_ratelimit", 5),
            DailyCap = Number("fmint_dailycap", 500),
            AllowedExtensions = FileTypes.ParseExtensions(Text("fmint_allowedextensions") ?? DefaultExtensions),
            ApiKeyHash = Text("fmint_apikeyhash")?.ToLowerInvariant(),
        };
    }
}

/// <summary>Active Web forms by form key, read from Dataverse and cached for 60 seconds (unknown keys too).</summary>
public sealed partial class WebFormCache(DataverseClient dataverse, TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);
    private const int MaxEntries = 1000;
    // Lookups for keys not in the cache, per instance per minute: random-key floods can't use up the Dataverse request budget.
    private const int MaxLookupsPerMinute = 120;
    private readonly ConcurrentDictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private readonly object gate = new();
    private DateTimeOffset window;
    private int lookups;

    private sealed record Entry(WebForm? Form, DateTimeOffset Expires);

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex KeyPattern();

    public async Task<WebForm?> GetAsync(string formKey, CancellationToken ct)
    {
        if (!KeyPattern().IsMatch(formKey)) return null;
        var now = time.GetUtcNow();
        if (entries.TryGetValue(formKey, out var cached) && cached.Expires > now) return cached.Form;
        if (!TryCountLookup(now)) return cached?.Form; // over budget: a stale known form still works, unknown keys get 404

        var filter = $"fmint_formkey eq {OData.Literal(formKey)} and statecode eq 0";
        var rows = await dataverse.QueryAsync($"{OData.Name(Schema.WebForms)}?$select={WebForm.Columns}&$filter={Uri.EscapeDataString(filter)}", ct);
        // Dataverse compares strings case-insensitively; form keys are case-sensitive.
        var row = rows.FirstOrDefault(r => string.Equals((string?)r["fmint_formkey"], formKey, StringComparison.Ordinal));
        var form = row is null ? null : WebForm.FromRow(row);

        if (entries.Count >= MaxEntries)
        {
            // Keeps random-key floods from growing memory, without forgetting the real forms.
            foreach (var entry in entries.Where(e => e.Value.Form is null || e.Value.Expires <= now)) entries.TryRemove(entry.Key, out _);
        }
        entries[formKey] = new Entry(form, now + Lifetime);
        return form;
    }

    private bool TryCountLookup(DateTimeOffset now)
    {
        lock (gate)
        {
            if (now - window >= TimeSpan.FromMinutes(1))
            {
                window = now;
                lookups = 0;
            }
            return ++lookups <= MaxLookupsPerMinute;
        }
    }
}
