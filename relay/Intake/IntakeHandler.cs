using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FormInbox.Core;
using FormInbox.Relay.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using MediaTypes = FormInbox.Relay.Intake.SubmissionReader.MediaTypes;

namespace FormInbox.Relay.Intake;

/// <summary>
/// <c>POST /f/{formKey}</c>. The front door only: authenticate the sender (allowed origin or API key), limit the
/// rate, store the raw submission unchanged (files, then envelope, then queue pointer), then answer.
/// No business logic, no field validation.
/// </summary>
public sealed class IntakeHandler(WebFormCache forms, RateLimiter limiter, RelayStorage storage, TimeProvider time, ILogger<IntakeHandler> logger)
{
    public const string ApiKeyHeader = "X-Api-Key";
    public const string IdempotencyKeyHeader = "Idempotency-Key";
    public const int MaxIdempotencyKeyLength = 200;

    public async Task<RelayResult> HandleAsync(HttpRequest request, string formKey, CancellationToken ct)
    {
        // API keys are only ever read from this header; the query string is never looked at.
        var api = request.Headers.ContainsKey(ApiKeyHeader);
        WebForm? form;
        try
        {
            form = await forms.GetAsync(formKey, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.WebFormLookupFailed(Log.Code(ex));
            return api ? RelayResult.ApiError(503, Rejection.Unavailable.Code()) : Pages.Error(Rejection.Unavailable);
        }

        // Unknown or inactive form: no redirect, there's no trusted place to send the visitor.
        if (form is null) return api ? RelayResult.ApiError(404, "not_found") : Pages.NotFound();

        MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType);
        var media = contentType?.MediaType.Value?.ToLowerInvariant();
        return api
            ? await HandleApiAsync(request, form, contentType, media, ct)
            : await HandleDirectAsync(request, form, contentType, media, ct);
    }

    private async Task<RelayResult> HandleDirectAsync(HttpRequest request, WebForm form, MediaTypeHeaderValue? contentType, string? media, CancellationToken ct)
    {
        // JSON is for API senders: without a key it's unauthorised, whatever its origin.
        if (media == MediaTypes.Json) return Reject(form, api: false, Rejection.Unauthorized);
        if (!OriginAllowed(request, form)) return Reject(form, api: false, Rejection.Origin);
        if (media is not (MediaTypes.UrlEncoded or MediaTypes.Multipart)) return Reject(form, api: false, Rejection.Invalid);

        var limited = await CheckRateAsync(request, form, ct);
        if (limited is { } rejection) return Reject(form, api: false, rejection);

        var outcome = await StoreAsync(request, form, contentType!, Guid.NewGuid(), SubmissionSource.Direct, idempotent: false, ct);
        if (outcome is { } failed) return Reject(form, api: false, failed);

        return Origins.IsAllowed(form.ThankYouUrl, form.AllowedOrigins) ? RelayResult.SeeOther(form.ThankYouUrl!) : Pages.ThankYou();
    }

