namespace FormInbox.Relay.Dataverse;

public sealed class DataverseException(int? statusCode, string? errorCode, bool isTransient, string? detail)
    : Exception($"Dataverse request failed: HTTP {statusCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"} {errorCode}".TrimEnd())
{
    public int? StatusCode { get; } = statusCode;

    /// <summary>Dataverse's error code (e.g. <c>0x80040216</c>) or the exception type for network failures.</summary>
    public string? ErrorCode { get; } = errorCode;

    /// <summary>429, 5xx, timeouts and network errors: worth trying again later.</summary>
    public bool IsTransient { get; } = isTransient;

    /// <summary>
    /// Dataverse's own message. It can quote submitted values, so it goes into the Submission's outcome
    /// (inside Dataverse), never into logs.
    /// </summary>
    public string? Detail { get; } = detail;
}
