# Architecture decision records

Each record states one decision that the current code follows or that constrains future work. Accepted ADRs are superseded, not rewritten: to change a decision, add a new ADR and mark the old one `Superseded by` it.

This baseline was consolidated once, when the public repository started.

| ADR | Decision |
|---|---|
| 0001 | [One gateway serves every client, with domain Lenses in its process](0001-one-gateway-with-in-process-lenses.md) |
| 0002 | [Each household has its own database](0002-one-database-per-household.md) (household key and row-level security superseded by 0025) |
| 0003 | [Households host GuardianEye themselves](0003-self-hosted-by-the-household.md) |
| 0004 | [Secrets live in Bitwarden Secrets Manager and only the host reads them](0004-secrets-stay-on-the-host.md) |
| 0005 | [Every person signs in individually with OpenID Connect](0005-oidc-sign-in.md) |
| 0006 | [Access to records is per person, and household membership grants none](0006-access-is-per-person.md) |
| 0007 | [Web, mobile and MCP clients offer the same capabilities](0007-web-mobile-and-mcp-parity.md) |
| 0008 | [The JSON API is versioned, described by OpenAPI and checked in CI](0008-versioned-http-api.md) |
| 0009 | [Chat uses a local model unless the household opts in to a hosted one](0009-ai-is-local-unless-the-household-opts-in.md) |
| 0010 | [Every fact keeps its source, and disagreements are surfaced](0010-facts-keep-their-provenance.md) |
| 0011 | [Deleting a person's health data blanks the content in append-only logs](0011-deleting-a-persons-data.md) |
| 0012 | [Photos and videos are attached by picking them, and GuardianEye keeps a copy](0012-attached-media-is-picked-and-copied.md) |
| 0013 | [Health records are stored as FHIR R4 resources](0013-health-records-follow-fhir-r4.md) |
| 0014 | [A person connects their own health system from chat, and only to listed systems](0014-connect-health-systems-from-chat.md) |
| 0015 | [The mobile app summarizes Health Connect data on the phone and uploads only summaries](0015-collect-health-summaries-on-the-phone.md) |
| 0016 | [Pet records are species-agnostic, reviewed before extraction is saved, and shared only for limited care](0016-pet-records.md) |
| 0017 | [Liabilities are read from credit reports the person has reviewed](0017-liabilities-from-reviewed-credit-reports.md) |
| 0018 | [Call recordings are transcribed only on the household host](0018-transcribe-calls-locally.md) |
| 0019 | [Mailboxes are read through the gateway, read-only, using Google's Gmail MCP server](0019-mailboxes-through-the-gateway.md) |
| 0020 | [GuardianEye only reads the smart home](0020-smart-home-is-read-only-by-default.md) (superseded by 0023) |
| 0021 | [Commitments, app usage and vehicles have explicit owners, and membership grants no access](0021-household-lenses.md) |
| 0022 | [Canonical discoveries have recipient-specific inbox entries (proposed, not built)](0022-canonical-discoveries-and-recipient-inbox-entries.md) |
| 0023 | [Smart home control is opt-in per device and confirmed on a gateway page](0023-smart-home-control-is-opt-in-per-device.md) |
| 0024 | [Old operational records are removed after a set period](0024-operational-records-are-pruned.md) |
| 0025 | [A database holds one household, so records carry no household key](0025-one-database-needs-no-household-key.md) |
| 0026 | [A sign-in or upload link is finished in the requester's web session](0026-finish-sign-in-links-in-the-requesters-web-session.md) |
| 0027 | [Sailfold prefers simplicity and removes obsolete complexity](0027-prefer-simplicity-and-remove-obsolete-complexity.md) |
| 0028 | [Diagrams are first-class, maintained engineering documentation](0028-diagrams-are-first-class-engineering-documentation.md) |
| 0029 | [Sailfold does not store wallet recovery material](0029-no-recovery-vault.md) |
