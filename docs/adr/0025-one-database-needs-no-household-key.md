# A database holds one household, so records carry no household key

- Status: Accepted
- Supersedes: the household key and row-level security bullet of [ADR-0002](0002-one-database-per-household.md)

## Context

[ADR-0002](0002-one-database-per-household.md) gives each household its own database and also kept a household key on every household-owned table, with forced row-level security on it. With one household in a database, the key has one value and the policies separate nothing. They never applied the rules between people ([ADR-0006](0006-access-is-per-person.md)), which are enforced on the host. They cost a session setting on every connection, a column in most keys and indexes, a policy for every new table and `BYPASSRLS` on the backup role.

## Decision

- `core.household` stays, holds exactly one row and names the household. A unique index refuses a second row.
- No other table has a household key, and no table has a household policy, row-level security or session setting.
- Who may see or change a record is decided by the application, per person, as before.
- The backup role reads through `pg_read_all_data` and does not have `BYPASSRLS`.

## Consequences

- A database can no longer be shared by two households, even by mistake: the migration stops if it finds more than one.
- A query that forgets its person-level check is no longer backstopped by anything in the database. The database-level backstop was only ever against another household's rows, which cannot exist here.
- The upgrade drops columns and cannot be reversed in place. Going back means restoring the backup taken before it and running the older release.
- Migrations written before this one still create the key and policies and remove them again until they are rebaselined.
