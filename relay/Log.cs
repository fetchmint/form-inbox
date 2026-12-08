using Microsoft.Extensions.Logging;

namespace FormInbox.Relay;

/// <summary>
/// Every log line the relay writes. Privacy (R4): ids, stages and error codes only; never field values,
/// file names, emails, headers or IP addresses. The event name is also the first word of each message.
/// </summary>
internal static partial class Log
{
    // Intake
    [LoggerMessage(1001, LogLevel.Information, "SubmissionAccepted {SubmissionId} web form {WebFormId} source {Source}", EventName = "SubmissionAccepted")]
    public static partial void SubmissionAccepted(this ILogger logger, Guid submissionId, Guid webFormId, string source);

    [LoggerMessage(1002, LogLevel.Information, "SubmissionRejected web form {WebFormId} source {Source} reason {Reason}", EventName = "SubmissionRejected")]
    public static partial void SubmissionRejected(this ILogger logger, Guid webFormId, string source, string reason);

    [LoggerMessage(1003, LogLevel.Information, "IdempotentReplay {SubmissionId} web form {WebFormId}", EventName = "IdempotentReplay")]
    public static partial void IdempotentReplay(this ILogger logger, Guid submissionId, Guid webFormId);

    [LoggerMessage(1004, LogLevel.Error, "IntakeStorageFailed {SubmissionId} web form {WebFormId} stage {Stage} error {ErrorCode}", EventName = "IntakeStorageFailed")]
    public static partial void IntakeStorageFailed(this ILogger logger, Guid submissionId, Guid webFormId, string stage, string errorCode);

    [LoggerMessage(1005, LogLevel.Error, "WebFormLookupFailed error {ErrorCode}", EventName = "WebFormLookupFailed")]
    public static partial void WebFormLookupFailed(this ILogger logger, string errorCode);

    // Worker
    [LoggerMessage(2001, LogLevel.Information, "SubmissionCreated {SubmissionId}", EventName = "SubmissionCreated")]
    public static partial void SubmissionCreated(this ILogger logger, Guid submissionId);

    [LoggerMessage(2002, LogLevel.Information, "SubmissionExists {SubmissionId} status {Status}", EventName = "SubmissionExists")]
    public static partial void SubmissionExists(this ILogger logger, Guid submissionId, int status);

    [LoggerMessage(2003, LogLevel.Information, "SubmissionReady {SubmissionId} status {Status}", EventName = "SubmissionReady")]
    public static partial void SubmissionReady(this ILogger logger, Guid submissionId, int status);

    [LoggerMessage(2004, LogLevel.Warning, "EnvelopeMissing {SubmissionId}", EventName = "EnvelopeMissing")]
    public static partial void EnvelopeMissing(this ILogger logger, Guid submissionId);

    /// <summary>Dataverse refused part of a submission for good. The App Insights alert fires on this event.</summary>
    [LoggerMessage(2005, LogLevel.Error, "SubmissionPermanentFailure {SubmissionId} stage {Stage} status {StatusCode} error {ErrorCode}", EventName = "SubmissionPermanentFailure")]
    public static partial void SubmissionPermanentFailure(this ILogger logger, Guid submissionId, string stage, int statusCode, string errorCode);

    [LoggerMessage(2006, LogLevel.Warning, "KnownFieldsUpdateFailed web form {WebFormId} error {ErrorCode}", EventName = "KnownFieldsUpdateFailed")]
    public static partial void KnownFieldsUpdateFailed(this ILogger logger, Guid webFormId, string errorCode);

    [LoggerMessage(2007, LogLevel.Error, "PointerInvalid queue message could not be read", EventName = "PointerInvalid")]
    public static partial void PointerInvalid(this ILogger logger);

    [LoggerMessage(2008, LogLevel.Warning, "SubmissionMissing {SubmissionId} stage {Stage}", EventName = "SubmissionMissing")]
    public static partial void SubmissionMissing(this ILogger logger, Guid submissionId, string stage);

    [LoggerMessage(2009, LogLevel.Information, "SubmissionCompleted {SubmissionId} status {Status} blobs deleted {BlobsDeleted}", EventName = "SubmissionCompleted")]
    public static partial void SubmissionCompleted(this ILogger logger, Guid submissionId, int status, bool blobsDeleted);

    // Sweeper
    [LoggerMessage(3001, LogLevel.Warning, "SweepRequeued {SubmissionId} age {AgeHours} h", EventName = "SweepRequeued")]
    public static partial void SweepRequeued(this ILogger logger, Guid submissionId, int ageHours);

    /// <summary>A stored submission never reached Dataverse within 7 days. The App Insights alert fires on this event.</summary>
    [LoggerMessage(3002, LogLevel.Error, "SubmissionGaveUp {SubmissionId} age {AgeHours} h; the blob is kept", EventName = "SubmissionGaveUp")]
    public static partial void SubmissionGaveUp(this ILogger logger, Guid submissionId, int ageHours);

    [LoggerMessage(3003, LogLevel.Information, "SweepCompleted checked {Checked} requeued {Requeued} gave up {GaveUp} rate rows deleted {RateRowsDeleted}", EventName = "SweepCompleted")]
    public static partial void SweepCompleted(this ILogger logger, int @checked, int requeued, int gaveUp, int rateRowsDeleted);

    // Dataverse
    [LoggerMessage(4001, LogLevel.Warning, "DataverseRetry attempt {Attempt} status {StatusCode} delay {DelayMs} ms", EventName = "DataverseRetry")]
    public static partial void DataverseRetry(this ILogger logger, int attempt, int statusCode, long delayMs);

    /// <summary>An error code that is safe to log: the exception type, plus an HTTP status when there is one.</summary>
    public static string Code(Exception ex) => ex switch
    {
        Dataverse.DataverseException d => $"Dataverse:{d.StatusCode}:{d.ErrorCode}",
        Azure.RequestFailedException r => $"Storage:{r.Status}:{r.ErrorCode}",
        _ => ex.GetType().Name,
    };
}
