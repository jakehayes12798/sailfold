# The JSON API is versioned, described by OpenAPI and checked in CI

- Status: Accepted

## Context

Installed phone builds cannot be updated at the same moment as the gateway, so a changed route or response can break them.

## Decision

- JSON routes are served under `/api/v1`. A breaking change needs a new major version or an explicit, recorded approval. Older unversioned addresses stay while installed builds use them.
- Contracts are purpose-built request and response types, not database entities.
- Errors are RFC 9457 Problem Details with a stable `code` and a correlation ID, and never expose internals or personal data.
- Large or growing collections use cursor pagination with a bounded page size. Cursors are opaque and do not grant access.
- The OpenAPI document is generated from the running application, never written by hand. CI checks that it is valid and documented and fails on unapproved breaking changes.
- Interactive documentation is on only in Development unless the operator turns it on.

The full rules are in the [HTTP API guidelines](../standards/http-api-guidelines.md). MCP, browser pages, sign-in callbacks, webhooks and health checks are outside this decision.

## Consequences

- A new endpoint is incomplete until its operation, errors and sign-in are documented.
- Some older routes keep a second address and a legacy `error` member for old builds.
