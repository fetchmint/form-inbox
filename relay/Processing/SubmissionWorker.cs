using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using FormInbox.Core;
using FormInbox.Relay.Dataverse;
using FormInbox.Relay.Storage;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace FormInbox.Relay.Processing;

/// <summary>
/// Files a stored submission in Dataverse. Every step can run again safely: the Submission is created
/// create-only, notes have deterministic ids, and a status only ever moves forward from Receiving.
/// Transient errors are thrown so the queue redelivers the message; the blobs stay until everything succeeded.
/// </summary>
public sealed class SubmissionWorker(RelayStorage storage, DataverseClient dataverse, ILogger<SubmissionWorker> logger)
{
    public const int MaxKnownFields = 200;
    private const int MaxOutcomeLength = 4000;

    [Function("ProcessSubmission")]
    public Task Run([QueueTrigger(RelayStorage.QueueName)] string message, CancellationToken ct) => ProcessAsync(message, ct);

    public async Task ProcessAsync(string message, CancellationToken ct)
    {
        PointerMessage? pointer;
        try
        {
            pointer = JsonSerializer.Deserialize<PointerMessage>(message, RelayJson.Options);
        }
        catch (JsonException)
        {
            pointer = null;
        }

        if (pointer is null || pointer.SubmissionId == Guid.Empty)
        {
            logger.PointerInvalid();
            return;
        }

        var id = pointer.SubmissionId;
        var envelope = await storage.ReadEnvelopeAsync(id, ct);
        if (envelope is null)
        {
            logger.EnvelopeMissing(id); // already filed and cleaned up, or deleted by the lifecycle rule
            return;
        }

        var payload = Payload.Parse(envelope.Payload.GetRawText());
        var status = await EnsureSubmissionAsync(envelope, payload, ct);
        if (status is null) return;

        if (status == SubmissionStatus.Receiving)
        {
            var problem = await CreateNotesAsync(id, payload, ct);
            status = problem is null
                ? await AdvanceAsync(id, SubmissionStatus.New, null, ct)
                : await AdvanceAsync(id, SubmissionStatus.NeedsAttention, problem, ct);
            if (status is null) return;
        }

        await UpdateKnownFieldsAsync(envelope.WebFormId, payload, ct);

        // Filed: the raw copy goes, whatever the status. (Keeping it would let the sweeper re-create a submission
        // that someone deleted on purpose, e.g. for an erasure request.)
        await storage.DeleteSubmissionAsync(id, ct);
        logger.SubmissionCompleted(id, status.Value);
    }

    /// <summary>Creates the Submission as Receiving (create-only). Returns its current status, or null when it can't be filed.</summary>
    private async Task<int?> EnsureSubmissionAsync(Envelope envelope, Payload payload, CancellationToken ct)
    {
        var id = envelope.SubmissionId;
        try
        {
            if (await dataverse.CreateAsync(Schema.Submissions, id, SubmissionBody(envelope, payload, SubmissionStatus.Receiving, null), ct) == WriteOutcome.Done)
            {
                logger.SubmissionCreated(id);
                return SubmissionStatus.Receiving;
            }
        }
        catch (DataverseException ex) when (!ex.IsTransient)
        {
            logger.SubmissionPermanentFailure(id, "create", ex.StatusCode ?? 0, ex.ErrorCode ?? "");
            var reason = $"Dataverse refused this submission (HTTP {ex.StatusCode}): {ex.Detail ?? "no details"}";
            try
            {
                var body = SubmissionBody(envelope, payload, SubmissionStatus.NeedsAttention, reason);
                if (await dataverse.CreateAsync(Schema.Submissions, id, body, ct) == WriteOutcome.Done) return SubmissionStatus.NeedsAttention;
            }
            catch (DataverseException again) when (!again.IsTransient)
            {
                // Not even that: the blob stays; the sweeper retries daily and raises SubmissionGaveUp after 7 days.
                return null;
            }
        }

        var state = await dataverse.GetSubmissionStateAsync(id, ct);
        if (state is null)
        {
            logger.SubmissionMissing(id, "create");
            return null;
        }

        logger.SubmissionExists(id, state.Status);
        return state.Status;
    }

    /// <summary>One note per file, with a deterministic id; an existing note counts as done. Returns a reason when Dataverse refuses one.</summary>
    private async Task<string?> CreateNotesAsync(Guid id, Payload payload, CancellationToken ct)
    {
        foreach (var file in payload.Files.OrderBy(f => f.Index))
        {
            var label = $"attachment {file.Index + 1} \"{file.FileName}\"";
            var bytes = await storage.ReadFileAsync(id, file.Index, ct);
            if (bytes is null)
            {
                logger.SubmissionPermanentFailure(id, "attachment", 404, "FileBlobMissing");
                return $"The relay lost {label} before it reached Dataverse.";
            }

            try
            {
                await dataverse.CreateAsync(Schema.Annotations, DeterministicId.ForSubmissionFile(id, file.Index), NoteBody(id, file, bytes), ct);
            }
            catch (DataverseException ex) when (!ex.IsTransient)
            {
                logger.SubmissionPermanentFailure(id, "attachment", ex.StatusCode ?? 0, ex.ErrorCode ?? "");
                return $"Dataverse refused {label} (HTTP {ex.StatusCode}): {ex.Detail ?? "no details"}. Ask the sender for the file again.";
            }
        }

        return null;
    }

