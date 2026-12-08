using System.Globalization;
using System.Text;

namespace FormInbox.Relay.Intake;

/// <summary>Content types and magic bytes for the extensions people usually allow, plus file-name cleaning.</summary>
public static class FileTypes
{
    /// <summary>Bytes read before a file is accepted, for the signature check.</summary>
    public const int HeadSize = 512;

    public const int MaxFileNameLength = 120;

    private sealed record Kind(string ContentType, byte[]? Magic, bool Text = false);

    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04];

    private static readonly Dictionary<string, Kind> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = new("application/pdf", "%PDF"u8.ToArray()),
        [".jpg"] = new("image/jpeg", [0xFF, 0xD8, 0xFF]),
        [".jpeg"] = new("image/jpeg", [0xFF, 0xD8, 0xFF]),
        [".png"] = new("image/png", [0x89, 0x50, 0x4E, 0x47]),
        [".gif"] = new("image/gif", "GIF8"u8.ToArray()),
        [".docx"] = new("application/vnd.openxmlformats-officedocument.wordprocessingml.document", Zip),
        [".xlsx"] = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Zip),
        [".pptx"] = new("application/vnd.openxmlformats-officedocument.presentationml.presentation", Zip),
        [".txt"] = new("text/plain", null, Text: true),
        [".csv"] = new("text/csv", null, Text: true),
    };

    private static readonly char[] Forbidden = ['<', '>', ':', '"', '|', '?', '*'];

    public static string ContentType(string extension) =>
        Known.TryGetValue(extension, out var kind) ? kind.ContentType : "application/octet-stream";

    /// <summary>
    /// Does the start of the file fit its extension? Text files must not contain NUL bytes. An extension the
    /// admin allowed that isn't in the table has no signature to check and is accepted as is.
    /// </summary>
    public static bool Matches(string extension, ReadOnlySpan<byte> head)
    {
        if (!Known.TryGetValue(extension, out var kind)) return true;
        return kind.Text ? !head.Contains((byte)0) : head.StartsWith(kind.Magic);
    }

    public static string Extension(string fileName) => Path.GetExtension(fileName).ToLowerInvariant();

    public static IReadOnlySet<string> ParseExtensions(string list) =>
        list.Split([' ', ',', ';', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(e => (e.StartsWith('.') ? e : "." + e).ToLowerInvariant())
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>Strips any path, control and formatting characters (such as right-to-left overrides) and limits the length.</summary>
    public static string SanitizeFileName(string? raw)
    {
        var name = raw ?? "";
        var slash = name.LastIndexOfAny(['/', '\\']);
        if (slash >= 0) name = name[(slash + 1)..];

        var clean = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            var category = char.GetUnicodeCategory(c);
            if (category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate) continue;
            if (Array.IndexOf(Forbidden, c) >= 0) continue;
            clean.Append(c);
        }

        name = clean.ToString().Trim().TrimStart('.').Trim();
        if (name.Length == 0) return "file";
        if (name.Length > MaxFileNameLength)
        {
            var extension = Path.GetExtension(name);
            if (extension.Length > 16) extension = "";
            name = name[..(MaxFileNameLength - extension.Length)] + extension;
        }

        return name;
    }
}
