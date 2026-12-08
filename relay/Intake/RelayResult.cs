using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace FormInbox.Relay.Intake;

/// <summary>The relay's answers: a 303 redirect, a small JSON body, or a minimal built-in page.</summary>
public sealed class RelayResult : IActionResult
{
    public int StatusCode { get; private init; }
    public string? Location { get; private init; }
    public string? ContentType { get; private init; }
    public string? Body { get; private init; }

    public static RelayResult SeeOther(string url) => new() { StatusCode = StatusCodes.Status303SeeOther, Location = url };

    public static RelayResult Accepted(Guid submissionId) => Json(StatusCodes.Status202Accepted, new { submissionId });

    public static RelayResult ApiError(int status, string code) => Json(status, new { error = code });

    public static RelayResult Page(int status, string title, string message) => new()
    {
        StatusCode = status,
        ContentType = "text/html; charset=utf-8",
        Body = $"""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{WebUtility.HtmlEncode(title)}</title>
            <style>body{"{"}font-family:system-ui,sans-serif;max-width:36rem;margin:4rem auto;padding:0 1rem;line-height:1.5{"}"}</style></head>
            <body><h1>{WebUtility.HtmlEncode(title)}</h1><p>{WebUtility.HtmlEncode(message)}</p></body></html>
            """,
    };

    private static RelayResult Json(int status, object body) => new()
    {
        StatusCode = status,
        ContentType = "application/json; charset=utf-8",
        Body = JsonSerializer.Serialize(body, RelayJson.Options),
    };

    public async Task ExecuteResultAsync(ActionContext context)
    {
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCode;
        response.Headers.CacheControl = "no-store";
        response.Headers.XContentTypeOptions = "nosniff";
        if (Location is not null) response.Headers.Location = Location;
        if (Body is null) return;
        if (ContentType!.StartsWith("text/html", StringComparison.Ordinal))
        {
            response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'";
        }

        response.ContentType = ContentType;
        await response.WriteAsync(Body);
    }
}

/// <summary>Built-in pages for when there's no usable thank-you or error URL. Fixed text: nothing from the request.</summary>
public static class Pages
{
    public static RelayResult ThankYou() => RelayResult.Page(200, "Thank you", "Your form was sent.");

    public static RelayResult NotFound() => RelayResult.Page(404, "Form not found", "This form doesn't exist or is switched off.");

    public static RelayResult Error(Rejection rejection) => RelayResult.Page(rejection.ApiStatus(), "Your form wasn't sent", rejection switch
    {
        Rejection.Origin => "This form can only be sent from its own website.",
        Rejection.RateLimited => "Too many forms were sent. Please try again later.",
        Rejection.TooLarge => "The form or its files are too large.",
        Rejection.Invalid => "The form couldn't be read. Check the attached files and try again.",
        _ => "The form can't be received right now. Please try again in a few minutes.",
    });
}
