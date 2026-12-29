# Operations guide

Day-to-day running and recovery of a Windows host. Settings, secrets, sign-in and integrations are in [configuration](configuration.md). Check environment-specific values against your own host before changing anything.

## What runs where

| Piece | Role |
|---|---|
| PostgreSQL 18 | All records, local only, one database per household |
| `SailfoldGateway` service | The remote entry point, listening on `127.0.0.1:5180` |
| Tailscale Funnel | Publishes the Gateway over HTTPS |
| Auth0 | Signs people in |
| Local Lens servers (stdio) | Host-only tools such as file import and sharing |
| Document and attachment folders | Original files, call recordings, photos and videos |
| Backups | Nightly dump and encrypted off-site copy |

Logs are `sailfold-gateway.log` and `sailfold-backup.log` in the log folder. On Windows the Gateway log, `host-status.json` and `file-check.json` are in its `gateway` subfolder, the only part the service can write; the installer also removes every other account's write access to the folders above the program and log folders, limits the folders it manages to SYSTEM, Administrators, you and the service, and refuses a program folder holding files another account owns. For temporary debugging set `Sailfold:Logging:MinimumLevel` to `Debug`, run `install-gateway-service.ps1 -SkipPublish`, and remove it afterwards. See [architecture](architecture.md) for how the pieces fit, and [database by hand](database-by-hand.md) to read records without any AI service.

## Operating cost and CI budget

Current owner-reported operating-cost estimate (December 2026):

- Domain registration: approximately $9/year.
- VPN: approximately $3/month.
- Combined baseline: approximately $45/year; budget roughly $50/year to allow for small variations.
- The owner considers this cost worthwhile for Sailfold's utility and security.

## Scripts

Run from the repository folder. Each script's help (`Get-Help .\scripts\<name>.ps1`) lists its options.

