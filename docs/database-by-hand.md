# Query the household database by hand

Read your records directly from PostgreSQL on the host with no AI service involved.

This role sees every member's records, including ones the apps would hide from you, and nothing you read is logged. Treat results, exports and screenshots as private, and do not paste them into an issue or a chat.

## Connect

The read-only role is `guardianeye_backup`, created by `setup-backup-role.ps1`. Its password is the `Password=` part of the Secrets Manager secret `GuardianEye:Database:BackupConnectionString` in the host project. Paste it only into the password prompt, and clear the clipboard afterwards.

```powershell
& 'C:\Program Files\PostgreSQL\18\bin\psql.exe' -h localhost -U guardianeye_backup -d guardianeye
```

Type `\x auto` and `\pset pager off` for readable output; `\q` quits. In pgAdmin, register a server with the same values and leave **Save password** off.

## Find your way around

The [database schema](database-schema.md) shows every table, column and relationship. To explore it interactively, paste [database-schema.dbml](database-schema.dbml) into <https://dbdiagram.io>.

| Schema | Contents |
|---|---|
| `core` | People, pets, sharing, documents, reminders, recordings, goals, audit |
| `pets` | Pet records |
| `health` | People's records as FHIR R4, providers, connections |
| `finance` | Accounts, transactions, credit reports |
| `bills` | Bill history |
| `vehicles`, `smarthome`, `wellness` | Vehicles, smart home readings, phone usage |

Every person and pet is a row in `core.data_subject`; other tables point to it with `SubjectId` or `PetId`. Most columns are mixed case, so quote them: `"DisplayName"`. `\dn`, `\dt pets.*` and `\d pets.pet` list schemas, tables and columns.

```sql
SELECT s."DisplayName", p."Species", p."Breed", p."BirthDate", p."Status"
FROM pets.pet p
JOIN core.data_subject s ON s."Id" = p."SubjectId"
ORDER BY s."DisplayName";

-- Health records per person and type
SELECT s."DisplayName", r."ResourceType", count(*)
FROM health.resource r
JOIN core.data_subject s ON s."Id" = r."SubjectId"
WHERE r."IsCurrent"
GROUP BY 1, 2 ORDER BY 1, 2;

-- Account balances (as of "UpdatedAt")
SELECT s."DisplayName", a."Name", a."CurrentBalance", a."UpdatedAt"
FROM finance.account a
JOIN core.data_subject s ON s."Id" = a."SubjectId"
ORDER BY 1, 2;
```

`"IsCurrent"` means the latest version of a record, not that a medication is still taken. Money out is positive in `finance.finance_transaction`.

To save a result, `\copy (SELECT ...) TO 'C:/path/private/out.csv' CSV HEADER` on one line. The file is not encrypted; delete it when done.

## Roles

Every role that can read a table reads all of its rows. What differs is whether it can write:

| Role | A hand query returns | Can it write |
|---|---|---|
| `guardianeye_backup` (use this) | Every row | No |
| `guardianeye`, `guardianeye_gateway` | Every row of the tables they are granted | Yes |
| `postgres` | Every row | Yes, with no safety net |

The apps' sharing rules live in the application, not the database, so no hand query applies them. Never edit records by hand; it skips validation, history and audit.

## When something does not work

| You see | Do this |
|---|---|
| `password authentication failed` | Copy only the part after `Password=`; otherwise `setup-backup-role.ps1 -ResetPassword` and update the secret |
| `role "guardianeye_backup" does not exist` | Run `setup-backup-role.ps1` |
| `connection refused` | Check the PostgreSQL service is running |
| `column ... does not exist` | Quote the column name |

If Secrets Manager is unreachable, connect as `postgres` with the password from your password manager (keep an offline copy) and first run `SET default_transaction_read_only = on;`. This only guards against mistakes.
