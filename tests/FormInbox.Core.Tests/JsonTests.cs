using System.Runtime.Serialization;
using FormInbox.Core;

namespace FormInbox.Core.Tests;

public class JsonTests
{
    [DataContract]
    public sealed class Sample
    {
        [DataMember(Name = "fields")] public Dictionary<string, string[]> Fields { get; set; } = new();
        [DataMember(Name = "name")] public string? Name { get; set; }
    }

    [Fact]
    public void Round_trips_simple_dictionaries_in_any_member_order()
    {
        var parsed = Json.Deserialize<Sample>("{\"name\":\"x\",\"fields\":{\"email\":[\"a@example.com\"],\"tags\":[\"a\",\"b\"]}}");
        Assert.Equal("x", parsed.Name);
        Assert.Equal(new[] { "a", "b" }, parsed.Fields["tags"]);
        var reordered = Json.Deserialize<Sample>("{\"fields\":{},\"name\":\"y\"}");
        Assert.Equal("y", reordered.Name);
        Assert.Contains("\"email\":[\"a@example.com\"]", Json.Serialize(parsed));
    }
}
