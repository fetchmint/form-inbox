using System.Net;
using System.Text.Json.Nodes;
using FormInbox.Core;
using FormInbox.Relay.Dataverse;
using Microsoft.Extensions.Logging;

namespace FormInbox.Relay.Tests;

public sealed class WorkerTests
{
    private const string Submissions = "fmint_submissions";
    private const string Notes = "annotations";

    private static readonly byte[] Pdf = "%PDF-1.7 test"u8.ToArray();
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Posts a direct submission with two files and returns the queued message.</summary>
    private static async Task<string> SubmitAsync(TestRelay relay)
    {
        var content = new MultipartFormDataContent
        {
            { new StringContent("jan@example.be"), "email" },
            { new StringContent("Jan"), "first_name" },
            { new ByteArrayContent(Png), "photo", "pump.png" },
            { new ByteArrayContent(Pdf), "quote", "quote.pdf" },
        };
        var result = await relay.PostDirectAsync(content);
        Assert.Equal(303, result.StatusCode);
        return Assert.Single(await relay.DrainQueueAsync());
    }

    private static Guid IdOf(string message) => Guid.Parse((string)JsonNode.Parse(message)!["submissionId"]!);

    /// <summary>Runs the worker the way the queue does: a failed run leaves the message for redelivery.</summary>
    private static async Task<int> ProcessWithRedeliveryAsync(TestRelay relay, string message, int maxDeliveries = 10)
    {
        for (var delivery = 1; delivery <= maxDeliveries; delivery++)
        {
            try
            {
                await relay.Worker.ProcessAsync(message, CancellationToken.None);
                return delivery;
            }
            catch (DataverseException ex) when (ex.IsTransient)
            {
                // The queue would make the message visible again after the visibility timeout.
            }
        }

        throw new Xunit.Sdk.XunitException("The message was never processed.");
    }

    [Fact]
    public async Task Worker_creates_the_submission_and_notes_sets_new_and_deletes_the_blobs()
    {
        await using var relay = await TestRelay.StartAsync();
        var message = await SubmitAsync(relay);
        var id = IdOf(message);

        await relay.Worker.ProcessAsync(message, CancellationToken.None);

        var submission = relay.Dataverse.Get(Submissions, id)!;
        Assert.Equal(SubmissionStatus.New, (int)submission["fmint_status"]!);
        Assert.Equal(SubmissionSource.Direct, (int)submission["fmint_source"]!);
        Assert.Equal($"/fmint_webforms({TestRelay.WebFormId})", (string?)submission["fmint_WebFormId@odata.bind"]);
        Assert.StartsWith("Contact form ", (string?)submission["fmint_name"]);
        Assert.EndsWith(" UTC", (string?)submission["fmint_name"]);
        Assert.Equal(["jan@example.be"], Payload.Parse((string)submission["fmint_payload"]!).Fields["email"]);

        var note = relay.Dataverse.Get(Notes, DeterministicId.ForSubmissionFile(id, 0))!;
        Assert.Equal("Attachment 1: pump.png", (string?)note["subject"]);
        Assert.Equal("field=photo", (string?)note["notetext"]);
        Assert.Equal("image/png", (string?)note["mimetype"]);
        Assert.Equal(Convert.ToBase64String(Png), (string?)note["documentbody"]);
        Assert.Equal($"/fmint_submissions({id})", (string?)note["objectid_fmint_submission@odata.bind"]);
        Assert.Equal("fmint_submission", (string?)note["objecttypecode"]);
        Assert.NotNull(relay.Dataverse.Get(Notes, DeterministicId.ForSubmissionFile(id, 1)));

        Assert.Empty(await relay.BlobNamesAsync());
        var known = (string?)relay.Dataverse.Get("fmint_webforms", TestRelay.WebFormId)!["fmint_knownfields"];
        Assert.Equal(["email", "first_name", "photo", "quote"], known!.Split('\n'));
    }

