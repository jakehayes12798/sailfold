# Each household has its own database

- Status: Accepted, except the household key and row-level security bullet, which [ADR-0025](0025-one-database-needs-no-household-key.md) supersedes

## Context

Health and financial records need strong isolation. In one database shared by many households and filtered by a tenant column, a single mistaken query, migration, backup or administrative action could cross households.

## Decision

- Each household has its own PostgreSQL database, document folder, credentials and backups. Households never share a database.
- PostgreSQL is the system of record. Read tools query stored, normalized data and sync tools fetch and save it, so a provider outage does not hide what was already imported.
- ~~Household-owned records still carry a household key, with forced row-level security as defense in depth.~~ Superseded by [ADR-0025](0025-one-database-needs-no-household-key.md). The runtime role is not a superuser.
- Retained documents are stored outside the database. When a document key is configured, GuardianEye encrypts them itself with authenticated encryption ([document encryption](../document-encryption.md)).
- The household can always read its records on the host with standard PostgreSQL tools, with no AI service, AI account or GuardianEye program ([database by hand](../database-by-hand.md)). Hand queries use the read-only `guardianeye_backup` role.

## Consequences

- Adding a household means a separate deployment or database with its own credentials.
- Cross-household queries and analytics are out of scope.
- Whoever holds the `guardianeye_backup` password reads every member's records, bypassing per-person rules, and hand queries are not in the access log. It suits the operator, who already holds the backups, and is not a way to give a member access.
- A schema change that moves what the hand-access guide queries updates the guide in the same change.
