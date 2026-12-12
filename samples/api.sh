#!/usr/bin/env bash
# Sends one submission through the Form Inbox API, then repeats it with the same Idempotency-Key
# to show that a retry returns the same receipt.
#
#   RELAY_URL=https://forminbox-relay-abc.azurewebsites.net FORM_KEY=k7Qm2xP9aBcD FORM_INBOX_KEY=... ./samples/api.sh  # gitleaks:allow (placeholders)
set -euo pipefail
: "${RELAY_URL:?set RELAY_URL, e.g. http://localhost:8400}"
: "${FORM_KEY:?set FORM_KEY (Web form → Form key)}"
: "${FORM_INBOX_KEY:?set FORM_INBOX_KEY (Web form → Generate API key)}"

idempotency_key="demo-$(date +%s)"
body='{
  "email": "jan.peeters@example.com",
  "first_name": "Jan",
  "last_name": "Peeters",
  "date": "2026-03-14",
  "kayak": "double",
  "people": 2,
  "newsletter": true,
  "address": { "city": "Gent" }
}'

for attempt in 1 2; do
  echo "attempt $attempt:"
  curl -sS --fail-with-body "$RELAY_URL/f/$FORM_KEY" \
    -H "X-Api-Key: $FORM_INBOX_KEY" \
    -H "Idempotency-Key: $idempotency_key" \
    -H "Content-Type: application/json" \
    --data "$body"
  echo
done
