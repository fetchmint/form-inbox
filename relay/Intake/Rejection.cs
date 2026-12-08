namespace FormInbox.Relay.Intake;

/// <summary>Why a submission wasn't accepted. The code is what the error URL receives (<c>?error=origin</c>).</summary>
public enum Rejection
{
    Origin,
    RateLimited,
    TooLarge,
    Invalid,
    Unauthorized,
    Unavailable,
}

public static class RejectionCodes
{
    public static string Code(this Rejection rejection) => rejection switch
    {
        Rejection.Origin => "origin",
        Rejection.RateLimited => "rate_limited",
        Rejection.TooLarge => "too_large",
        Rejection.Invalid => "invalid",
        Rejection.Unauthorized => "unauthorized",
        _ => "unavailable",
    };

    public static int ApiStatus(this Rejection rejection) => rejection switch
    {
        Rejection.Origin => 403,
        Rejection.RateLimited => 429,
        Rejection.TooLarge => 413,
        Rejection.Invalid => 400,
        Rejection.Unauthorized => 401,
        _ => 503,
    };
}

public sealed class RejectException(Rejection rejection) : Exception(rejection.Code())
{
    public Rejection Rejection { get; } = rejection;
}
