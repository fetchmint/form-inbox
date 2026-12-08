# Sending submissions through the API

Use the API when a backend or form system sends the submission — for example after its own validation or CAPTCHA. The URL is the same as for website forms: `https://<relay>/f/<form key>`.

## Request

| | |
|---|---|
| Method | `POST` |
| `X-Api-Key` | The web form's API key (Web form → **Generate API key**). Required. Never put it in the URL. |
| `Idempotency-Key` | Optional, up to 200 characters. Retrying with the same key returns the same receipt and never creates a second submission. Use your own submission or order id. |
| Body | `application/json`, or `multipart/form-data` (fields + files), or `application/x-www-form-urlencoded`. |

JSON bodies are flattened: nested objects become dotted field names (`address.city`), arrays of values become repeated fields (like checkboxes), arrays of objects get an index (`items.0.name`). Numbers and booleans arrive as text (`12.5`, `true`).

```bash
curl -sS https://forminbox-relay-abc.azurewebsites.net/f/k7Qm2xP9aBcD \
  -H "X-Api-Key: $FORM_INBOX_KEY" \
  -H "Idempotency-Key: order-2026-0042" \
  -H "Content-Type: application/json" \
  -d '{"email":"jan@example.be","first_name":"Jan","last_name":"Peeters","date":"2026-03-14","kayak":"double","newsletter":true}'
```

With files:

```bash
curl -sS https://forminbox-relay-abc.azurewebsites.net/f/k7Qm2xP9aBcD \
  -H "X-Api-Key: $FORM_INBOX_KEY" \
  -F email=jan@example.be -F last_name=Peeters -F booking=@booking.pdf
```

A runnable example is in [`samples/api.sh`](../samples/api.sh).

## Responses

| Status | Body | Meaning |
|---|---|---|
| `202` | `{"submissionId":"…"}` | Stored. It reaches Dataverse within seconds. |
| `400` | `{"error":"invalid"}` | Unsupported content type, malformed JSON, a file type that isn't allowed or whose content doesn't match its extension, or an `Idempotency-Key` over 200 characters. |
| `401` | `{"error":"unauthorized"}` | Missing or wrong API key, or JSON without a key. |
| `404` | `{"error":"not_found"}` | Unknown or inactive form key. |
| `413` | `{"error":"too_large"}` | Over the request size, field count, file count or file size limit. |
| `503` | `{"error":"unavailable"}` | The relay couldn't store the submission. Nothing was accepted: retry later with the same `Idempotency-Key`. |

Retry on `503` and on network errors, with the same `Idempotency-Key`. Don't retry `4xx`.

API posts aren't limited per IP and don't count towards the daily cap for website posts: they're authenticated by the key, and a backend often sends everything from one address.

## Website forms (no API key)

A plain `<form method="post" enctype="multipart/form-data">` posting to the same URL works without JavaScript. The relay checks that `Origin` (or `Referer`) matches one of the web form's allowed origins, then answers with a `303` redirect to the thank-you page. When a valid form rejects a post, the visitor is redirected to the error page with `?error=origin`, `rate_limited`, `too_large`, `invalid` or `unavailable` — never a bare error page.

## Rotating a key

**Generate API key** replaces the old key immediately, so update the sending system right after. There is no overlap period in v1.
