using System.Net;
using Microsoft.AspNetCore.Http;

namespace FormInbox.Relay.Intake;

public static class ClientIp
{
    /// <summary>
    /// The rightmost <c>X-Forwarded-For</c> entry: the one the Azure front end appended. Entries to its left are
    /// whatever the caller sent and can't be trusted. Falls back to the connection address.
    /// </summary>
    public static string Resolve(HttpRequest request)
    {
        var forwarded = request.Headers["X-Forwarded-For"].ToString();
        if (!string.IsNullOrWhiteSpace(forwarded))
        {
            var last = forwarded[(forwarded.LastIndexOf(',') + 1)..].Trim();
            if (IPEndPoint.TryParse(last, out var endpoint)) return endpoint.Address.ToString();
            if (last.Length > 0) return last.Length > 100 ? last[..100] : last;
        }

        return request.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}
