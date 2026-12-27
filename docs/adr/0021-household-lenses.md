# Commitments, app usage and vehicles have explicit owners, and membership grants no access

- Status: Accepted

## Context

Household features such as shared chores, phone usage and car upkeep could expose private information if belonging to the household were enough to read it.

## Decision

Each domain owns its data and records refusals and reads of another person's data in the access log.

Commitments:
- One owner; visibility is `private` (default), `selected` or `household`. Sharing grants reading only.
- The owner and the owner's guardian can change it. Its append-only history holds no title.
- No external calendar or task provider is connected. Adding one needs source provenance first.

App usage (Digital Wellness, `wellness` schema):
- The phone uploads whole days of per-app time, not individual events. A day without data is unknown, not zero.
- Only the signed-in person's usage can be uploaded. A newer collection replaces a day.
- Only the person and their guardian can read or delete it. There are no shares.
- Deleting a device leaves a marker so queued uploads cannot restore it.

Vehicles (`vehicles` schema):
- The owner and guardian manage a vehicle. A listed driver can read it, record readings and service, and change only their own entries.
- The VIN is encrypted with the document key, returned only to the owner or guardian, and refused if no key is configured or if typed into free text.
- History is corrected by new entries or voiding, not overwritten.
- No location, driving behavior or telematics is collected.

## Consequences

- App usage sync is manual, so unsynced history can be lost. Reinstalling the app creates a new device. Not verified on a device.
- "Delete my health data" does not cover app usage.
- Losing the document key makes stored VINs unreadable.
