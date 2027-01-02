# Architecture

Sailfold is a household record keeper: Lenses (one per area of records) behind one Gateway, with a web app, a mobile app and MCP tools. Each household runs its own instance with its own database. See [the decisions](adr/README.md) and the [focused diagrams](diagrams/README.md): [system context](diagrams/system-context.md), [request lifecycle](diagrams/request-lifecycle.md), [authorization and sharing](diagrams/authorization-and-sharing.md) and [data ingestion](diagrams/data-ingestion-and-provenance.md).

## Parts

```mermaid
flowchart LR
  W[Web app] --> G
  M[Mobile app] --> G
  A[AI assistant over MCP] --> G
  G[Gateway: auth, tools, API] --> L[Lenses, in process]
  H[Local Lens servers, host only] --> L
  L --> DB[(PostgreSQL)]
  L --> F[Encrypted files]
  G --> E[External services]
```

| Project | Role |
|---|---|
| `Sailfold.Gateway` | The one remote entry point |
| `Sailfold.Core`, `Sailfold.Data` | Shared configuration, logging, import, documents; shared persistence and access |
| `Sailfold.Lens.*` | Pets, Health, Finance, Bills (and its history), Mail, Goals, Vehicles, Coordination, Wellness, Weather, Media, SmartHome |
| `web`, `mobile`, `packages/shared` | Clients and their shared Gateway client |
| `Sailfold.Tests` | Tests |

Lenses run in the Gateway process, so the process and its authorization are one boundary. Some Lenses also run as local stdio servers for host-only tools such as file import. The list of hosted tools is in [MCP tools](mcp-tools.md).

External services, each optional except sign-in: an OIDC provider, Tailscale Funnel, Secrets Manager, Plaid, health systems (SMART on FHIR), Gmail, the US National Weather Service, Home Assistant, push services, a local model server and an off-host backup target.

Home Stack is a separate deployment and ownership boundary. Its Caddy proxy serves the small `/_ge/services.json` and `/_ge/health/{name}` HTTP contract consumed by the web Services menu; Home Stack owns that contract and its route configuration. Sailfold does not depend on Home Stack implementation code or its database. See the Home Stack [integration contract](https://github.com/jakehayes12798/home-stack/blob/main/docs/integration-contracts.md).

## Request path

- MCP over Streamable HTTP (stateless) at `/mcp`, bound to loopback only, published through Funnel. The web app and JSON API (`/api/v1`) are served by the same process; see [HTTP API decision](adr/0008-versioned-http-api.md).
- A request without a token gets 401 with discovery metadata. Tokens are checked for signature, issuer, audience and expiry. A caller is mapped to a member by issuer and subject, never email; anyone not listed gets 403.
- Tools are allowed per access level (`read` or `write`) and session type, and anything unlisted is denied and hidden from `tools/list`. Each Lens then applies per-person rules before reading a row. Calls and denials are logged without arguments.
- Rate limits count each caller before the route total; forwarded client addresses are trusted only from loopback; request bodies are bounded.
- Startup fails closed: non-loopback listeners, a non-HTTPS public URL outside Development, no issuer or an empty user list stop it, and it answers 503 until bound addresses are checked.
- Some routes need no bearer token. These are rate limited: web sign-in and session routes (which check the session themselves), OAuth and provider callbacks, one-use connection and confirmation pages, credit report import pages, pet care share pages, media viewer pages (which hold no records), Plaid webhooks (signed) and [app webhooks](webhooks.md) (a secret header or a signature). These are not: brand and web app files, the landing page, `/privacy`, `/healthz`, sign-in discovery metadata and, when enabled, the API reference.

The server instructions tell clients to show the exact operation, target and effect and get a current explicit request before a write. Selected destructive actions also require a server-side preview and confirmation; other writes rely on the client.

## Data

Each household has its own database, with a schema per area. Source files, recordings, photos and videos are stored outside the database, addressed by hash and encrypted when a key is configured ([encryption](document-encryption.md)). Record changes and reads of another person's records are written to append-only logs. Old sync runs, webhook events, access log entries and monitor events are removed after a [set period](adr/0024-operational-records-are-pruned.md). The service connects as a limited role that cannot alter the schema.

The install runs the Gateway as a Windows service (or a systemd unit) under a limited account; see [operations](operations.md) and the [quickstart](quickstart.md).

## Testing locally

With `Gateway:DevSigningKey` and development users in User Secrets (Development only), `dotnet run --project Sailfold.Gateway -- --mint-dev-token <subject>` mints a token to send as `Authorization: Bearer`.
