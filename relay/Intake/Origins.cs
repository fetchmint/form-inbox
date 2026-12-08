namespace FormInbox.Relay.Intake;

public static class Origins
{
    /// <summary><c>scheme://host:port</c> in lower case with the port always present, or null when it isn't an http(s) URL.</summary>
    public static string? Normalize(string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) return null;
        return $"{uri.Scheme}://{uri.IdnHost.ToLowerInvariant()}:{uri.Port}";
    }

    /// <summary>One origin per line; commas, semicolons and spaces also separate.</summary>
    public static IReadOnlySet<string> ParseList(string? text) =>
        (text ?? "").Split(['\r', '\n', ',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(Normalize)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

    public static bool IsAllowed(string? url, IReadOnlySet<string> allowed) => Normalize(url) is { } origin && allowed.Contains(origin);

    /// <summary>Adds <c>name=value</c> to a URL's query, keeping an existing query and fragment.</summary>
    public static string AddQuery(string url, string name, string value)
    {
        var hash = url.IndexOf('#', StringComparison.Ordinal);
        var fragment = hash >= 0 ? url[hash..] : "";
        var head = hash >= 0 ? url[..hash] : url;
        var separator = !head.Contains('?', StringComparison.Ordinal) ? "?" : head.EndsWith('?') || head.EndsWith('&') ? "" : "&";
        return $"{head}{separator}{Uri.EscapeDataString(name)}={Uri.EscapeDataString(value)}{fragment}";
    }
}
