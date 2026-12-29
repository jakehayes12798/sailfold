# Query the household database by hand

Read your records directly from PostgreSQL on the host with no AI service involved.

This role sees every member's records, including ones the apps would hide from you, and nothing you read is logged. Treat results, exports and screenshots as private, and do not paste them into an issue or a chat.

## Connect

The read-only role is `sailfold_backup`, created by `setup-backup-role.ps1`. Its password is the `Password=` part of the Secrets Manager secret `Sailfold:Database:BackupConnectionString` in the host project. Paste it only into the password prompt, and clear the clipboard afterwards.

```powershell
& 'C:\Program Files\PostgreSQL\18\bin\psql.exe' -h localhost -U sailfold_backup -d sailfold
```

Type `\x auto` and `\pset pager off` for readable output; `\q` quits. In pgAdmin, register a server with the same values and leave **Save password** off.

## Find your way around

The [database schema](database-schema.md) shows every table, column and relationship. To explore it interactively, paste [database-schema.dbml](database-schema.dbml) into <https://dbdiagram.io>.

| Schema | Contents |
|---|---|
| `core` | What two or more areas share: the household, people and pets, sharing, documents, attachments, facts, reminders, audit |
| `goals`, `commitments` | Goals and habits, household commitments |
| `calls` | Call recordings and transcripts |
| `notifications` | Push delivery, activity state, host alerts |
| `mobile` | Phone sign-ins, reminder monitoring, confirmed actions |
| `integrations` | Connected apps, the inbound webhook |
| `mail`, `media`, `weather` | Mailboxes, the watch list, chosen places |
| `pets` | Pet records |
| `health` | People's records as FHIR R4, providers, connections |
| `finance` | Accounts, transactions, credit reports |
| `bills` | Bill history |
| `vehicles`, `smarthome`, `wellness` | Vehicles, smart home readings, phone usage |

Every person and pet is a row in `core.data_subject`; other tables point to it with `SubjectId` or `PetId`. Table and column names are `snake_case` and need no quotes. `\dn`, `\dt pets.*` and `\d pets.pet` list schemas, tables and columns.

```sql
SELECT s.display_name, p.species, p.breed, p.birth_date, p.status
FROM pets.pet p
JOIN core.data_subject s ON s.id = p.subject_id
ORDER BY s.display_name;

-- Health records per person and type
SELECT s.display_name, r.resource_type, count(*)
FROM health.resource r
JOIN core.data_subject s ON s.id = r.subject_id
WHERE r.is_current
GROUP BY 1, 2 ORDER BY 1, 2;

-- Account balances (as of updated_at)
SELECT s.display_name, a.name, a.current_balance, a.updated_at
FROM finance.account a
JOIN core.data_subject s ON s.id = a.subject_id
ORDER BY 1, 2;
```

`is_current` means the latest version of a record, not that a medication is still taken. Money out is positive in `finance.transaction`.

To save a result, `\copy (SELECT ...) TO 'C:/path/private/out.csv' CSV HEADER` on one line. The file is not encrypted; delete it when done.

## Roles

Every role that can read a table reads all of its rows. What differs is whether it can write:

| Role | A hand query returns | Can it write |
|---|---|---|
| `sailfold_backup` (use this) | Every row | No |
| `sailfold`, `sailfold_gateway` | Every row of the tables they are granted | Yes |
| `postgres` | Every row | Yes, with no safety net |

The apps' sharing rules live in the application, not the database, so no hand query applies them. Never edit records by hand; it skips validation, history and audit.

## When something does not work

| You see | Do this |
|---|---|
| `password authentication failed` | Copy only the part after `Password=`; otherwise `setup-backup-role.ps1 -ResetPassword` and update the secret |
| `role "sailfold_backup" does not exist` | Run `setup-backup-role.ps1` |
| `connection refused` | Check the PostgreSQL service is running |
| `column ... does not exist` | Check the name with `\d schema.table`; columns are `snake_case` |

If Secrets Manager is unreachable, connect as `postgres` with the password from your password manager (keep an offline copy) and first run `SET default_transaction_read_only = on;`. This only guards against mistakes.