    [Fact]
    public async Task Three_dataverse_outages_lose_nothing()
    {
        await using var relay = await TestRelay.StartAsync();
        var message = await SubmitAsync(relay);
        var id = IdOf(message);

        // Each outage outlasts the client's own retries, so the queue has to redeliver.
        relay.Dataverse.Fail(4, when: FakeDataverse.To(Submissions, "PATCH"));
        relay.Dataverse.Fail(4, when: FakeDataverse.To(Notes, "PATCH"));
        relay.Dataverse.Fail(4, HttpStatusCode.TooManyRequests, FakeDataverse.To(Submissions, "GET"), retryAfter: "0");

        var deliveries = await ProcessWithRedeliveryAsync(relay, message);

        Assert.Equal(4, deliveries);
        Assert.Single(relay.Dataverse.All(Submissions));
        Assert.Equal(SubmissionStatus.New, (int)relay.Dataverse.Get(Submissions, id)!["fmint_status"]!);
        Assert.Equal(2, relay.Dataverse.All(Notes).Count);
        Assert.Empty(await relay.BlobNamesAsync());
        Assert.Contains(relay.Logs.Entries, e => e.EventName == "DataverseRetry");
    }

    [Fact]
    public async Task Short_outages_are_absorbed_by_the_client_retries()
    {
        await using var relay = await TestRelay.StartAsync();
        var message = await SubmitAsync(relay);
        relay.Dataverse.Fail(3, HttpStatusCode.ServiceUnavailable);

        await relay.Worker.ProcessAsync(message, CancellationToken.None);

        Assert.Equal(SubmissionStatus.New, (int)relay.Dataverse.Get(Submissions, IdOf(message))!["fmint_status"]!);
    }

    [Fact]
    public async Task A_duplicate_queue_message_creates_one_submission_and_one_set_of_notes()
    {
        await using var relay = await TestRelay.StartAsync();
        var message = await SubmitAsync(relay);

        await Task.WhenAll(relay.Worker.ProcessAsync(message, CancellationToken.None), relay.Worker.ProcessAsync(message, CancellationToken.None));
        await relay.Worker.ProcessAsync(message, CancellationToken.None);

        Assert.Single(relay.Dataverse.All(Submissions));
        Assert.Equal(2, relay.Dataverse.All(Notes).Count);
        Assert.Equal(SubmissionStatus.New, (int)relay.Dataverse.Get(Submissions, IdOf(message))!["fmint_status"]!);
    }

    /// <summary>An API post with an Idempotency-Key, so the submission id is known, then its queue message.</summary>
    private static async Task<string> SubmitApiAsync(TestRelay relay, string key)
    {
        var result = await relay.PostApiAsync(new StringContent("""{"email":"jan@example.be"}""", System.Text.Encoding.UTF8, "application/json"), idempotencyKey: key);
        Assert.Equal(202, result.StatusCode);
        return Assert.Single(await relay.DrainQueueAsync());
    }

    [Fact]
    public async Task A_converted_submission_stays_converted_when_its_message_comes_again()
    {
        await using var relay = await TestRelay.StartAsync();
        var message = await SubmitApiAsync(relay, "order-1");
        var id = IdOf(message);
        await relay.Worker.ProcessAsync(message, CancellationToken.None);
        relay.Dataverse.Get(Submissions, id)!["fmint_status"] = SubmissionStatus.Converted; // the plug-in converted it
        var patchesBefore = relay.Dataverse.Requests.Count(r => r.StartsWith("PATCH /api/data/v9.2/fmint_submissions", StringComparison.Ordinal));

        // A late API retry stores the submission again (its blobs were already cleaned up) and queues it.
        var again = await SubmitApiAsync(relay, "order-1");
        Assert.Equal(id, IdOf(again));
        await relay.Worker.ProcessAsync(again, CancellationToken.None);

        Assert.Equal(SubmissionStatus.Converted, (int)relay.Dataverse.Get(Submissions, id)!["fmint_status"]!);
        var patchesAfter = relay.Dataverse.Requests.Count(r => r.StartsWith("PATCH /api/data/v9.2/fmint_submissions", StringComparison.Ordinal));
        Assert.Equal(patchesBefore + 1, patchesAfter); // only the create-only attempt, which got 412
        Assert.Single(relay.Dataverse.All(Submissions));
    }

