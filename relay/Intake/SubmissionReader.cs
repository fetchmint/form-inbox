using System.Text;
using System.Text.Json;
using Azure.Storage.Blobs;
using FormInbox.Core;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace FormInbox.Relay.Intake;

/// <summary>
/// Reads a form body (urlencoded, multipart or JSON) into a <see cref="Payload"/>, enforcing the Web form's limits
/// while it streams. Files go straight to Blob storage as they arrive; only text fields are kept in memory.
/// </summary>
public sealed class SubmissionReader(WebForm form, Func<int, BlobClient> fileBlob)
{
    public const int MaxFieldNameLength = 200;
    private const int MaxJsonDepth = 32;

    private readonly Dictionary<string, List<string>> fields = new(StringComparer.Ordinal);
    private readonly List<PayloadFile> files = [];
    private int fieldCount;
    private int fileCount;
    private long textLength;

    public static class MediaTypes
    {
        public const string Json = "application/json";
        public const string UrlEncoded = "application/x-www-form-urlencoded";
        public const string Multipart = "multipart/form-data";
    }

    public async Task<Payload> ReadAsync(Stream body, MediaTypeHeaderValue contentType, CancellationToken ct)
    {
        switch (contentType.MediaType.Value?.ToLowerInvariant())
        {
            case MediaTypes.UrlEncoded:
                await ReadUrlEncodedAsync(body, ct);
                break;
            case MediaTypes.Multipart:
                await ReadMultipartAsync(body, contentType, ct);
                break;
            case MediaTypes.Json:
                await ReadJsonAsync(body, ct);
                break;
            default:
                throw new RejectException(Rejection.Invalid);
        }

        return new Payload
        {
            Fields = fields.ToDictionary(f => f.Key, f => f.Value.ToArray(), StringComparer.Ordinal),
            Files = files,
        };
    }

    private async Task ReadUrlEncodedAsync(Stream body, CancellationToken ct)
    {
        using var reader = new FormReader(body, Encoding.UTF8)
        {
            ValueCountLimit = form.MaxFields + 1,
            KeyLengthLimit = 2048,
            ValueLengthLimit = Payload.MaxJsonLength,
        };
        while (await reader.ReadNextPairAsync(ct) is { } pair)
        {
            AddField(pair.Key, pair.Value);
        }
    }

    private async Task ReadMultipartAsync(Stream body, MediaTypeHeaderValue contentType, CancellationToken ct)
    {
        var boundary = HeaderUtilities.RemoveQuotes(contentType.Boundary).Value;
        if (string.IsNullOrWhiteSpace(boundary) || boundary.Length > 70) throw new RejectException(Rejection.Invalid);

        var reader = new MultipartReader(boundary, body) { HeadersCountLimit = 16, HeadersLengthLimit = 16 * 1024, BodyLengthLimit = null };
        while (await reader.ReadNextSectionAsync(ct) is { } section)
        {
            if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                || !disposition.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase))
            {
                throw new RejectException(Rejection.Invalid);
            }

            var name = HeaderUtilities.RemoveQuotes(disposition.Name).Value ?? "";
            if (disposition.FileName.HasValue || disposition.FileNameStar.HasValue)
            {
                var fileName = HeaderUtilities.RemoveQuotes(disposition.FileNameStar.HasValue ? disposition.FileNameStar : disposition.FileName).Value;
                await ReadFileAsync(section.Body, name, fileName, ct);
            }
            else
            {
                AddField(name, await ReadTextAsync(section.Body, ct));
            }
        }
    }

    private async Task ReadJsonAsync(Stream body, CancellationToken ct)
    {
        // JSON bodies hold fields only and are bounded by the request size limit.
        using var document = await JsonDocument.ParseAsync(body, new JsonDocumentOptions { MaxDepth = MaxJsonDepth }, ct);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new RejectException(Rejection.Invalid);
        Flatten("", document.RootElement);
    }

    /// <summary>Nested objects become dotted names, arrays of scalars repeated values, arrays of objects indexed names.</summary>
    private void Flatten(string name, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    Flatten(name.Length == 0 ? property.Name : $"{name}.{property.Name}", property.Value);
                }

                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    Flatten(item.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? $"{name}.{index}" : name, item);
                    index++;
                }

                break;
            case JsonValueKind.String:
                AddField(name, element.GetString() ?? "");
                break;
            case JsonValueKind.Null:
                AddField(name, "");
                break;
            default:
                AddField(name, element.GetRawText()); // numbers and booleans as their JSON text
                break;
        }
    }

    private void AddField(string name, string value)
    {
        if (++fieldCount > form.MaxFields) throw new RejectException(Rejection.TooLarge);
        name = name.Trim();
        if (name.Length > MaxFieldNameLength) name = name[..MaxFieldNameLength];

        textLength += name.Length + value.Length;
        if (textLength > Payload.MaxJsonLength) throw new RejectException(Rejection.TooLarge);

        if (!fields.TryGetValue(name, out var values)) fields[name] = values = [];
        values.Add(value);
    }

    private async Task<string> ReadTextAsync(Stream section, CancellationToken ct)
    {
        using var reader = new StreamReader(section, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        var text = new StringBuilder();
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), ct)) > 0)
        {
            text.Append(buffer, 0, read);
            if (textLength + text.Length > Payload.MaxJsonLength) throw new RejectException(Rejection.TooLarge);
        }

        return text.ToString();
    }

    private async Task ReadFileAsync(Stream section, string field, string? rawFileName, CancellationToken ct)
    {
        var head = new byte[FileTypes.HeadSize];
        var headLength = await section.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);

        // A file input left empty still sends a part: no file name and no content. Ignore it.
        if (string.IsNullOrEmpty(rawFileName) && headLength == 0) return;

        if (++fileCount > form.MaxFiles) throw new RejectException(Rejection.TooLarge);
        var fileName = FileTypes.SanitizeFileName(rawFileName);
        var extension = FileTypes.Extension(fileName);
        if (!form.AllowedExtensions.Contains(extension)) throw new RejectException(Rejection.Invalid);
        if (!FileTypes.Matches(extension, head.AsSpan(0, headLength))) throw new RejectException(Rejection.Invalid);

        long size = headLength;
        if (size > form.MaxFileBytes) throw new RejectException(Rejection.TooLarge);

        var index = files.Count;
        // Not disposed on failure on purpose: disposing commits the blob. Uncommitted blocks expire by themselves.
        var blob = await fileBlob(index).OpenWriteAsync(overwrite: true, cancellationToken: ct);
        await blob.WriteAsync(head.AsMemory(0, headLength), ct);
        var buffer = new byte[81920];
        int read;
        while ((read = await section.ReadAsync(buffer, ct)) > 0)
        {
            size += read;
            if (size > form.MaxFileBytes) throw new RejectException(Rejection.TooLarge);
            await blob.WriteAsync(buffer.AsMemory(0, read), ct);
        }

        await blob.DisposeAsync();

        field = field.Trim();
        files.Add(new PayloadFile
        {
            Index = index,
            Field = field.Length > MaxFieldNameLength ? field[..MaxFieldNameLength] : field,
            FileName = fileName,
            ContentType = FileTypes.ContentType(extension),
            Size = size,
        });
    }
}