    private async Task<RelayResult> HandleApiAsync(HttpRequest request, WebForm form, MediaTypeHeaderValue? contentType, string? media, CancellationToken ct)
    {
        if (!ApiKeyValid(request.Headers[ApiKeyHeader].ToString(), form.ApiKeyHash)) return Reject(form, api: true, Rejection.Unauthorized);
        if (media is not (MediaTypes.Json or MediaTypes.Multipart or MediaTypes.UrlEncoded)) return Reject(form, api: true, Rejection.Invalid);

        var idempotencyKey = request.Headers[IdempotencyKeyHeader].ToString().Trim();
        if (idempotencyKey.Length > MaxIdempotencyKeyLength) return Reject(form, api: true, Rejection.Invalid);

        // API senders are authenticated by their key and often share one IP (a backend), so no per-IP limit.
        var submissionId = Guid.NewGuid();
        if (idempotencyKey.Length > 0)
        {
            submissionId = DeterministicId.ForIdempotencyKey(form.Id, idempotencyKey);
            try
            {
                if (await storage.EnvelopeExistsAsync(submissionId, ct))
                {
                    logger.IdempotentReplay(submissionId, form.Id);
                    return RelayResult.Accepted(submissionId);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.IntakeStorageFailed(submissionId, form.Id, "replay", Log.Code(ex));
                return Reject(form, api: true, Rejection.Unavailable);
            }
        }

        var outcome = await StoreAsync(request, form, contentType!, submissionId, SubmissionSource.Api, idempotent: idempotencyKey.Length > 0, ct);
        return outcome is { } failed ? Reject(form, api: true, failed) : RelayResult.Accepted(submissionId);
    }

    /// <summary>
    /// Origin, or Referer when Origin is absent, must match an allowed origin exactly (scheme, host, port).
    /// Browsers send <c>Origin: null</c> for pages with <c>Referrer-Policy: no-referrer</c>, sandboxed frames and
    /// file:// pages. It says no more than a missing header, so it's treated as missing when (and only when) the
    /// form allows posts without an origin; otherwise it's rejected like any origin that isn't on the list.
    /// </summary>
    private static bool OriginAllowed(HttpRequest request, WebForm form)
    {
        var origin = request.Headers.Origin.ToString();
        if (string.Equals(origin, "null", StringComparison.OrdinalIgnoreCase))
        {
            if (!form.AllowNoOrigin) return false;
            origin = "";
        }

        if (origin.Length == 0) origin = request.Headers.Referer.ToString();
        if (origin.Length == 0) return form.AllowNoOrigin;
        return Origins.IsAllowed(origin, form.AllowedOrigins);
    }

    private static bool ApiKeyValid(string key, string? expectedHash)
    {
        if (key.Length == 0 || expectedHash is not { Length: 64 }) return false;
        var actual = Encoding.ASCII.GetBytes(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key))));
        return CryptographicOperations.FixedTimeEquals(actual, Encoding.ASCII.GetBytes(expectedHash));
    }

    /// <summary>Direct posts only: per client IP per form, and a daily cap per form so browser floods can't block API senders.</summary>
    private async Task<Rejection?> CheckRateAsync(HttpRequest request, WebForm form, CancellationToken ct)
    {
        try
        {
            if (!await limiter.TryAcquireForClientAsync(form.Id, ClientIp.Resolve(request), form.RateLimit, ct)) return Rejection.RateLimited;
            if (!await limiter.TryAcquireDailyAsync(form.Id, form.DailyCap, ct)) return Rejection.RateLimited;
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.IntakeStorageFailed(Guid.Empty, form.Id, "ratelimit", Log.Code(ex));
            return Rejection.Unavailable;
        }
    }

    /// <summary>Files, then the envelope, then the queue pointer. Returns null when accepted. On any failure nothing is kept.</summary>
    private async Task<Rejection?> StoreAsync(HttpRequest request, WebForm form, MediaTypeHeaderValue contentType, Guid submissionId, int source, bool idempotent, CancellationToken ct)
    {
        if (request.ContentLength > form.MaxRequestBytes) return Rejection.TooLarge;
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeFeature)
        {
            sizeFeature.MaxRequestBodySize = form.MaxRequestBytes + 1; // our own limit answers first
        }

        var body = new LimitedStream(request.Body, form.MaxRequestBytes);
        var stage = "files";
        try
        {
            await storage.EnsureCreatedAsync(ct);
            var payload = await new SubmissionReader(form, index => storage.FileBlob(submissionId, index)).ReadAsync(body, contentType, ct);

            // Deliberate simplification: a payload over the Dataverse column limit is rejected, not stored as a note.
            var json = payload.ToJson();
            if (json.Length > Payload.MaxJsonLength) throw new RejectException(Rejection.TooLarge);

            var now = time.GetUtcNow();
            stage = "envelope";
            var envelope = new Envelope(submissionId, form.Id, form.Name, form.FormKey, SubmissionSource.Name(source), now, JsonSerializer.Deserialize<JsonElement>(json));
            await storage.WriteEnvelopeAsync(envelope, ct);
            stage = "queue";
            await storage.EnqueueAsync(submissionId, form.FormKey, now, ct);
            logger.SubmissionAccepted(submissionId, form.Id, SubmissionSource.Name(source));
            return null;
        }
        catch (RejectException ex)
        {
            await CleanUpAsync(submissionId, idempotent);
            return ex.Rejection;
        }
        catch (Exception) when (body.Exceeded)
        {
            await CleanUpAsync(submissionId, idempotent);
            return Rejection.TooLarge;
        }
        catch (BadHttpRequestException ex)
        {
            await CleanUpAsync(submissionId, idempotent);
            return ex.StatusCode == StatusCodes.Status413PayloadTooLarge ? Rejection.TooLarge : Rejection.Invalid;
        }
        catch (Exception ex) when (stage == "files" && ex is InvalidDataException or JsonException or IOException or DecoderFallbackException)
        {
            await CleanUpAsync(submissionId, idempotent);
            return Rejection.Invalid; // a malformed body (or the client went away)
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.IntakeStorageFailed(submissionId, form.Id, stage, Log.Code(ex));
            await CleanUpAsync(submissionId, idempotent);
            return Rejection.Unavailable;
        }
    }

    /// <summary>
    /// Removes a failed submission's blobs. Not for idempotent API posts: a concurrent request with the same key shares
    /// the blobs and may already have been accepted; the lifecycle rule removes leftovers.
    /// </summary>
    private async Task CleanUpAsync(Guid submissionId, bool idempotent)
    {
        if (idempotent) return;
        try
        {
            await storage.DeleteSubmissionAsync(submissionId, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best effort: the storage lifecycle rule removes leftovers after 14 days.
        }
    }

    /// <summary>
    /// Direct posts with a valid form key are redirected to the error URL (never a bare error page), as long as
    /// it's on an allowed origin, re-checked now. API callers get a status code and a small JSON body.
    /// </summary>
    private RelayResult Reject(WebForm form, bool api, Rejection rejection)
    {
        logger.SubmissionRejected(form.Id, SubmissionSource.Name(api ? SubmissionSource.Api : SubmissionSource.Direct), rejection.Code());
        if (api || rejection == Rejection.Unauthorized) return RelayResult.ApiError(rejection.ApiStatus(), rejection.Code());
        return Origins.IsAllowed(form.ErrorUrl, form.AllowedOrigins)
            ? RelayResult.SeeOther(Origins.AddQuery(form.ErrorUrl!, "error", rejection.Code()))
            : Pages.Error(rejection);
    }
}
