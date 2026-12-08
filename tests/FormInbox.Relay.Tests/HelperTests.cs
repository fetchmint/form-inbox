using FormInbox.Relay.Dataverse;
using FormInbox.Relay.Intake;

namespace FormInbox.Relay.Tests;

public sealed class HelperTests
{
    [Theory]
    [InlineData("https://WWW.Example.be", "https://www.example.be:443")]
    [InlineData("https://www.example.be:443/contact?x=1", "https://www.example.be:443")]
    [InlineData("http://localhost:8401", "http://localhost:8401")]
    [InlineData("http://example.be", "http://example.be:80")]
    [InlineData("null", null)]
    [InlineData("ftp://example.be", null)]
    [InlineData("", null)]
    public void Origins_are_normalised(string input, string? expected) => Assert.Equal(expected, Origins.Normalize(input));

    [Theory]
    [InlineData("https://a.be/oops", "https://a.be/oops?error=origin")]
    [InlineData("https://a.be/oops?lang=nl", "https://a.be/oops?lang=nl&error=origin")]
    [InlineData("https://a.be/oops?", "https://a.be/oops?error=origin")]
    [InlineData("https://a.be/oops#top", "https://a.be/oops?error=origin#top")]
    public void Error_code_is_added_to_the_query(string url, string expected) => Assert.Equal(expected, Origins.AddQuery(url, "error", "origin"));

    [Theory]
    [InlineData(@"C:\fakepath\report.pdf", "report.pdf")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("invoice\u202Efdp.exe", "invoicefdp.exe")]
    [InlineData("a\u0000b<>.txt", "ab.txt")]
    [InlineData("", "file")]
    [InlineData("...", "file")]
    public void File_names_are_sanitised(string raw, string expected) => Assert.Equal(expected, FileTypes.SanitizeFileName(raw));

    [Fact]
    public void Long_file_names_keep_their_extension()
    {
        var name = FileTypes.SanitizeFileName(new string('a', 300) + ".pdf");
        Assert.Equal(FileTypes.MaxFileNameLength, name.Length);
        Assert.EndsWith(".pdf", name);
    }

    [Fact]
    public void OData_literals_are_escaped_and_names_checked()
    {
        Assert.Equal("'O''Brien'", OData.Literal("O'Brien"));
        Assert.Equal("fmint_webforms", OData.Name("fmint_webforms"));
        Assert.Throws<ArgumentException>(() => OData.Name("fmint_webforms?$filter=x"));
        Assert.Throws<ArgumentException>(() => OData.Name("Contact"));
    }

    [Fact]
    public void Magic_bytes_are_checked_per_extension()
    {
        Assert.True(FileTypes.Matches(".pdf", "%PDF-1.7"u8));
        Assert.False(FileTypes.Matches(".pdf", "MZ"u8));
        Assert.True(FileTypes.Matches(".docx", [0x50, 0x4B, 0x03, 0x04, 0x14]));
        Assert.True(FileTypes.Matches(".txt", "hello"u8));
        Assert.False(FileTypes.Matches(".txt", [0x68, 0x00, 0x69]));
    }
}

public class WebFormCacheTests
{
    [Fact]
    public async Task Random_key_floods_are_capped_per_minute()
    {
        await using var relay = await TestRelay.StartAsync();
        var cache = new FormInbox.Relay.Intake.WebFormCache(
            new FormInbox.Relay.Dataverse.DataverseClient(new HttpClient(relay.Dataverse), new FakeCredential(),
                new FormInbox.Relay.Dataverse.DataverseOptions { Url = new Uri("https://contoso.crm4.dynamics.com"), Delay = (_, _) => Task.CompletedTask },
                relay.Logs.CreateLogger<FormInbox.Relay.Dataverse.DataverseClient>()),
            relay.Time);

        Assert.NotNull(await cache.GetAsync(TestRelay.FormKey, CancellationToken.None));
        for (var i = 0; i < 200; i++) await cache.GetAsync($"random{i}", CancellationToken.None);
        var queries = relay.Dataverse.Requests.Count;

        Assert.True(queries <= 120, $"{queries} Dataverse queries");
        Assert.NotNull(await cache.GetAsync(TestRelay.FormKey, CancellationToken.None)); // the real form is still cached
    }
}
