# Deleting a person's health data blanks the content in append-only logs

- Status: Accepted. [ADR-0024](0024-operational-records-are-pruned.md) supersedes keeping the access log indefinitely.

## Context

A person should be able to erase what the Health Lens stores about them. The change logs are append-only, enforced by database triggers, yet hold record content in their before and after columns.

## Decision

- A person may delete their own health data, and an active guardian a ward's. A share never allows it.
- Deletion blanks record content in the change log through one database function, `health.blank_deleted_person_log_content`, keeping who, when and kind. The triggers allow an update only while that function enables it, only to empty the content columns or a share note. Deletes and truncates stay refused. The function is `SECURITY DEFINER`, is not executable by `PUBLIC`, and is granted to the gateway role, which gets no `UPDATE` on the log tables.
- Database changes commit in one transaction. Stored files and saved portal sign-ins cannot join it, so they are listed in `health.data_deletion` in the same transaction and removed after the commit. A removal that fails is reported as unfinished and retried by the next call.
- Photos and videos attached to the deleted health records are removed too, except files another record still uses.
- `HealthDataDeletionCoverage` names every `health` table and every table the core database context migrates (`core` and the platform schemas) and what deletion does with it. A test fails when a table is missing.

The one exception is the test-data cleanup script, which may remove a test person's reminder monitor history when the caller asks for it explicitly.

## Consequences

- The triggers guard against mistakes in GuardianEye, not against whoever holds the table owner's credential.
- Call recordings, the person's name and sign-in, records about other people, attachments on pet records and profiles, and the access log are kept.
- Backups are not edited, and off-site copies remain until the household removes them. Restoring a backup taken before a deletion brings the data back; delete it again afterwards. The person is told what remains.
