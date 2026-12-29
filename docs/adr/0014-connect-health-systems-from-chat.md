# A person connects their own health system from chat, and only to listed systems

- Status: Accepted

## Context

Portals that support SMART on FHIR can refresh a person's records. Requiring them to sit at the host is impractical, but a prompt hidden in a document must not be able to redirect a sign-in or a client secret.

## Decision

- The host operator lists health systems under `Sailfold:HealthSystems:Systems:<slug>`, each with a name, an HTTPS FHIR base address and its OAuth settings. The repository ships synthetic examples and no provider catalog.
- `start_health_connection` returns only the portal's authorization link for a listed system. The person signs in on the portal's own page, and the gateway finishes the exchange at `/health-systems/callback`. No code, token or secret passes through the assistant.
- Only the person or an active guardian may connect them. A share never allows it. This is checked when the link is made and again on return.
- The sign-in uses PKCE and an unguessable one-time state that expires after ten minutes. Pending sign-ins are capped and held in memory, and the callback is rate limited.
- The person or an active guardian may disconnect one connection, after a preview. Its saved sign-in is destroyed and imported records are kept. In app sessions the server owns the approval (prepare and confirm).
- Refresh tokens are kept in the secrets manager. Saved connections keep their address and OAuth settings, so removing a definition blocks new sign-ins without breaking existing ones.
- Syncs that rotate tokens are serialized.
- Shared code uses vendor-neutral names.

## Consequences

- A phone or a parent can connect without the host.
- The gateway holds client secrets and refresh tokens, so compromising it exposes them ([secrets](0004-secrets-stay-on-the-host.md)).
- A gateway restart cancels pending sign-ins.
- Sharing, adding providers and file import stay host-only.
