# Old operational records are removed after a set period

- Status: Accepted

## Context

Sync runs, inbound webhook events, the access log and reminder monitor events grow without limit. The access log and monitor events are append-only, enforced by database triggers ([ADR-0011](0011-deleting-a-persons-data.md)).

## Decision

- Finance, health and smart home sync runs and inbound webhook events are kept for 90 days, access log entries and monitor events for one year. Change logs and the other audit tables are kept.
- The gateway prunes at start and then daily, only through the database function `core.prune_old_records`, one table at a time. A table that fails is logged with its cause and the next step, and the others are still pruned.
- The append-only triggers allow a delete only while that function enables it, and only of a row older than one year. Updates, truncates and other deletes stay refused. The function is `SECURITY DEFINER`, is not executable by `PUBLIC`, and is granted to the gateway role, which gets no `DELETE` on the append-only tables.
- Some rows are kept at any age: a run that a transaction, health record or smart home history row still names, the newest health run of a stored document (it names the provider that re-importing the document needs), and each account and person's newest monitor event (their current consent).

## Consequences

- Reads of another person's records that are more than a year old can no longer be listed, except from backups.
- A webhook delivery repeated more than 90 days later is no longer recognized as a repeat.
- A provider known only from a run that stored nothing is forgotten with that run.
- Smart home history is also to be kept for one year, which [#97](https://github.com/jakehayes12798/sailfold/issues/97) will implement.
- As in ADR-0011, the triggers guard against mistakes in Sailfold, not against whoever holds the table owner's credential.