| Script | Use |
|---|---|
| `setup-sailfold.ps1` | Guided first setup |
| `setup-pets-database.ps1` | Once: creates the database and app role |
| `install-gateway-service.ps1` | After Gateway code, settings or migration changes. `-SkipPublish` for settings only, `-DryRun` to preview, `-Uninstall` removes the service |
| `set-host-always-on.ps1` | [Keep the host available](quickstart.md#keep-the-host-available): checks power, services, Tailscale and update settings; `-Apply` sets them |
| `set-gateway-address.ps1` | [Change the gateway's address](#change-the-gateways-address) |
| `republish-all.ps1` | Full release: build, stop, migrate every schema, publish Gateway and local Lenses, restart |
| `publish-pets-lens.ps1`, `publish-health-lens.ps1` | Republish one local Lens (stop it first) |
| `verify-gateway-secrets-access.ps1` | Proves the Gateway token reads only its own project |
| `add-household-member.ps1` | Add a person |
| `setup-backup-role.ps1`, `backup-sailfold.ps1`, `restore-test.ps1` | Backups |
| `check-host-health.ps1`, `watch-host.ps1`, `check-admin-funnel.ps1` | Monitoring |
| `cleanup-test-data.ps1`, `create-test-database.ps1` | Test data and tests |

`republish-all.ps1` needs an elevated terminal. Before it stops anything it checks that the Secrets Manager IDs the Gateway needs are set, searching Bitwarden by name for missing ones; `-RepromptAllSecrets` re-enters them. It interrupts the Gateway while it runs. Take a backup before a migration that changes existing data. If a migration fails, leave the Gateway stopped until the schema and recovery plan are checked, because earlier schemas may already have migrated. `-SkipGateway` and `-SkipLenses` skip migrations.

On a Windows host installed before the folders above the program and log folders were protected, run `install-gateway-service.ps1` or `republish-all.ps1` elevated once before publishing a Lens from an unelevated terminal; until then the publisher cannot set those permissions and stops with that instruction.

Lens publishing swaps a fresh build into place. If Windows blocks the swap, close connected MCP clients and retry. Reconnect with `/mcp` afterwards.

## Common jobs

- A failed install: the gateway installers stop before touching the service when a migration has not been applied, and name it. The role script runs in one transaction; if it fails, the previous service is started again and the message names the failed statement.
- After a new migration: run `republish-all.ps1`, or `dotnet run --project Sailfold.Gateway -- --migrate` followed by `install-gateway-service.ps1 -SkipPublish` so the service role gets grants on new tables.
- After adding or renaming a tool: start a new chat or toggle the connector, because clients cache the tool list.
- After a reboot: check `Get-Service SailfoldGateway` and the public `/healthz`.
- Check an installation without changing it: ask a write-level account to run `verify_sailfold_setup`, or run `dotnet run --project Sailfold.Gateway -- --verify-setup` on the host.
- Version: ask `get_sailfold_version` or read the `Sailfold starting:` log line. `vYYYY.MM.DD-3-g<sha>` means three changes after that release; `-dirty` means uncommitted changes.
- Delete a person's health data: `delete_health_data` shows counts first and needs confirmation; only the person or their active guardian can do it. Database backups rotate out (by default 14 local copies and 30 days off-site), but one off-site dump per month is kept for 12 months, so deleted data can remain in backups for 12 months. Document files already copied off-site are not pruned at all, so remove them by hand. After restoring an older backup, delete again.

### Upgrading past the household key removal

One release removes the household key and row-level security ([ADR-0025](adr/0025-one-database-needs-no-household-key.md)). It drops columns, so it cannot be undone in place.

1. Run the backup and `.\scripts\restore-test.ps1`, and keep that dump.
2. Run `.\scripts\republish-all.ps1`. It migrates every schema with the services stopped (on Linux, stop the gateway, then run `./scripts/linux/setup-database.ps1` and reinstall it). The migration stops without changing that schema if `core.household` has more than one row.
3. Then run `.\scripts\setup-backup-role.ps1`, which takes `BYPASSRLS` away from the backup role (Linux: `./scripts/linux/setup-database.ps1 -Backup`). Running it before step 2 makes the backup fail until the migration has run.

Do not run the gateway or a Lens from before the release against the migrated database. To go back, restore the dump from step 1 and run the previous release.

## Change the gateway's address

Use this after renaming the machine or the tailnet. Rename it in Tailscale first. Then, on the host, as the user who set up the gateway (on Windows in an elevated PowerShell):

```powershell
.\scripts\set-gateway-address.ps1 -DryRun
.\scripts\set-gateway-address.ps1
```

`-DryRun` shows the plan and changes nothing. The new address is the name Tailscale reports, or `-Address https://host.example.ts.net`. The script:

1. Rewrites every User Secret of this repository's projects that is a URL on the old host, `Gateway:PublicUrl` last, so an interrupted run can be run again.
2. Re-runs the service installer with `-SkipPublish`. It asks for the same things as any install: on Windows the `postgres` password, and the gateway's Secrets Manager token when an integration needs one. Pass other install folders as `-InstallArguments @{ LogDir = 'D:\logs' }`, or use `-SkipInstall`.
3. Adds the Funnel and `serve` mappings under the new name. The admin explorer's port is never made public.
4. Lists what no script can change. Running it again prints the list again.

The list, which covers only the integrations you have set up:

| Outside the script | What to do |
|---|---|
| Auth0 API | Create a new API whose identifier is `<new address>/mcp`, then authorize the applications again. An identifier cannot be edited, and MCP clients name the server's own URL when they sign in. |
| Auth0 web application | New callback URL (`/web/signin-callback`) and logout URL |
| Google, health systems, Plaid | New redirect URIs at each provider. Linked banks keep the old webhook address until linked again. |
| MCP clients | Remove the connector and add the new `/mcp` URL |
| Android app | **Server address** on the sign-in screen ([mobile setup](mobile-setup.md#change-the-server-address)). A build whose audience is not `<address>/mcp` needs a new build instead |
| Web notifications, webhook senders, links already sent | Turn notifications on again, update sender URLs, create links again |
| Anything else naming the old address | Bookmarks, scheduled health checks, other apps' `.env` files, domain redirects |

The Auth0 domain and client IDs do not change.

## Backups

The dump runs as `sailfold_backup`, a role that reads every table and writes none. Create it once with `.\scripts\setup-backup-role.ps1` and keep its connection string in the host secrets project, never the Gateway's.

One-time rclone setup: install rclone, create a `drive` remote and a `crypt` remote on top of it, and save the crypt password and salt in Bitwarden. Without them the backups cannot be read. Then:

```powershell
.\scripts\backup-sailfold.ps1 -Register   # nightly at 03:00; pass your folder options too
.\scripts\restore-test.ps1                   # expect RESTORE TEST PASSED
```

Each run dumps the database, checks the dump with `pg_restore --list`, keeps the last 14 dumps locally, copies the dump, documents and attached media to the encrypted remote with `copy` (a local deletion never erases the off-site copy), and prunes off-site dumps older than 30 days. It uploads nothing unless `-Remote` names an rclone `crypt` remote. Without `-DocumentRoot` the run copies the folder in the Gateway's `Sailfold:Documents:Root` User Secret, else the default; pass `-DocumentRoot` if you installed the Gateway with it. If the folder is missing, or the default is passed while the secret names another folder, the run copies the rest and is reported failed.

The first run of each month to get that far also keeps its dump in the remote's `db-monthly` folder, and copies there older than 12 months are removed. If that upload fails the run is reported failed and the next run tries again. Data deleted from Sailfold can therefore remain in backups for 12 months. Google Drive also holds removed files in its trash for up to 30 more days unless you empty it.

A good run ends with `Off-site OK` in the log; a line with `FAILED:` says why.

Attached videos are copied last and only while `-VideoReserveGB` (default 10) stays free on the target, so they cannot block the database backup. When they do not fit the run is reported failed. Partial video uploads are not backed up.

The registered task runs under its Windows account while that account is signed in; a missed run starts later. Run `restore-test.ps1` monthly and after big changes. To keep source files protected at rest, see [document encryption](document-encryption.md). To recover, see [restore and migrate](restore-and-migrate.md).

A host installed under the old name follows [moving to the Sailfold names](rename-to-sailfold.md); its earlier backups stay in the old remote folder.

To move a host from PostgreSQL 17, follow [upgrade PostgreSQL](postgresql-upgrade.md).

## Monitoring

`check-host-health.ps1` checks PostgreSQL, the Gateway, the Lenses, free space, the public URL and backup age. Run it as the account that runs the local Lenses:

```powershell
.\scripts\check-host-health.ps1 -StoragePath C:\Sailfold\documents,D:\Sailfold\backups `
  -MinimumFreeGiB 10 -PetsLensDll <PetsLensDir>\Sailfold.Lens.Pets.dll `
  -HealthLensDll <HealthLensDir>\Sailfold.Lens.Health.dll `
  -PublicHealthUrl https://host.example.ts.net/healthz -BackupLogPath <LogDir>\sailfold-backup.log
```

For unattended checks, register the event source once (`New-EventLog -LogName Application -Source SailfoldHealth`, elevated Windows PowerShell), then schedule the script with `-EventLog` every five minutes. Failures raise event 4601. Also point an external HTTPS monitor at `/healthz`, which catches outages the host cannot report.

### Watch storage and services

Administrators can ask `get_storage_status` for free space, top-level folder sizes, drive health, the last successful backup and whether the media server is answering, and get a push when a drive runs low, the media server stops answering or the backup goes stale, and again when it recovers. Windows only.

1. Name the administrators (logins already in `Gateway:Users`; without this, `Gateway:Admin:Users` is used):

   ```powershell
   dotnet user-secrets set "Gateway:HostWatch:Administrators:0" "<issuer|subject>" --project Sailfold.Gateway
   ```

2. Run `.\scripts\republish-all.ps1` elevated. It registers the `Sailfold host watch` task (`watch-host.ps1`), which runs every five minutes as you and writes `host-status.json` beside the Gateway log.
3. Turn on [notifications](notifications.md) as an administrator.

Folder names appear in the answer, so they reach the AI service. Defaults are 10 GiB free and a backup at most 36 hours old; re-register with `watch-host.ps1 -Register -MinimumFreeGiB 50` to change them. With a log folder other than `C:\Dev\logs`, add `-LogDir` naming its `gateway` subfolder.

#### Media server and outside monitor

Both are optional and off until set. Run these as the user who runs the watch. The next run, at most five minutes later, picks them up.

To watch a media server, save the address that answers HTTP 200 while it runs. Jellyfin's is `/health`, under its base URL if it has one:

```powershell
dotnet user-secrets set "HostWatch:MediaServerUrl" "http://127.0.0.1:8096/health" --project Sailfold.Gateway
```

The Gateway cannot send a push about itself, PostgreSQL or a computer that is off, so [Healthchecks.io](https://healthchecks.io) watches for those:

1. Add a check used only for this. Set **Period** to 5 minutes and **Grace** to 30 minutes, which rides out a restart or a long folder scan, and choose how it notifies you.
2. Copy its ping URL. It works like a password: do not put it in a file in this repository, an issue or a chat. Then save it:

   ```powershell
   dotnet user-secrets set "HostWatch:PingUrl" "<your ping URL>" --project Sailfold.Gateway
   ```

3. Run the task once and check that the Healthchecks page shows a ping:

   ```powershell
   Start-ScheduledTask -TaskName 'Sailfold host watch'
   ```

The watch pings the check while PostgreSQL and the Gateway answer and pings its `/fail` address when either does not, so a republish can report one short failure. If the pings stop, Healthchecks reports it after the grace time.

### Check stored files for damage

With an administrator named (step 1 above), the Gateway compares every document, call recording and attached photo or video with the fingerprint recorded when it was stored. It runs once a day and only reads: it never repairs, moves or deletes a file. It does not look for files the database does not know about.

Administrators get a push when a file is first found missing, damaged or changed, or unreadable, and another when none is left. A further file in a condition that is already alerting sends no new push. Ask `get_file_check` for the list, which gives each record's kind, id, path within its store folder and next step, never the uploaded file name.

The report is `file-check.json` beside the Gateway log (`Gateway:FileCheck:ReportPath` to move it), with how long the pass took. To check again sooner than a day, for example after restoring a file, delete it; the next hourly pass writes a new one. A file being read by the check cannot be deleted for that moment, so retry a deletion that reports a file in use.

## Troubleshooting

| Symptom | Check |
|---|---|
| Assistant says the connection does not respond | `Get-Service SailfoldGateway`, then `/healthz` locally and publicly. Local good and public bad means Funnel: `tailscale funnel status` |
| Tailscale reports `NoState` | Confirm the Tailscale service is running and launch its Windows client, then check Funnel again |
| Funnel not serving | `tailscale funnel --bg 5180`; Funnel must be enabled for the tailnet |
| Signed in but tools answer 403 | Login missing from `Gateway:Users`, or the installer was not re-run |
| `access_denied` at sign-in | Login missing from the Auth0 allow-list Action |
| Adding a connector shows `Couldn't start sign-in` | The tenant may be full: see [Connector sign-in blocked by the application limit](#connector-sign-in-blocked-by-the-application-limit) |
| Gateway will not start | Gateway log: usually bad settings, PostgreSQL stopped or a port in use |
| Database unreachable | PostgreSQL service; grants after a migration |
| Backup log shows FAILED | Read the line. Expired token: `rclone config reconnect <remote>:` |

Audit trail: record changes are written to append-only change logs with actor and origin, and the Gateway log names each remote tool call and caller without arguments.

Retention: the gateway removes sync runs and inbound webhook events after 90 days, and access log entries and reminder monitor events after one year, at start and then daily ([what is kept longer](adr/0024-operational-records-are-pruned.md)). A table it cannot prune is logged as `Old records in <table> were not removed`, with the cause and the next step. After upgrading to a version that adds pruning, run `--migrate` and then the service installer, which grants the gateway role the pruning function.

### Connector sign-in blocked by the application limit

With Dynamic Client Registration (DCR) on, each time an AI connector is added or retried it can register a new application in the Auth0 tenant. Auth0's [entity limit policy](https://auth0.com/docs/troubleshoot/customer-support/operational-policies/entity-limit-policy) lists 10 applications for the Free plan (checked 2026-12-27). The policy does not say how registered clients are counted, but stale registrations have filled a tenant to that limit here.

How it looks:

- The Claude app shows only `Couldn't start sign-in`.
- The underlying Auth0 error is `too_many_entities`: `You reached the limit of entities of this type for this tenant`.
- The Gateway and ordinary sign-in stay healthy, so restarting the Gateway does not help.

To clear it:

1. List the applications with `scripts\auth0-claude-clients.ps1 -Domain <tenant domain>`. The list needs a Management API credential; `Get-Help` describes the options.
2. Delete stale registrations, in the Auth0 dashboard or with `-Prune <client ids>` (`-WhatIf` previews). Auth0 does not say which device a registration belongs to. A device whose registration you delete must remove and add its connector again.
3. Add the connector again. If Auth0 still reports the limit while the dashboard shows free slots, contact Auth0 Support. Some users report a count that did not drop after deletion (community reports, not confirmed here).

To stop it recurring, [close open connector registration](configuration.md#close-open-connector-registration). A connector can also use a client you register yourself (in Claude, `Use your own OAuth client`), which creates no new registrations but changes how people sign in.

## Test data and tests

`cleanup-test-data.ps1` removes machine-named test people, pets and providers left in a real database. The default run is a dry run that reports what would be removed and kept. Then run `backup-sailfold.ps1 -SkipUpload` and `cleanup-test-data.ps1 -Apply`, which requires a dump from the last 24 hours and asks you to type the database name. People with append-only reminder history are kept unless you add `-IncludeMonitorHistory`, which permanently deletes that history.

`.\scripts\create-test-database.ps1 -Run` recreates the scratch database `sailfold_test` and runs the tests with a test-only role. It refuses a database name without `test` and never touches real data.

## Setup topics named by error messages

Some messages point here by name. Each is documented in the configuration guide.

### Gateway secrets access

See [Gateway secrets access](configuration.md#gateway-secrets-access).

### Add a household member

See [Add a household member](configuration.md#add-a-household-member).

### Opt in to a health system

See [Opt in to a health system](configuration.md#opt-in-to-a-health-system).

### Connect Google mailboxes

See [Connect Google mailboxes](configuration.md#connect-google-mailboxes).

### Banks and investments

See [Banks, investments and credit reports](configuration.md#banks-investments-and-credit-reports).

### Call recording transcription

See [Call recording transcription](call-recordings.md#call-recording-transcription).

### Close open connector registration

See [Close open connector registration](configuration.md#close-open-connector-registration).
