# Move a host from PostgreSQL 17 to 18

Draft: these steps have not been rehearsed on a real host. Read them through first, and do not remove PostgreSQL 17 until step 5 has passed for a few days.

An older install cannot be migrated and must start over. The migrations were rebuilt (Issue #195), so this release refuses a database that an earlier one migrated. Do not dump and restore the old database into 18. Start with a new, empty one and enter the records again.

## 1. Back up and export linked banks

Follow "Before you change anything" and "Stop and remove the old installation" in [moving to the Sailfold names](rename-to-sailfold.md). That backup and the old checkout are the only way back to the old records.

Linked banks can move to the new database without relinking, so they use no new slots on a capped Plaid plan. The access tokens stay in Secrets Manager: do not delete the `Plaid:Item:` secrets, do not disconnect the banks, and keep the same Plaid settings on the new install. From a checkout of this release, while its settings still point at the old database, and with the file outside the repository:

A GuardianEye host has not renamed its settings yet (that happens in step 4), and this release reads only the `Sailfold:` names. Point it at the old database for this terminal only. Find the old secret ID:

```powershell
dotnet user-secrets list --project Sailfold.Gateway
```

Then set it under the new name, using the value shown for `GuardianEye:Database:ConnectionStringSecretId`:

```powershell
$env:Sailfold__Database__ConnectionStringSecretId = '<old-secret-id>'
```

If the old install keeps the connection string itself (`GuardianEye:Database:ConnectionString`), set `$env:Sailfold__Database__ConnectionString` to that value instead. Close the terminal after the export so the old setting cannot reach the new install. Then export:

```powershell
dotnet run --project Sailfold.Gateway -- --export-bank-links "$HOME\bank-links.json"
```

The file holds no access token, but it names people and banks. The export does not read a database whose tables predate the current naming standard (Issue #188). For one of those, disconnect the banks as [moving to the Sailfold names](rename-to-sailfold.md) says and link them again.

## 2. Install 18 beside 17

Windows: run `winget install --id PostgreSQL.PostgreSQL.18 --interactive`. `--interactive` shows the installer; without it you are not asked for a password or a port. Set a strong password, take a free port (usually 5433) and skip Stack Builder.

Linux:

```bash
sudo apt install postgresql-18
pg_lsclusters
```

`pg_lsclusters` shows 17 on port 5432 and a new, empty 18 cluster on another port, usually 5433. Below, `5433` means the 18 port.

Compare `postgresql.conf` and `pg_hba.conf` of the two servers and carry over your changes. In particular, `listen_addresses` on 18 must be `localhost`. The Windows installer may set `*`, which listens on every network interface, so check it rather than assume:

```powershell
$bin = 'C:\Program Files\PostgreSQL\18\bin'
& "$bin\psql.exe" -h localhost -p 5433 -U postgres -Atc "ALTER SYSTEM SET listen_addresses = 'localhost'"
```

It takes effect when 18 restarts in step 3. On Linux, run the same statement with that server's `psql`. Also confirm `SHOW data_checksums` returns `on`, the default for a new 18 server.

## 3. Switch ports

Give 18 the port 17 used, so the setup scripts' default reaches it.

Windows: set `port = 5433` in 17's `postgresql.conf` and `port = 5432` in 18's, stop the `postgresql-x64-17` service, set it to Manual start, and restart `postgresql-x64-18`.

On Windows, the gateway service also names the PostgreSQL service it depends on, and that name does not change by itself. Left alone, starting the gateway starts 17 again, and after 17 is uninstalled the gateway does not start at all. From an elevated window, point it at 18 and check the result:

```powershell
sc.exe config SailfoldGateway depend= postgresql-x64-18
```

```powershell
sc.exe qc SailfoldGateway
```

Skip this if the gateway service is not installed yet: the installer in step 4 sets the dependency.

Linux:

```bash
sudo pg_ctlcluster 17 main stop
sudo pg_conftool 17 main set port 5433
sudo pg_conftool 18 main set port 5432
sudo sed -i 's/^auto/manual/' /etc/postgresql/17/main/start.conf
sudo pg_ctlcluster 18 main restart
```

## 4. Create the database and set up again

Follow the rest of [moving to the Sailfold names](rename-to-sailfold.md), from "Rename settings and secrets". The setup scripts create the database with PostgreSQL's built-in `C.UTF-8` locale.

Once the new database is migrated and its people are added, and before you link any bank, import the file:

```powershell
dotnet run --project Sailfold.Gateway -- --import-bank-links "$HOME\bank-links.json"
```

Each bank goes to the person with the same name; to choose another owner, edit `person` in the file. If any entry is refused, nothing is written and each cause is listed. Then ask your assistant to sync each bank, check that its accounts and transactions return, and delete the file. A carried-over link keeps the history window it was created with.

## 5. Check the new host

Confirm the server and database settings. The queries print `on`, `localhost` and `b|C.UTF-8`:

```powershell
& 'C:\Program Files\PostgreSQL\18\bin\psql.exe' -h localhost -U postgres -d sailfold -Atc "SHOW data_checksums" -c "SHOW listen_addresses" -c "SELECT datlocprovider, datlocale FROM pg_database WHERE datname = current_database()"
```

Then sign in on the web and the phone, run an authorized read for each area, run a backup and `.\scripts\restore-test.ps1`, and run `.\scripts\check-host-health.ps1` with your usual options.

## 6. Remove PostgreSQL 17

After a few good days, uninstall PostgreSQL 17 and delete its data folder.

## Go back

Until PostgreSQL 17 is removed, its data is unchanged. Stop 18, give 17 its port back and start it, then run the release noted before the move. On Windows, if you already pointed the gateway service at 18, point it back before starting the gateway. From an elevated window:

```powershell
sc.exe config GuardianEyeGateway depend= postgresql-x64-17
```

Anything recorded in 18 is not carried back to 17.
