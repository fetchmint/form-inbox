using System.Text.Json;

namespace FormInbox.Relay.Storage;

/// <summary>Queue message: only a pointer, the submission itself lives in Blob storage (queue messages max out at 64 KB).</summary>
public sealed record PointerMessage(Guid SubmissionId, string FormKey, string BlobPath, DateTimeOffset CreatedUtc);

/// <summary><c>submissions/{id}/envelope.json</c>: the raw submission plus what the worker needs to file it.</summary>
public sealed record Envelope(
    Guid SubmissionId,
    Guid WebFormId,
    string WebFormName,
    string FormKey,
    string Source,
    DateTimeOffset ReceivedOn,
    JsonElement Payload);
