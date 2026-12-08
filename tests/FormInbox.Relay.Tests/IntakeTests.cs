using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FormInbox.Core;
using FormInbox.Relay.Storage;

namespace FormInbox.Relay.Tests;

public sealed class IntakeTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private static FormUrlEncodedContent Form(params (string Name, string Value)[] fields) =>
        new(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));

    private static MultipartFormDataContent Multipart(params (string Field, string FileName, byte[] Content)[] files)
    {
        var content = new MultipartFormDataContent { { new StringContent("jan@example.be"), "email" } };
        foreach (var (field, fileName, bytes) in files) content.Add(new ByteArrayContent(bytes), field, fileName);
        return content;
    }

    private static StringContent JsonBody(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<PointerMessage> SinglePointerAsync(TestRelay relay)
    {
        var messages = await relay.DrainQueueAsync();
        var message = Assert.Single(messages);
        return JsonSerializer.Deserialize<PointerMessage>(message, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    [Fact]
    public async Task Direct_post_is_stored_queued_and_redirected_to_the_thank_you_page()
    {
        await using var relay = await TestRelay.StartAsync();

        var result = await relay.PostDirectAsync(Form(("email", "jan@example.be"), ("interests", "sea"), ("interests", "river")));

        Assert.Equal(303, result.StatusCode);
        Assert.Equal(TestRelay.Site + "/thanks", result.Location);
        var pointer = await SinglePointerAsync(relay);
        Assert.Equal(TestRelay.FormKey, pointer.FormKey);
        Assert.Equal($"{relay.Storage.Names.Submissions}/{pointer.SubmissionId}/envelope.json", pointer.BlobPath);

        var envelope = await relay.Storage.ReadEnvelopeAsync(pointer.SubmissionId, CancellationToken.None);
        Assert.NotNull(envelope);
        Assert.Equal("direct", envelope.Source);
        Assert.Equal(TestRelay.WebFormId, envelope.WebFormId);
        var payload = Payload.Parse(envelope.Payload.GetRawText());
        Assert.Equal(["sea", "river"], payload.Fields["interests"]);
    }

    [Fact]
    public async Task Origin_null_is_redirected_to_the_error_url()
    {
        await using var relay = await TestRelay.StartAsync();

        var result = await relay.PostDirectAsync(Form(("email", "jan@example.be")), origin: "null");

        Assert.Equal(303, result.StatusCode);
        Assert.Equal(TestRelay.Site + "/oops?lang=nl&error=origin", result.Location);
        Assert.Empty(await relay.DrainQueueAsync());
    }

    [Theory]
    [InlineData("https://evil.example.com", false)]
    [InlineData("http://www.example.be", false)] // other scheme
    [InlineData("https://www.example.be:444", false)] // other port
    [InlineData("https://WWW.Example.BE:443", true)] // host case and default port don't matter
    [InlineData("https://booking.example.be:8443", true)]
    public async Task Origin_must_match_scheme_host_and_port(string origin, bool accepted)
    {
        await using var relay = await TestRelay.StartAsync();

        var result = await relay.PostDirectAsync(Form(("a", "b")), origin: origin);

        Assert.Equal(accepted ? TestRelay.Site + "/thanks" : TestRelay.Site + "/oops?lang=nl&error=origin", result.Location);
    }

    [Fact]
    public async Task Referer_is_used_when_origin_is_absent_and_posts_without_either_need_the_toggle()
    {
        await using var relay = await TestRelay.StartAsync();
        var viaReferer = await relay.PostAsync(TestRelay.FormKey, Form(("a", "b")), h => h.Referer = TestRelay.Site + "/contact?x=1");
        var without = await relay.PostDirectAsync(Form(("a", "b")), origin: null);

        Assert.Equal(TestRelay.Site + "/thanks", viaReferer.Location);
        Assert.EndsWith("error=origin", without.Location);

        await using var lenient = await TestRelay.StartAsync(f => f["fmint_allownoorigin"] = true);
        Assert.Equal(TestRelay.Site + "/thanks", (await lenient.PostDirectAsync(Form(("a", "b")), origin: null)).Location);
        Assert.Equal(TestRelay.Site + "/thanks", (await lenient.PostDirectAsync(Form(("a", "b")), origin: "null")).Location);
    }

    [Fact]
    public async Task Unknown_form_key_is_404_without_redirect()
    {
        await using var relay = await TestRelay.StartAsync();

        var result = await relay.PostDirectAsync(Form(("a", "b")), formKey: "doesNotExist1");

        Assert.Equal(404, result.StatusCode);
        Assert.Null(result.Location);
    }

    [Fact]
    public async Task Redirect_targets_off_the_allowed_origins_get_the_built_in_page()
    {
        await using var relay = await TestRelay.StartAsync(f =>
        {
            f["fmint_thankyouurl"] = "https://elsewhere.example.com/thanks";
            f["fmint_errorurl"] = null;
        });

        var accepted = await relay.PostDirectAsync(Form(("a", "<script>")));
        var rejected = await relay.PostDirectAsync(Form(("a", "b")), origin: "https://evil.example.com");

        Assert.Equal(200, accepted.StatusCode);
        Assert.Null(accepted.Location);
        Assert.Contains("Thank you", accepted.Body);
        Assert.DoesNotContain("<script>", accepted.Body);
        Assert.Equal(403, rejected.StatusCode);
        Assert.Null(rejected.Location);
    }

    [Fact]
    public async Task Wrong_or_missing_api_key_is_401()
    {
        await using var relay = await TestRelay.StartAsync();

        var wrong = await relay.PostApiAsync(JsonBody("""{"email":"jan@example.be"}"""), apiKey: "not-the-key");
        var jsonWithoutKey = await relay.PostApiAsync(JsonBody("""{"email":"jan@example.be"}"""), apiKey: null);

        Assert.Equal(401, wrong.StatusCode);
        Assert.Equal("""{"error":"unauthorized"}""", wrong.Body);
        Assert.Equal(401, jsonWithoutKey.StatusCode);
        Assert.Empty(await relay.DrainQueueAsync());
    }

    [Fact]
    public async Task Api_key_on_a_form_without_a_key_hash_is_401()
    {
        await using var relay = await TestRelay.StartAsync(f => f["fmint_apikeyhash"] = null);

        var result = await relay.PostApiAsync(JsonBody("{}"));

        Assert.Equal(401, result.StatusCode);
    }

    [Fact]
    public async Task Api_retry_with_the_same_idempotency_key_returns_the_same_receipt()
    {
        await using var relay = await TestRelay.StartAsync();
        const string body = """{"email":"jan@example.be"}""";

        var first = await relay.PostApiAsync(JsonBody(body), idempotencyKey: "order-1234");
        var retry = await relay.PostApiAsync(JsonBody(body), idempotencyKey: "order-1234");
        var other = await relay.PostApiAsync(JsonBody(body), idempotencyKey: "order-5678");

        Assert.Equal(202, first.StatusCode);
        Assert.Equal(202, retry.StatusCode);
        Assert.Equal(first.Body, retry.Body);
        Assert.NotEqual(first.Body, other.Body);
        var expected = DeterministicId.ForIdempotencyKey(TestRelay.WebFormId, "order-1234");
        Assert.Equal($$"""{"submissionId":"{{expected}}"}""", first.Body);
        Assert.Equal(2, (await relay.DrainQueueAsync()).Count); // the retry wasn't stored or queued again
    }

    [Fact]
    public async Task Nested_json_becomes_dotted_field_names()
    {
        await using var relay = await TestRelay.StartAsync();

        var result = await relay.PostApiAsync(JsonBody("""
            {"email":"jan@example.be","address":{"city":"Gent"},"tags":["a","b"],"items":[{"name":"x"}],"n":12.5,"ok":true,"none":null}
            """));

        Assert.Equal(202, result.StatusCode);
        var pointer = await SinglePointerAsync(relay);
        var envelope = await relay.Storage.ReadEnvelopeAsync(pointer.SubmissionId, CancellationToken.None);
        var fields = Payload.Parse(envelope!.Payload.GetRawText()).Fields;
        Assert.Equal("api", envelope.Source);
        Assert.Equal(["Gent"], fields["address.city"]);
        Assert.Equal(["a", "b"], fields["tags"]);
        Assert.Equal(["x"], fields["items.0.name"]);
        Assert.Equal(["12.5"], fields["n"]);
        Assert.Equal(["true"], fields["ok"]);
        Assert.Equal([""], fields["none"]);
    }

    [Fact]
    public async Task A_200_KB_payload_is_accepted()
    {
        await using var relay = await TestRelay.StartAsync();
        var message = new string('x', 200 * 1024);

        var direct = await relay.PostDirectAsync(Form(("email", "jan@example.be"), ("message", message)));
        var api = await relay.PostApiAsync(JsonBody(JsonSerializer.Serialize(new { message })));

        Assert.Equal(TestRelay.Site + "/thanks", direct.Location);
        Assert.Equal(202, api.StatusCode);
        var messages = await relay.DrainQueueAsync();
        Assert.Equal(2, messages.Count);
        await relay.Worker.ProcessAsync(messages[0], CancellationToken.None);
        var submission = Assert.Single(relay.Dataverse.All("fmint_submissions"));
        Assert.Contains(message, (string?)submission["fmint_payload"]);
    }

    [Fact]
    public async Task Files_are_streamed_to_blob_storage()
    {
        await using var relay = await TestRelay.StartAsync();

        var result = await relay.PostDirectAsync(Multipart(("photo", @"C:\Users\jan\pump photo.png", Png)));

        Assert.Equal(TestRelay.Site + "/thanks", result.Location);
        var pointer = await SinglePointerAsync(relay);
        var envelope = await relay.Storage.ReadEnvelopeAsync(pointer.SubmissionId, CancellationToken.None);
        var file = Assert.Single(Payload.Parse(envelope!.Payload.GetRawText()).Files);
        Assert.Equal("pump photo.png", file.FileName);
        Assert.Equal("image/png", file.ContentType);
        Assert.Equal("photo", file.Field);
        Assert.Equal(Png.Length, file.Size);
        Assert.Equal(Png, await relay.Storage.ReadFileAsync(pointer.SubmissionId, 0, CancellationToken.None));
    }

    [Fact]
    public async Task Empty_file_inputs_are_ignored()
    {
        await using var relay = await TestRelay.StartAsync();
        var content = Multipart();
        var empty = new ByteArrayContent([]);
        empty.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = "\"photo\"", FileName = "\"\"" };
        content.Add(empty);

        var result = await relay.PostDirectAsync(content);

        Assert.Equal(TestRelay.Site + "/thanks", result.Location);
        var pointer = await SinglePointerAsync(relay);
        var envelope = await relay.Storage.ReadEnvelopeAsync(pointer.SubmissionId, CancellationToken.None);
        Assert.Empty(Payload.Parse(envelope!.Payload.GetRawText()).Files);
    }

    [Fact]
    public async Task A_file_whose_bytes_dont_match_its_extension_is_rejected_and_nothing_is_kept()
    {
        await using var relay = await TestRelay.StartAsync();

        var result = await relay.PostDirectAsync(Multipart(("photo", "ok.png", Png), ("cv", "cv.pdf", "MZ this is an exe"u8.ToArray())));

        Assert.Equal(TestRelay.Site + "/oops?lang=nl&error=invalid", result.Location);
        Assert.Empty(await relay.DrainQueueAsync());
        Assert.Empty(await relay.BlobNamesAsync()); // the png written before the bad file was removed
    }

    [Fact]
    public async Task Extensions_outside_the_allow_list_are_rejected()
    {
        await using var relay = await TestRelay.StartAsync();

        var result = await relay.PostApiAsync(Multipart(("tool", "setup.exe", "MZ"u8.ToArray())));

        Assert.Equal(400, result.StatusCode);
        Assert.Equal("""{"error":"invalid"}""", result.Body);
    }

    [Fact]
    public async Task Limits_on_files_file_size_fields_and_request_size_give_too_large()
    {
        await using var relay = await TestRelay.StartAsync(f =>
        {
            f["fmint_maxfiles"] = 1;
            f["fmint_maxfilekb"] = 1;
            f["fmint_maxfields"] = 3;
            f["fmint_maxrequestmb"] = 1;
        });
        var bigPng = Png.Concat(new byte[2048]).ToArray();

        var tooManyFiles = await relay.PostDirectAsync(Multipart(("a", "a.png", Png), ("b", "b.png", Png)));
        var tooBigFile = await relay.PostDirectAsync(Multipart(("a", "a.png", bigPng)));
        var tooManyFields = await relay.PostDirectAsync(Form(("a", "1"), ("b", "2"), ("c", "3"), ("d", "4")));
        var tooBigRequest = await relay.PostApiAsync(JsonBody(JsonSerializer.Serialize(new { m = new string('x', 1_100_000) })));

        Assert.All([tooManyFiles, tooBigFile, tooManyFields], r => Assert.Equal(TestRelay.Site + "/oops?lang=nl&error=too_large", r.Location));
        Assert.Equal(413, tooBigRequest.StatusCode);
        Assert.Empty(await relay.DrainQueueAsync());
        Assert.Empty(await relay.BlobNamesAsync());
    }

    [Fact]
    public async Task A_payload_over_the_column_limit_is_too_large()
    {
        await using var relay = await TestRelay.StartAsync(f => f["fmint_maxrequestmb"] = 5);

        var result = await relay.PostApiAsync(JsonBody(JsonSerializer.Serialize(new { a = new string('x', 600_000), b = new string('y', 600_000) })));

        Assert.Equal(413, result.StatusCode);
    }

    [Fact]
    public async Task Rate_limit_per_client_ip_redirects_with_rate_limited()
    {
        await using var relay = await TestRelay.StartAsync(f => f["fmint_ratelimit"] = 2);

        var results = new List<string?>();
        for (var i = 0; i < 3; i++) results.Add((await relay.PostDirectAsync(Form(("a", "b")), ip: "10.0.0.1, 203.0.113.9")).Location);
        var otherClient = await relay.PostDirectAsync(Form(("a", "b")), ip: "10.0.0.1, 203.0.113.10");
        relay.Time.Now += TimeSpan.FromMinutes(11);
        var nextWindow = await relay.PostDirectAsync(Form(("a", "b")), ip: "10.0.0.1, 203.0.113.9");

        Assert.Equal([TestRelay.Site + "/thanks", TestRelay.Site + "/thanks", TestRelay.Site + "/oops?lang=nl&error=rate_limited"], results);
        Assert.Equal(TestRelay.Site + "/thanks", otherClient.Location); // only the rightmost X-Forwarded-For entry counts
        Assert.Equal(TestRelay.Site + "/thanks", nextWindow.Location);

        // Only hashes are stored: no IP address in the table.
        await foreach (var row in relay.Storage.RateLimits.QueryAsync<Azure.Data.Tables.TableEntity>(cancellationToken: TestContext.Current.CancellationToken))
        {
            Assert.DoesNotContain("203.0.113", row.RowKey);
        }
    }

    [Fact]
    public async Task Daily_cap_applies_to_direct_posts_only()
    {
        await using var relay = await TestRelay.StartAsync(f => f["fmint_dailycap"] = 1);

        var first = await relay.PostDirectAsync(Form(("a", "b")), ip: "203.0.113.1");
        var second = await relay.PostDirectAsync(Form(("a", "b")), ip: "203.0.113.2");
        var api = await relay.PostApiAsync(JsonBody("{}"));

        Assert.Equal(TestRelay.Site + "/thanks", first.Location);
        Assert.EndsWith("error=rate_limited", second.Location);
        Assert.Equal(202, api.StatusCode);
    }

    [Fact]
    public async Task Dataverse_outage_during_form_lookup_is_503()
    {
        await using var relay = await TestRelay.StartAsync();
        relay.Dataverse.Fail(10);

        var result = await relay.PostApiAsync(JsonBody("{}"));

        Assert.Equal(503, result.StatusCode);
    }

    [Fact]
    public async Task Logs_contain_no_submitted_values()
    {
        await using var relay = await TestRelay.StartAsync();

        await relay.PostDirectAsync(Form(("email", "jan@example.be")), ip: "203.0.113.77");
        await relay.ProcessQueueAsync();

        Assert.Contains(relay.Logs.Entries, e => e.EventName == "SubmissionAccepted");
        Assert.DoesNotContain(relay.Logs.Entries, e => e.Message.Contains("jan@", StringComparison.Ordinal) || e.Message.Contains("203.0.113", StringComparison.Ordinal));
    }
}
