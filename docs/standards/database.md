# Database standard

Rules for the PostgreSQL schemas, tables and columns. `DatabaseNamingTests` checks the naming and timestamp rules against a migrated database.

## Names

- Schemas, tables and columns are `snake_case`, so no SQL needs quoted identifiers.
- A table does not repeat its schema's name: `finance.transaction`, `health.connection`.
- A child table keeps its parent's name: `pets.pet_alias`, `vehicles.vehicle_driver`.
- Constraints and indexes take the names EF Core derives from the table and column names (`PK_`, `FK_`, `IX_`, `AK_`). PostgreSQL's own names are fine for hand-written tables.
- The migration history tables (`__ef_migrations_history`) keep EF Core's names.

C# property names stay PascalCase. `DatabaseNaming.Apply`, called last in every `OnModelCreating`, maps them to columns. Raw SQL read into a C# record with `SqlQuery<T>` aliases each column to the property name (`account_id AS "AccountId"`).

## Schemas

`core` holds only what two or more areas share. A table one area uses lives in that area's schema (`goals.goal`, `calls.recording`). A new schema is added to `DatabaseSchemas` and to the grants in `scripts/sql/gateway-role.sql`; tests fail until both name it.

## Time

- An instant is `timestamptz`. A calendar day with no time is `date`.
- Every table has `created_at`, the time the row was written. A column that already records that is named `created_at`; a time that means something else (`connected_at`, `asserted_at`, `sent_at`) keeps its own name beside it.
- Every table whose rows change has `updated_at`. The append-only tables (triggers refuse updates) do not.
- Where application code does not set them, the database does: `created_at` and `updated_at` default to `now()`, and a `touch_updated_at` trigger moves `updated_at` on each update.

## Integrity

These rules apply to new tables. Existing tables are brought up to them by [Issue #190](https://github.com/jakehayes12798/sailfold/issues/190); no test checks them yet.

- A column whose values the application controls (a status, a kind) has a `CHECK` constraint. Values that come from outside (provider types, FHIR codes) stay open.
- A name that people type is unique without regard to case or surrounding space: a unique index on `lower(btrim(name))`. External identifiers and fact and event keys are not names.
- A dependency between schemas is an explicit foreign key.

## Changing names

Rename in a new migration with `RenameTable`, `RenameColumn` or `ALTER ... RENAME`, never by dropping and re-creating, so rows survive. PostgreSQL rewrites views, index predicates, checks and generated columns on a rename, but not the body of a function: replace every function that names what you renamed, and check raw SQL, scripts and `AdminColumns.txt`.

Schema changes also update the [schema diagram](../database-schema.md), and `scripts/sql/gateway-role.sql` names tables with their schema.
