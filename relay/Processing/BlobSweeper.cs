using Azure.Data.Tables;
using Azure.Storage.Blobs.Models;
using FormInbox.Core;
using FormInbox.Relay.Dataverse;
using FormInbox.Relay.Storage;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace FormInbox.Relay.Processing;

/// <summary>
/// Daily safety net. A stored envelope older than an hour whose Submission doesn't exist yet (or is still
/// Receiving) is put back on the queue; after 7 days it raises <c>SubmissionGaveUp</c> once and the blob is kept.
/// Also removes rate-limit rows older than two days.
/// </summary>
public sealed class BlobSweeper(RelayStorage storage, DataverseClient dataverse, TimeProvider time, ILogger<BlobSweeper> logger)
{
    public static readonly TimeSpan RequeueAfter = TimeSpan.FromHours(1);
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(7);
    public static readonly TimeSpan RateRowsKeptFor = TimeSpan.FromDays(2);
    public const string GaveUpMetadata = "gaveup";

    public sealed record Result(int Checked, int Requeued, int GaveUp, int RateRowsDeleted);

    [Function("SweepBlobs")]
    public Task Run([TimerTrigger("0 30 3 * * *")] TimerInfo timer, CancellationToken ct) => SweepAsync(time.GetUtcNow(), ct);

    public async Task<Result> SweepAsync(DateTimeOffset now, CancellationToken ct)
    {
        await storage.EnsureCreatedAsync(ct);
        int @checked = 0, requeued = 0, gaveUp = 0;
        await foreach (var blob in storage.Submissions.GetBlobsAsync(new Azure.Storage.Blobs.Models.GetBlobsOptions { Traits = BlobTraits.Metadata }, ct))
        {
            if (RelayStorage.SubmissionIdOfEnvelope(blob.Name) is not { } id) continue;
            var age = now - (blob.Properties.CreatedOn ?? blob.Properties.LastModified ?? now);
            if (age < RequeueAfter) continue;
            @checked++;

            if (!await NeedsFilingAsync(id, ct)) continue; // past Receiving: the worker or the lifecycle rule cleans up

            if (age >= GiveUpAfter)
            {
                if (blob.Metadata.TryGetValue(GaveUpMetadata, out var flag) && flag == "true") continue; // alert once
                logger.SubmissionGaveUp(id, (int)age.TotalHours);
                var metadata = new Dictionary<string, string>(blob.Metadata) { [GaveUpMetadata] = "true" };
                await storage.Submissions.GetBlobClient(blob.Name).SetMetadataAsync(metadata, cancellationToken: ct);
                gaveUp++;
                continue;
            }

            var envelope = await storage.ReadEnvelopeAsync(id, ct);
            if (envelope is null) continue;
            await storage.EnqueueAsync(id, envelope.FormKey, now, ct);
            logger.SweepRequeued(id, (int)age.TotalHours);
            requeued++;
        }

        var deleted = await DeleteOldRateRowsAsync(now - RateRowsKeptFor, ct);
        logger.SweepCompleted(@checked, requeued, gaveUp, deleted);
        return new Result(@checked, requeued, gaveUp, deleted);
    }

    private async Task<bool> NeedsFilingAsync(Guid id, CancellationToken ct)
    {
        try
        {
            var state = await dataverse.GetSubmissionStateAsync(id, ct);
            return state is null || state.Status == SubmissionStatus.Receiving;
        }
        catch (Exception ex) when (ex is DataverseException or HttpRequestException)
        {
            return true; // can't tell: putting it back on the queue is always safe
        }
    }

    private async Task<int> DeleteOldRateRowsAsync(DateTimeOffset cutoff, CancellationToken ct)
    {
        var deleted = 0;
        var filter = TableClient.CreateQueryFilter($"Timestamp lt {cutoff}");
        await foreach (var row in storage.RateLimits.QueryAsync<TableEntity>(filter, select: ["PartitionKey", "RowKey"], cancellationToken: ct))
        {
            await storage.RateLimits.DeleteEntityAsync(row.PartitionKey, row.RowKey, Azure.ETag.All, ct);
            deleted++;
        }

        return deleted;
    }
}
