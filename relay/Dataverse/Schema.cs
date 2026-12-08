using System.Text.Json.Nodes;
using FormInbox.Core;

namespace FormInbox.Relay.Dataverse;

/// <summary>The Dataverse names the relay uses (see the solution's tables).</summary>
public static class Schema
{
    public const string WebForms = "fmint_webforms";
    public const string Submissions = "fmint_submissions";
    public const string Annotations = "annotations";
    public const string SubmissionLogicalName = "fmint_submission";
}

public sealed record SubmissionState(int Status, string ETag);

public static class SubmissionQueries
{
    /// <summary>The Submission's status and row version, or null when it doesn't exist.</summary>
    public static async Task<SubmissionState?> GetSubmissionStateAsync(this DataverseClient dataverse, Guid id, CancellationToken ct)
    {
        var row = await dataverse.GetAsync($"{OData.Name(Schema.Submissions)}({id:D})?$select=fmint_status", ct);
        if (row is null) return null;
        var status = row["fmint_status"] is JsonValue v && v.TryGetValue(out int s) ? s : SubmissionStatus.Receiving;
        return new SubmissionState(status, (string?)row["@odata.etag"] ?? "*");
    }
}
