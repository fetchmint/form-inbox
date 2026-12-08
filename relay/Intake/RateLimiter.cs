using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Azure;
using Azure.Data.Tables;
using FormInbox.Relay.Storage;

namespace FormInbox.Relay.Intake;

/// <summary>
/// Fixed-window counters in Table storage. Client IPs are never stored: only a salted SHA-256 hash, in a row
/// that carries its expiry and is deleted by the sweeper after two days.
/// </summary>
public sealed class RateLimiter(RelayStorage storage, TimeProvider time)
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    private const int MaxAttempts = 8;

    /// <summary>Counts this request against the client's limit per form; false when it's over.</summary>
    public async Task<bool> TryAcquireForClientAsync(Guid webFormId, string clientIp, int limit, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var window = now.ToUnixTimeSeconds() / (long)Window.TotalSeconds;
        var hash = Hash(await storage.GetSaltAsync(ct), webFormId, clientIp);
        var expires = DateTimeOffset.FromUnixTimeSeconds((window + 1) * (long)Window.TotalSeconds);
        return await IncrementAsync(webFormId, $"ip-{hash}-{window}", expires, ct) <= limit;
    }

    /// <summary>Counts a direct post against the form's daily cap (UTC day); false when it's over.</summary>
    public async Task<bool> TryAcquireDailyAsync(Guid webFormId, int cap, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var day = now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return await IncrementAsync(webFormId, $"day-{day}", new DateTimeOffset(now.UtcDateTime.Date.AddDays(1), TimeSpan.Zero), ct) <= cap;
    }

    private static string Hash(byte[] salt, Guid webFormId, string clientIp)
    {
        var input = Encoding.UTF8.GetBytes($"{webFormId:N}|{clientIp}");
        return Convert.ToHexStringLower(SHA256.HashData([.. salt, .. input]));
    }

    private async Task<int> IncrementAsync(Guid webFormId, string rowKey, DateTimeOffset expires, CancellationToken ct)
    {
        await storage.EnsureCreatedAsync(ct);
        var table = storage.RateLimits;
        var partition = webFormId.ToString("N");
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var existing = await table.GetEntityIfExistsAsync<TableEntity>(partition, rowKey, cancellationToken: ct);
            try
            {
                if (!existing.HasValue || existing.Value is null)
                {
                    await table.AddEntityAsync(new TableEntity(partition, rowKey) { ["Count"] = 1, ["ExpiresOn"] = expires }, ct);
                    return 1;
                }

                var entity = existing.Value;
                var count = (entity.GetInt32("Count") ?? 0) + 1;
                entity["Count"] = count;
                await table.UpdateEntityAsync(entity, entity.ETag, TableUpdateMode.Replace, ct);
                return count;
            }
            catch (RequestFailedException ex) when (ex.Status is 409 or 412)
            {
                // Another request counted at the same moment; read again.
            }
        }

        return int.MaxValue; // heavy contention on one counter means a flood: treat as over the limit
    }
}
