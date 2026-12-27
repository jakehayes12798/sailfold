# The mobile app summarizes Health Connect data on the phone and uploads only summaries

- Status: Accepted

## Context

Health Connect has no cloud API; only an app on the phone, with per-type permission, can read it. Third-party senders need a second long-lived credential and post raw samples.

## Decision

- The collector is part of the GuardianEye mobile app and uses the person's signed-in session.
- It keeps four summaries: daily step totals, sleep session durations, a daily heart-rate summary, and one record per workout. It does not upload or store raw samples, sleep stages or routes. Missing values stay absent. Adding a metric needs a new decision.
- The person chooses which read permissions to grant; refusing one does not block the others.
- Summaries become FHIR R4 `Observation` resources in the Health Lens, with the same provenance, versioning, access and audit rules as other records. There is no separate tracker store.
- The gateway accepts them on an authenticated import endpoint, not an MCP tool. Writing for someone else requires being their active guardian. Unknown fields and invalid batches are rejected whole.
- Repeating a batch adds nothing; a changed summary adds a new version.
- Each person is limited to 2,500 tracker observations and 10 MiB of payload per calendar year. A batch that would exceed a limit is rejected, and nothing is deleted to make room.
- Batches wait in a durable per-account queue on the phone until the gateway confirms receipt.

## Consequences

- Upload is started by the person in the app. There is no background sync yet.
- Behavior on a real phone is not verified on a device.
- A later iOS collector can reuse the summary payload.