    /// <summary>
    /// Moves the status from Receiving to <paramref name="target"/>, guarded by the row version so it never
    /// overwrites a status that moved on meanwhile (e.g. the plug-in already converting it). Returns the status
    /// the Submission ends up with.
    /// </summary>
    private async Task<int?> AdvanceAsync(Guid id, int target, string? outcome, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var state = await dataverse.GetSubmissionStateAsync(id, ct);
            if (state is null)
            {
                logger.SubmissionMissing(id, "status");
                return null;
            }

            if (state.Status != SubmissionStatus.Receiving) return state.Status; // never move backwards

            var body = new JsonObject { ["fmint_status"] = target };
            if (outcome is not null) body["fmint_outcome"] = Truncate(outcome, MaxOutcomeLength);
            if (await dataverse.UpdateAsync(Schema.Submissions, id, body, state.ETag, ct) == WriteOutcome.Done)
            {
                logger.SubmissionReady(id, target);
                return target;
            }
        }

        throw new InvalidOperationException("The submission kept changing while its status was set; the queue will retry.");
    }

    /// <summary>Adds field names the Web form hasn't seen yet to its known fields (for the rule designer). Best effort.</summary>
    private async Task UpdateKnownFieldsAsync(Guid webFormId, Payload payload, CancellationToken ct)
    {
        try
        {
            var row = await dataverse.GetAsync($"{OData.Name(Schema.WebForms)}({webFormId:D})?$select=fmint_knownfields", ct);
            if (row is null) return;
            var known = ((string?)row["fmint_knownfields"] ?? "")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            var seen = known.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = payload.Fields.Keys.Concat(payload.Files.Select(f => f.Field))
                .Where(name => name.Length > 0 && !name.Contains('\n', StringComparison.Ordinal) && !name.Contains('\r', StringComparison.Ordinal))
                .Where(seen.Add)
                .Take(Math.Max(0, MaxKnownFields - known.Count))
                .ToList();
            if (added.Count == 0) return;

            var body = new JsonObject { ["fmint_knownfields"] = string.Join('\n', known.Concat(added)) };
            // A lost race (412) is fine: the next submission brings the name again.
            await dataverse.UpdateAsync(Schema.WebForms, webFormId, body, (string?)row["@odata.etag"] ?? "*", ct);
        }
        catch (Exception ex) when (ex is DataverseException or HttpRequestException)
        {
            logger.KnownFieldsUpdateFailed(webFormId, Log.Code(ex));
        }
    }

    private static JsonObject SubmissionBody(Envelope envelope, Payload payload, int status, string? outcome)
    {
        var body = new JsonObject
        {
            ["fmint_name"] = Truncate($"{envelope.WebFormName} {envelope.ReceivedOn.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC", 200),
            ["fmint_WebFormId@odata.bind"] = $"/{Schema.WebForms}({envelope.WebFormId:D})",
            ["fmint_receivedon"] = envelope.ReceivedOn.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            ["fmint_source"] = envelope.Source == SubmissionSource.Name(SubmissionSource.Api) ? SubmissionSource.Api : SubmissionSource.Direct,
            ["fmint_status"] = status,
            ["fmint_payload"] = payload.ToJson(),
            ["fmint_relayversion"] = RelayInfo.Version,
        };
        if (outcome is not null) body["fmint_outcome"] = Truncate(outcome, MaxOutcomeLength);
        // Created straight into Needs attention: no status change triggers the plug-in, so stamp retention here.
        if (status == SubmissionStatus.NeedsAttention)
        {
            body["fmint_deleteafter"] = envelope.ReceivedOn.UtcDateTime.Date.AddDays(Retention.OtherDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        return body;
    }

    private static JsonObject NoteBody(Guid submissionId, PayloadFile file, byte[] content) => new()
    {
        ["subject"] = Truncate($"Attachment {file.Index + 1}: {file.FileName}", 500),
        ["notetext"] = $"field={file.Field}",
        ["filename"] = file.FileName,
        ["mimetype"] = file.ContentType,
        ["documentbody"] = Convert.ToBase64String(content),
        ["isdocument"] = true,
        ["objectid_fmint_submission@odata.bind"] = $"/{Schema.Submissions}({submissionId:D})",
        ["objecttypecode"] = Schema.SubmissionLogicalName,
    };

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
