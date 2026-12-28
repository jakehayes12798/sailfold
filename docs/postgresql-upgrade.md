# Upgrade a host from PostgreSQL 17 to 18

Draft: these steps have not been rehearsed on a real host. Read them through first, and do not remove PostgreSQL 17 until step 7 has passed for a few days.

PostgreSQL does not open a 17 data folder with 18, so the data is moved with a dump and restore into a new 18 server beside the old one. The 17 server is left unchanged, which is the way back. Allow free disk space for a second copy of the database plus the dump.

## 1. Back up and stop writing

1. Run the nightly backup now and check it: `.\scripts\backup-guardianeye.ps1` (on Linux `sudo systemctl start guardianeye-backup`), then `.\scripts\restore-test.ps1`. Do not continue until the log says `Off-site OK` and the test says `RESTORE TEST PASSED`.
2. Stop everything that writes: the Gateway service, local Lenses, scheduled sync tasks and any AI client that starts a Lens.

## 2. Install 18 beside 17

Windows: run `winget install --id PostgreSQL.PostgreSQL.18 --interactive`. `--interactive` shows the installer; without it you are not asked for a password or a port. Set a strong password, take a free port (usually 5433) and skip Stack Builder.

Linux:

```bash
sudo apt install postgresql-18
pg_lsclusters
```

`pg_lsclusters` shows 17 on port 5432 and a new, empty 18 cluster on another port, usually 5433. Below, `5433` means the 18 port.

Compare `postgresql.conf` and `pg_hba.conf` of the two servers and carry over your changes. In particular, `listen_addresses` on 18 must stay `localhost`.

## 3. Dump from 17 with the 18 tools

Use a private folder on an encrypted disk. The files hold everything the database holds, including password hashes.

Windows (PowerShell), with `$bin = 'C:\Program Files\PostgreSQL\18\bin'`. On Linux use `$bin = '/usr/lib/postgresql/18/bin'` and no `.exe`:

```powershell
& "$bin\pg_dumpall.exe" -h localhost -p 5432 -U postgres --globals-only -f C:\private-staging\globals.sql
& "$bin\psql.exe" -h localhost -p 5432 -U postgres -Atc "select datname from pg_database where not datistemplate and datname <> 'postgres'"
```

The second command lists the databases. Dump each one that you want to keep:

```powershell
& "$bin\pg_dump.exe" -h localhost -p 5432 -U postgres -d guardianeye -Fc -f C:\private-staging\guardianeye.dump
```

## 4. Restore into 18

```powershell
& "$bin\psql.exe" -h localhost -p 5433 -U postgres -d postgres -f C:\private-staging\globals.sql
& "$bin\pg_restore.exe" -h localhost -p 5433 -U postgres -d postgres --create --exit-on-error C:\private-staging\guardianeye.dump
```

The first command reports that the role `postgres` already exists; any other error must be fixed before going on. It recreates the application and backup roles with their passwords, so the stored connection strings keep working. Run the second command once for each dump.

## 5. Compare

On both ports, count the rows of the main tables and confirm they match. Then confirm the application role is still restricted:

```powershell
& "$bin\psql.exe" -h localhost -p 5433 -U postgres -d postgres -Atc "select rolname, rolsuper, rolbypassrls from pg_roles where rolname like 'guardianeye%'"
```

`guardianeye` must show `f|f`, and `guardianeye_backup` `f|t`.

## 6. Switch ports

Give 18 the port 17 used, so no connection string changes.

Windows: set `port = 5433` in 17's `postgresql.conf` and `port = 5432` in 18's, stop the `postgresql-x64-17` service, set it to Manual start, and restart `postgresql-x64-18`.

Linux:

```bash
sudo pg_ctlcluster 17 main stop
sudo pg_conftool 17 main set port 5433
sudo pg_conftool 18 main set port 5432
sudo sed -i 's/^auto/manual/' /etc/postgresql/17/main/start.conf
sudo pg_ctlcluster 18 main restart
```

## 7. Start and verify

1. Start the Gateway and check `/healthz` and an authorized read for each Lens.
2. The registered backup task or timer still names the 17 folder. Register it again with your usual options: `.\scripts\backup-guardianeye.ps1 -Register` (Linux: `./scripts/linux/install-backup-timer.ps1`). Run one backup, then `.\scripts\restore-test.ps1`.
3. Run `.\scripts\check-host-health.ps1` with your usual options.
4. Delete the dumps and `globals.sql` from the staging folder.

## Go back

If anything fails before new data has been written, stop 18, give 17 its port back and start it. Once new data has been written to 18, going back loses it: fix forward, or restore an 18 dump into a new server.

After a few good days, uninstall PostgreSQL 17 and delete its data folder.
