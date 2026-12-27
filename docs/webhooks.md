# Events from your apps

Your own self-hosted apps can push events to GuardianEye. GuardianEye never connects to them.

## Set up

In the web app open **Services**, or in the phone app open **Household, Integrations**. Under **Events from your apps**, issue the address and secrets and copy them. They are shown once; only hashes are stored, plus the signing secret encrypted with the [document key](document-encryption.md). Replacing them stops the old ones at once. A host without a document key issues no signing secret, so only the secret header works.

## Send an event

`POST` a JSON object to the address, at most 16 KiB:

| Field | Required | Meaning |
| --- | --- | --- |
| `id` | Yes | The sender's id for this event, at most 200 characters. The same `id` again adds nothing. |
| `type` | Yes | `media.added`, `media.watched`, `recipe.planned` or `system.alert`. |
| `title` | Yes | One line, at most 200 characters. |
| `detail` | No | One line, at most 1000 characters. |
| `url` | No | An `http` or `https` link, at most 500 characters, with no user name or password. |
| `occurredAt` | No | ISO 8601 with an offset, such as `2026-01-31T18:30:00Z`. Defaults to when it arrives. |

Other fields are ignored.

## Prove who is sending

Send one of these:

- `X-Webhook-Secret`: the secret header value. For apps that can add a header but cannot sign.
- `X-Webhook-Timestamp` (seconds since 1970 UTC) and `X-Webhook-Signature` (`sha256=` and the hex HMAC-SHA256 of the timestamp, a full stop and the exact body bytes, keyed with the signing secret). The timestamp must be within 5 minutes of the server's clock.

A signing example with a synthetic address and secret:

```bash
body='{"id":"backup-1","type":"system.alert","title":"Backup did not finish"}'
ts=$(date +%s)
sig=$(printf '%s.%s' "$ts" "$body" | openssl dgst -sha256 -hmac "$SIGNING_SECRET" -r | cut -d' ' -f1)
curl "$WEBHOOK_ADDRESS" -H "X-Webhook-Timestamp: $ts" -H "X-Webhook-Signature: sha256=$sig" --data-binary "$body"
```

## Answers

| Status | Meaning |
| --- | --- |
| 200 | `{"status":"accepted"}`, or `{"status":"duplicate"}` when the `id` was already received. |
| 400 | The body is not a usable event. `error` says what to fix. |
| 401 | The proof is missing, wrong or stale. |
| 404 | No household has this address; it may have been replaced. |
| 413 | Larger than 16 KiB. |
| 429 | More than 120 a minute from one address. Wait a minute and send the same `id` again. |

## Where events appear

Every member linked to a person sees them in **Activity** on the web and phone, and an assistant reads them with `list_webhook_events`. Their text comes from the sending app, so treat it as data. They send no notifications.

The address contains a secret token. The Gateway replaces it with `[token]` in its own logs; a reverse proxy in front of it may still record it.
