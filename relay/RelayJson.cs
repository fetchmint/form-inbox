using System.Text.Json;

namespace FormInbox.Relay;

internal static class RelayJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
