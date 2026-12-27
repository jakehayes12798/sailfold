# Health records are stored as FHIR R4 resources

- Status: Accepted

## Context

Health information arrives as portal exports, FHIR bundles, C-CDA files, PDFs and live feeds. Formats differ, but history has to be queried consistently and access enforced on every read.

## Decision

- The canonical model is HL7 FHIR R4 (4.0.1), using the Firely .NET SDK. This binds the Health Lens only.
- Each clinical fact is a row in the `health` schema holding the resource as `jsonb`, with indexed columns for subject, type, date, code, sensitivity, provider and source document. A changed re-import adds a version and supersedes the old one; identical content is skipped.
- Source codes, display text, units and timestamps are kept as given. No code is invented.
- FHIR bundles are validated against the R4 core profiles. Problems are counted and reported, and unsupported entries are reported rather than dropped silently. PDF, XML and other files are stored as documents with a `DocumentReference`; no facts are extracted from them automatically.
- Each resource is `standard` or `sensitive`. It inherits its provider's default, and the more sensitive value wins on import.
- File import is host-only and reads only from the Pending folder.
- Every read goes through one authorization service ([access is per person](0006-access-is-per-person.md)) that writes the access log.
- GuardianEye does not write clinical data back to provider systems.

## Consequences

- Plain `jsonb` keeps every field a source sent, with less built-in validation than typed tables.
- Each new source needs mapping tests against the R4 specification.
- Answers given through a cloud assistant leave the household ([AI and data](0009-ai-is-local-unless-the-household-opts-in.md)).
