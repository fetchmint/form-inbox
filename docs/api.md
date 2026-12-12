# Sending submissions through the API

Use the API when a backend or form system sends the submission — for example after its own validation or CAPTCHA. The URL is the same as for website forms: `https://<relay>/f/<form key>`.

## Request

| | |
|---|---|
| Method | `POST` |
| `X-Api-Key` | The web form's API key (Web form → **Generate API key**). Required. Never put it in the URL. |
| `Idempotency-Key` | Optional, up to 200 characters. Use a distinct key per order or request. Retry only the same payload with that key. The receipt is stable per form and key. After deletion of the submission, reusing the key can create another submission. |
| Body | `application/json`, or `multipart/form-data` (fields + files), or `application/x-www-form-urlencoded`. |

Set `RELAY_URL` to the relay base URL, `FORM_KEY` to the web form key and `FORM_INBOX_KEY` to the secret API key in your backend environment.

JSON bodies are flattened: nested objects become dotted field names (`address.city`), arrays of values become repeated fields (like checkboxes), arrays of objects get an index (`items.0.name`). Numbers and booleans arrive as text (`12.5`, `true`).

```bash
curl -sS "$RELAY_URL/f/$FORM_KEY" \
  -H "X-Api-Key: $FORM_INBOX_KEY" \
  -H "Idempotency-Key: order-2026-0042" \
  -H "Content-Type: application/json" \
  -d '{"email":"jan@example.com","first_name":"Jan","last_name":"Peeters","date":"2026-03-14","kayak":"double","newsletter":true}'
```

With files:

```bash
curl -sS "$RELAY_URL/f/$FORM_KEY" \
  -H "X-Api-Key: $FORM_INBOX_KEY" \
  -F email=jan@example.com -F first_name=Jan -F last_name=Peeters \
  -F date=2026-03-14 -F kayak=double -F people=2 -F booking=@booking.pdf
```

A runnable example is in [`samples/api.sh`](../samples/api.sh).

## Responses

| Status | Body | Meaning |
|---|---|---|
| `202` | `{"submissionId":"…"}` | Stored or recognised as a retry. Filing and conversion happen asynchronously. |
| `400` | `{"error":"invalid"}` | Unsupported content type, malformed JSON, a file type that isn't allowed or whose content doesn't match its extension, or an `Idempotency-Key` over 200 characters. |
| `401` | `{"error":"unauthorized"}` | Missing or wrong API key, or JSON without a key. |
| `404` | `{"error":"not_found"}` | Unknown or inactive form key. |
| `413` | `{"error":"too_large"}` | Over the request size, field count, file count or file size limit. |
| `503` | `{"error":"unavailable"}` | The relay could not confirm intake. Retry with the same `Idempotency-Key`. |

Retry on `503` and on network errors, with the same `Idempotency-Key`. Don't retry `4xx`.

API posts aren't limited per IP and don't count towards the daily cap for website posts: they're authenticated by the key, and a backend often sends everything from one address.

## Website forms (no API key)

A plain `<form method="post" enctype="multipart/form-data">` posting to the same URL works without JavaScript. By default the relay checks that `Origin` (or `Referer`) matches one of the web form's allowed origins, then answers with a `303` redirect to the thank-you page. When a valid form rejects a post, the visitor is redirected to the error page with `?error=origin`, `rate_limited`, `too_large`, `invalid` or `unavailable` if that URL is allowed. The relay uses built-in pages when no safe redirect is available.

## Rotating a key

**Generate API key** replaces the stored hash. Update the sender promptly. Each relay instance caches form settings for 60 seconds and can keep stale settings longer when its lookup budget is exhausted. During rotation, an instance may still accept the old key and reject the new one.
