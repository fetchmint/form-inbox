using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FormInbox.Core;
using FormInbox.Core.Conversion;
using FormInbox.Core.Engine;
using FormInbox.Core.Tests;
using FormInbox.Relay.Dataverse;

namespace FormInbox.Relay.Tests;

/// <summary>
/// End to end on fakes: the sample HTML forms, posted like a browser without JavaScript, go through the relay
/// (Azurite + fake Dataverse) and the sample rules turn the stored payload into the expected records.
/// </summary>
public sealed partial class SampleFormsTests
{
    private static readonly string Samples = Path.Combine(FindRepoRoot(), "samples");

    [Fact]
    public async Task Kayak_booking_becomes_contact_and_kayak_rental()
    {
        var org = new FakeOrg();
        var (evaluation, payload) = await SubmitAsync("kayak", new()
        {
            ["first_name"] = "Jan", ["last_name"] = "Peeters", ["email"] = "jan.peeters@example.be", ["phone"] = "+32 470 12 34 56",
            ["date"] = "14/03/2026", ["kayak"] = "double", ["people"] = "2", ["newsletter"] = "on",
            ["consent_version"] = "privacy-2026-01", ["website"] = "",
        }, "booking", "booking.pdf", "application/pdf", "%PDF-1.7 demo"u8.ToArray(), org);

        Assert.Equal(SubmissionStatus.Converted, evaluation.Status);
        var records = PlanExecutor.Execute(evaluation.Plan!, org);
        Assert.Equal(["contact", "kyk_kayakrental"], records.Select(r => r.Table));
        var contact = org.Created[0].Values;
        Assert.Equal(false, contact["donotbulkemail"]); // newsletter ticked
        var rental = org.Created[1].Values;
        Assert.Equal(new DateTime(2026, 3, 14), rental["kyk_startdate"]);
        Assert.Equal(100000001, ((ChoiceValue)rental["kyk_kayaktype"]!).Value);
        Assert.Equal(2, rental["kyk_people"]);
        Assert.Equal("main", evaluation.Plan!.AttachmentTarget);
        Assert.Equal("privacy-2026-01", payload.Values("consent_version").Single());
    }

    [Fact]
    public async Task Kayak_honeypot_is_spam()
    {
        var (evaluation, _) = await SubmitAsync("kayak", new()
        {
            ["first_name"] = "Bot", ["last_name"] = "Bot", ["email"] = "bot@example.com", ["date"] = "01/01/2026",
            ["kayak"] = "single", ["website"] = "http://cheap-pills.example",
        }, null, null, null, null, new FakeOrg());

        Assert.Equal(SubmissionStatus.Spam, evaluation.Status);
    }

    [Fact]
    public async Task Kayak_impossible_date_fails_with_a_reason()
    {
        var (evaluation, _) = await SubmitAsync("kayak", new()
        {
            ["first_name"] = "An", ["last_name"] = "Smet", ["email"] = "an@example.be", ["date"] = "31/02/2026", ["kayak"] = "single", ["website"] = "",
        }, null, null, null, null, new FakeOrg());

        Assert.Equal(SubmissionStatus.Failed, evaluation.Status);
        Assert.Equal("Column Start date expects a date, got '31/02/2026'.", evaluation.Outcome);
    }

