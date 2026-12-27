# Every person signs in individually with OpenID Connect

- Status: Accepted

## Context

Several people share one household host. A shared token identifies an application, not the person asking, so it cannot answer "my records" or protect one adult's data from another. Browser code is also exposed to script injection and cross-site requests.

## Decision

- An OpenID Connect provider (Auth0) authenticates people. The gateway validates the token's signature, issuer, audience and expiry, and checks `guardianeye:read` and `guardianeye:write` scopes (for AI connectors only when `Gateway:EnforceConnectorScopes` is on).
- Identity is the issuer plus subject, never an email address. Caller identity is never taken from tool arguments, query values or client-supplied headers.
- A sign-in grants nothing unless the account is on the gateway's member list, and it sees a person's data only through [per-person access](0006-access-is-per-person.md).
- Dynamic client registration is meant to be off at the provider; each AI connector is added deliberately ([configuration](../configuration.md)).
- The web app is served by the gateway on one origin, with no second backend and no CORS. The gateway holds the tokens. The browser gets only a `Secure`, `HttpOnly`, `SameSite=Strict` session cookie, honored only for `/mcp`, the web routes and their `/api/v1` forms, and state-changing requests need a CSRF token. Sessions live in gateway memory and end on idle time, age, sign-out or restart.
- Web sign-in accepts Google accounts only. Requiring 2-step verification or a passkey is the household's own check; the gateway cannot verify it.
- The phone app uses the provider's native credential storage and keeps no second token store ([clients](0007-web-mobile-and-mcp-parity.md)).

## Consequences

- A client that cannot complete individual sign-in gets no access. There is no unauthenticated or shared-token fallback.
- A gateway restart signs every browser out.
- Blocking a person only at the provider leaves their current web session alive until it expires.
