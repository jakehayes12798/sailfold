# HTTP API guidelines

The standard for GuardianEye's JSON API. See [the decision](../adr/0008-versioned-http-api.md). It binds new JSON endpoints; do not change an existing route or response shape only to satisfy it, because released apps may depend on it. It does not cover the MCP endpoint, browser pages, OAuth callbacks, provider webhooks or health checks.

## Design and versioning

- REST-style resource routes under an explicit major version, `/api/v1/...`. Use command routes for real domain commands, not `getThing` names.
- Additive changes within a major version. A breaking change needs a new major version or a recorded approval with a migration plan.
- Purpose-built request and response contracts. Never expose entities, database schema or internal types.
- Validate every input at ingress and reject malformed identifiers before domain code.
- Authorize every resource and operation on the host; an unguessable identifier is not authorization.
- Define idempotency for side effects that may be retried. Long-running work returns an operation to query.

### Older unversioned addresses

Every JSON route is served at `/api/v1/...` and, for app builds already installed, at its older address without the prefix (`ApiRoutes.MapApi`). The older ones say so in their OpenAPI description and keep their operation identifiers; the versioned ones add `V1`. They are not marked `deprecated`, because the breaking-change check would then allow their removal. A new route needs only the versioned address. A check on a request path goes through `ApiRoutes.Unversioned` so it covers both. Remove an older address once no supported build calls it.

## Authentication

Apps authenticate with JWT bearer tokens from the household's OIDC provider, checked for issuer, audience, signature and lifetime. The web app uses the browser session the Gateway holds ([sign-in](../adr/0005-oidc-sign-in.md)). A valid token does not by itself grant access to a resource.

## OpenAPI

The document is generated from endpoint metadata; never maintain a second copy by hand. It is OpenAPI 3.1 at `/openapi/v1.json`, and holds every route `ApiProblem.IsJsonApi` accepts except the internal admin explorer and the attachment `view` and `watch` pages.

- Describe an endpoint with `.Documented(...)` (`Sailfold.Gateway/ApiDocs.cs`): a stable operation id, tag, summary, description (including what a repeated call does), sign-in, error statuses, and the body type when the handler reads the request itself. Declare a JSON success with `.Produces<T>()`.
- Export it with `dotnet run --project Sailfold.Gateway -- --export-openapi artifacts/openapi.json`. It needs no secrets or database.
- `/openapi/v1.json` and Scalar at `/scalar` are served only in Development. `Gateway:ApiDocs:Enabled=true` serves them elsewhere without sign-in, so turn it on only by explicit decision.

The `openapi` job in CI checks validity, required documentation (`.github/scripts/check_openapi.py`) and breaking changes (`oasdiff`), and self-tests the breaking check. The baseline is the `openapi.json` on the latest release, or the base commit's document while no release holds one.

## Change process

Review API changes and their generated document together. To approve a breaking change, list the lines `oasdiff` printed, with the reason and migration plan, in `.github/openapi-accepted-breaking-changes.txt` in the same pull request.

## Errors

All JSON API errors are RFC 9457 Problem Details (`application/problem+json`), returned with `ApiProblem`. This covers `/api/v1` and the older addresses under `/attachments`, `/health/connect`, `/wellness/usage`, `/mobile`, `/web` (except sign-in redirects) and `/pet-care/read`.

GuardianEye adds `code` (stable, the value clients branch on), `correlationId`, and optionally `errors` (each with `code`, `detail` and a JSON Pointer `pointer`).

```json
{
  "type": "urn:guardianeye:problem:validation-error",
  "title": "Request validation failed",
  "status": 400,
  "detail": "One or more fields contain invalid values.",
  "instance": "/api/v1/example",
  "code": "validation_failed",
  "correlationId": "00000000000000000000000000000000"
}
```

The Gateway generates the correlation id, returns it in `GuardianEye-Correlation-Id`, and writes it to audit rows and failure logs. `instance` is the path of a matched route, otherwise `urn:guardianeye:request:<correlationId>`. Never expose stack traces, secrets, provider payloads or internal messages.

### Error codes

The registry is `ProblemCodes` in `Sailfold.Gateway/ApiProblem.cs`; a test keeps this table complete. A code is never renamed or reused.

| Code | Status | Meaning |
| --- | --- | --- |
| `validation_failed` | 400 | A field or the body is malformed or invalid. |
| `https_required` | 400 | The request did not use HTTPS. |
| `authentication_required` | 401 | There is no current sign-in or phone session. |
| `access_denied` | 403 | The account may not do this. |
| `csrf_rejected` | 403 | A browser request failed the cross-site checks. |
| `not_found` | 404 | Missing, or not visible to the caller; the two are not told apart. |
| `method_not_allowed` | 405 | The route does not accept the method. |
| `conflict` | 409 | The request conflicts with current state. |
| `payload_too_large` | 413 | The body exceeds the route's limit. |
| `unsupported_media_type` | 415 | The content type is not accepted. |
| `rate_limited` | 429 | A rate or concurrency limit was reached. |
| `request_rejected` | other 4xx | Any other refused request. |
| `internal_error` | 500 | The Gateway failed; the log holds the cause under the correlation ID. |
| `not_configured` | 503 | The feature is not set up on this Gateway. |
| `service_unavailable` | 503 | Something the request needs is unavailable. |

### Older app builds

Android builds released before Problem Details read an `error` member from `application/json` replies only. So the Gateway also sends `error`, a copy of `detail`, and labels the reply `application/json` when `Accept` names `application/json` but not `application/problem+json`. New clients accept the problem type and read `detail`. Remove both when no supported build needs them.

## Collections

- Cursor pagination is the default. Use page numbers only for a documented need over a small, bounded set. A collection with an enforced small upper bound may skip pagination.
- A paged request takes `limit` and `cursor`, and `sort` with a leading `-` for descending. The response holds `items`, `nextCursor` (null on the last page) and `hasMore`.
- `ApiCursor` makes and reads cursors: encrypted, signed, and bound to the account, collection, filters and sort. Each page is authorized again. Ordering has a unique tie-breaker.
- Document each endpoint's filter and sort fields, limits and consistency under concurrent change. Reject unknown ones.

The only paged collection today is the admin explorer's rows (`POST /api/v1/web/admin/rows`, internal). Its values stay in the body because they can be personal. It reads live data, so it promises no snapshot.

## Security and rate limits

- Map accepted filter and sort names to fixed query expressions and parameterize values. Never accept SQL or expression fragments.
- Never let request input choose an outbound destination.
- Keep secrets and personal data out of URLs, and do not echo untrusted input in errors.
- Bound body size, page size, filter count and length, and concurrency. Rate limits are applied centrally by the Gateway, not per Lens, and answer 429.