    [Fact]
    public async Task Heat_pump_request_becomes_contact_account_and_case()
    {
        var org = new FakeOrg();
        var (evaluation, _) = await SubmitAsync("heat-pump", new()
        {
            ["first_name"] = "Els", ["last_name"] = "Maes", ["email"] = "els@northwind.example", ["phone"] = "+32 9 123 45 67",
            ["company"] = "Maes Bakkerij", ["problem"] = "Error code on the display", ["details"] = "E42 since this morning.",
            ["preferred_date"] = "2026-03-16", ["website"] = "",
        }, "photo", "display.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10], org);

        Assert.Equal(SubmissionStatus.Converted, evaluation.Status);
        PlanExecutor.Execute(evaluation.Plan!, org);
        Assert.Equal(["account", "contact", "incident"], org.Created.Select(c => c.Table));
        var incident = org.Created[2].Values;
        Assert.Equal("Error code on the display", incident["title"]);
        Assert.Equal(3, ((ChoiceValue)incident["caseorigincode"]!).Value);
        Assert.Equal(org.Created[1].Id, ((LookupValue)incident["customerid"]!).Id);
    }

    [Fact]
    public async Task Existing_customer_is_linked_and_needs_no_new_contact()
    {
        var org = new FakeOrg();
        var account = org.AddAccount("Maes Bakkerij");
        org.AddContact("els@northwind.example", "Els", "Maes", account: account);
        var (evaluation, _) = await SubmitAsync("heat-pump", new()
        {
            ["first_name"] = "Els", ["last_name"] = "Maes", ["email"] = "ELS@northwind.example ", ["problem"] = "No heating", ["website"] = "",
        }, null, null, null, null, org);

        PlanExecutor.Execute(evaluation.Plan!, org);
        Assert.Equal(["incident"], org.Created.Select(c => c.Table));
    }

    /// <summary>Posts the sample form's own field names (read from its HTML) through the relay, then runs the sample rules.</summary>
    private static async Task<(Evaluation, Payload)> SubmitAsync(string sample, Dictionary<string, string> values,
        string? fileField, string? fileName, string? contentType, byte[]? file, FakeOrg org)
    {
        var html = await File.ReadAllTextAsync(Path.Combine(Samples, sample, "index.html"));
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("enctype=\"multipart/form-data\"", html);
        var fieldNames = FieldName().Matches(html).Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Subset(fieldNames, values.Keys.ToHashSet());

        await using var relay = await TestRelay.StartAsync(form =>
        {
            form["fmint_locale"] = sample == "kayak" ? "nl-BE" : "en-GB";
            form["fmint_allowedorigins"] = TestRelay.Site;
        });

        using var content = new MultipartFormDataContent();
        foreach (var (name, value) in values) content.Add(new StringContent(value), name);
        if (fileField is not null)
        {
            Assert.Contains(fileField, fieldNames);
            var part = new ByteArrayContent(file!);
            part.Headers.ContentType = new MediaTypeHeaderValue(contentType!);
            content.Add(part, fileField, fileName!);
        }

        var result = await relay.PostDirectAsync(content);
        Assert.Equal(303, result.StatusCode);
        Assert.Equal(TestRelay.Site + "/thanks", result.Location);
        await relay.ProcessQueueAsync();

        var stored = Assert.Single(relay.Dataverse.All(Schema.Submissions));
        Assert.Equal(SubmissionStatus.New, (int)stored["fmint_status"]!);
        var payload = Payload.Parse((string)stored["fmint_payload"]!);
        Assert.Equal(fileField is null ? 0 : 1, payload.Files.Count);

        var rules = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(Samples, sample, "rules.json")))!.AsArray()
            .Select(r => new RuleRow
            {
                Id = Guid.NewGuid(), Name = (string)r!["name"]!, Order = (int)r["order"]!, Active = true,
                CreatedOn = DateTime.UtcNow, Definition = r["definition"]!.ToJsonString(),
            }).ToList();
        var input = new SubmissionInput { Id = Guid.NewGuid(), Payload = payload, Source = "direct", Locale = sample == "kayak" ? "nl-BE" : "en-GB" };
        var evaluation = new Planner(org).Evaluate(input, rules);
        Assert.True(evaluation.Errors.Count == 0, string.Join(" ", evaluation.Errors.Select(e => e.Message)));
        return (evaluation, payload);
    }

    [GeneratedRegex("<(?:input|select|textarea)[^>]*\\sname=\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex FieldName();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "FormInbox.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }
}
