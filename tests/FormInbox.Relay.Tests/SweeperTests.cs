using FormInbox.Core;
using Microsoft.Extensions.Logging;

namespace FormInbox.Relay.Tests;

public sealed class SweeperTests
{
    private static async Task<Guid> StoreUnprocessedAsync(TestRelay relay)
    {
        var result = await relay.PostDirectAsync(new FormUrlEncodedContent([new("email", "jan@example.be")]));
        Assert.Equal(303, result.StatusCode);
        await relay.DrainQueueAsync(); // the message is lost (e.g. it went to the poison queue)
        var blob = Assert.Single(await relay.BlobNamesAsync());
        return Guid.Parse(blob[..36]);
    }

    [Fact]
    public async Task Fresh_envelopes_are_left_alone()
    {
        await using var relay = await TestRelay.StartAsync();
        await StoreUnprocessedAsync(relay);

        var result = await relay.Sweeper.SweepAsync(DateTimeOffset.UtcNow.AddMinutes(30), CancellationToken.None);

        Assert.Equal(0, result.Requeued);
        Assert.Empty(await relay.DrainQueueAsync());
    }

    [Fact]
    public async Task Envelopes_older_than_an_hour_without_a_submission_are_requeued_and_then_filed()
    {
        await using var relay = await TestRelay.StartAsync();
        var id = await StoreUnprocessedAsync(relay);

        var result = await relay.Sweeper.SweepAsync(DateTimeOffset.UtcNow.AddHours(2), CancellationToken.None);
        await relay.ProcessQueueAsync();

        Assert.Equal(1, result.Requeued);
        Assert.Equal(SubmissionStatus.New, (int)relay.Dataverse.Get("fmint_submissions", id)!["fmint_status"]!);
        Assert.Empty(await relay.BlobNamesAsync());
    }

    [Fact]
    public async Task Envelopes_whose_submission_moved_on_are_left_for_the_lifecycle_rule()
    {
        await using var relay = await TestRelay.StartAsync();
        var id = await StoreUnprocessedAsync(relay);
        relay.Dataverse.Put("fmint_submissions", id, new() { ["fmint_status"] = SubmissionStatus.NeedsAttention });

        var result = await relay.Sweeper.SweepAsync(DateTimeOffset.UtcNow.AddDays(8), CancellationToken.None);

        Assert.Equal(0, result.Requeued);
        Assert.Equal(0, result.GaveUp);
        Assert.Single(await relay.BlobNamesAsync());
    }

    [Fact]
    public async Task After_seven_days_the_sweeper_gives_up_once_and_keeps_the_blob()
    {
        await using var relay = await TestRelay.StartAsync();
        var id = await StoreUnprocessedAsync(relay);
        var later = DateTimeOffset.UtcNow.AddDays(8);

        var first = await relay.Sweeper.SweepAsync(later, CancellationToken.None);
        var second = await relay.Sweeper.SweepAsync(later.AddDays(1), CancellationToken.None);

        Assert.Equal(1, first.GaveUp);
        Assert.Equal(0, second.GaveUp);
        Assert.Empty(await relay.DrainQueueAsync());
        Assert.Single(await relay.BlobNamesAsync());
        var gaveUp = Assert.Single(relay.Logs.Entries, e => e.EventName == "SubmissionGaveUp");
        Assert.Equal(LogLevel.Error, gaveUp.Level);
        Assert.Contains(id.ToString(), gaveUp.Message);
    }

    [Fact]
    public async Task Old_rate_limit_rows_are_deleted()
    {
        await using var relay = await TestRelay.StartAsync();
        await relay.PostDirectAsync(new FormUrlEncodedContent([new("a", "b")]));

        var today = await relay.Sweeper.SweepAsync(DateTimeOffset.UtcNow, CancellationToken.None);
        var later = await relay.Sweeper.SweepAsync(DateTimeOffset.UtcNow.AddDays(3), CancellationToken.None);

        Assert.Equal(0, today.RateRowsDeleted);
        Assert.Equal(2, later.RateRowsDeleted); // the client counter and the daily counter
    }
}