    [Fact]
    public async Task A_refused_attachment_puts_the_submission_in_needs_attention_and_files_it()
    {
        await using var relay = await TestRelay.StartAsync();
        var message = await SubmitAsync(relay);
        var id = IdOf(message);
        relay.Dataverse.Refuse(
            r => FakeDataverse.To(Notes, "PATCH")(r) && r.RequestUri!.AbsolutePath.Contains(DeterministicId.ForSubmissionFile(id, 1).ToString(), StringComparison.Ordinal),
            HttpStatusCode.BadRequest,
            "The attachment is larger than the maximum size.");

        await relay.Worker.ProcessAsync(message, CancellationToken.None);

        var submission = relay.Dataverse.Get(Submissions, id)!;
        Assert.Equal(SubmissionStatus.NeedsAttention, (int)submission["fmint_status"]!);
        var outcome = (string)submission["fmint_outcome"]!;
        Assert.Contains("quote.pdf", outcome);
        Assert.Contains("larger than the maximum size", outcome);
        Assert.Empty(await relay.BlobNamesAsync()); // filed: a later delete must not be undone by the sweeper
        Assert.Contains(relay.Logs.Entries, e => e.EventName == "SubmissionPermanentFailure" && e.Level == LogLevel.Error);
        Assert.DoesNotContain(relay.Logs.Entries, e => e.Message.Contains("quote.pdf", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refused_submission_is_created_as_needs_attention()
    {
        await using var relay = await TestRelay.StartAsync();
        var message = await SubmitAsync(relay);
        var id = IdOf(message);
        relay.Dataverse.Fail(1, HttpStatusCode.BadRequest, FakeDataverse.To(Submissions, "PATCH"), message: "Payload rejected.");

        await relay.Worker.ProcessAsync(message, CancellationToken.None);

        var submission = relay.Dataverse.Get(Submissions, id)!;
        Assert.Equal(SubmissionStatus.NeedsAttention, (int)submission["fmint_status"]!);
        Assert.Contains("Payload rejected.", (string?)submission["fmint_outcome"]);
        Assert.Empty(relay.Dataverse.All(Notes));
    }

    [Fact]
    public async Task A_missing_envelope_finishes_quietly()
    {
        await using var relay = await TestRelay.StartAsync();
        var message = await SubmitAsync(relay);
        await relay.Storage.DeleteSubmissionAsync(IdOf(message), CancellationToken.None);

        await relay.Worker.ProcessAsync(message, CancellationToken.None);

        Assert.Empty(relay.Dataverse.All(Submissions));
        Assert.Contains(relay.Logs.Entries, e => e.EventName == "EnvelopeMissing");
    }

    [Fact]
    public async Task Known_fields_are_only_written_when_a_new_name_arrives()
    {
        await using var relay = await TestRelay.StartAsync();
        await relay.Worker.ProcessAsync(await SubmitApiAsync(relay, "a"), CancellationToken.None);
        var writes = relay.Dataverse.Requests.Count(r => r.StartsWith("PATCH /api/data/v9.2/fmint_webforms", StringComparison.Ordinal));

        await relay.Worker.ProcessAsync(await SubmitApiAsync(relay, "b"), CancellationToken.None);

        Assert.Equal(1, writes);
        Assert.Equal(writes, relay.Dataverse.Requests.Count(r => r.StartsWith("PATCH /api/data/v9.2/fmint_webforms", StringComparison.Ordinal)));
    }
}
