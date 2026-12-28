# Host quickstart (Ubuntu Server)

Not verified on a real Linux host. The scripts and units are tested against stand-ins only. Check each expected result, and add no real records until the walkthrough, a restart and a restore test have passed.

For Ubuntu Server LTS (written for 26.04, with systemd). Other distributions are not supported. Keep tokens and household values out of the repository, issues and chats.

## 1. Prepare the machine

Install with full-disk encryption, create your own `sudo` user and work as that user, never as `root`. Turn off automatic suspend.

```bash
sudo apt update && sudo apt upgrade
sudo apt install git acl rclone postgresql-common
sudo /usr/share/postgresql-common/pgdg/apt.postgresql.org.sh
sudo apt install postgresql-18
```

Install system-wide, from each publisher's Ubuntu instructions (the service cannot read tools in a home folder): the .NET SDK named in `global.json`, Node.js 26.15.1 or later with npm, PowerShell 7, the Bitwarden Secrets Manager CLI in `/usr/local/bin`, and Tailscale.

Clone into a path with no spaces and build:

```bash
git clone <repository-url> sailfold
cd sailfold
dotnet build Sailfold.slnx
```

## 2. Secrets and database

Create the Bitwarden project, machine account and token as in [step 2 of the Windows guide](quickstart.md#2-create-the-bitwarden-project). Put the token in a `pwsh` session only, and set it again in each new session:

```powershell
$env:BWS_ACCESS_TOKEN = Read-Host -MaskInput 'Host token'
```

Check `systemctl is-active postgresql` and `pg_lsclusters` (version 18, online, port 5432, listening on localhost only; pass `-PostgresPort` otherwise). Then:

```powershell
./scripts/linux/setup-database.ps1 -HouseholdName 'Example Household'
```

It asks you to create the Bitwarden secret `GuardianEye:Database:ConnectionString` and enter its ID, sets the document folder (`/srv/guardianeye/documents` unless you pass `-DocumentRoot`) and applies every migration.

## 3. Public name, sign-in and Gateway

Follow [steps 4 and 5 of the Windows guide](quickstart.md#4-choose-the-public-name) and set the `Gateway:*` user secrets from [step 6](quickstart.md#6-configure-and-install-the-gateway). If an integration reads Secrets Manager, also create the Gateway's own [machine account](configuration.md#gateway-secrets-access). Then:

```powershell
$gatewayToken = Read-Host 'Gateway machine-account token' -AsSecureString   # skip if none is needed
./scripts/linux/install-gateway-service.ps1 -DryRun -GatewayBwsAccessToken $gatewayToken
./scripts/linux/install-gateway-service.ps1 -GatewayBwsAccessToken $gatewayToken
```

| Path (default) | Contents |
| --- | --- |
| `/opt/guardianeye/gateway` | Program files, writable by root only |
| `/etc/guardianeye` | `gateway.settings.json`, readable by root and the service user |
| `/var/log/guardianeye` | Gateway log |
| `/srv/guardianeye/documents` | Household documents |

```bash
systemctl status guardianeye-gateway
curl -s http://127.0.0.1:5180/healthz                                 # {"status":"ok"}
curl -s -o /dev/null -w '%{http_code}\n' -H 'Content-Type: application/json' -d '{}' http://127.0.0.1:5180/mcp    # 401
```

If something failed, read `sudo journalctl -u guardianeye-gateway -n 50` and redact it before sharing.

## 4. Funnel

```bash
sudo tailscale up
sudo tailscale funnel --bg 5180
sudo tailscale funnel status
```

Repeat the two `curl` checks against `https://host.example.ts.net` from a device outside the tailnet. If `/mcp` returns anything but 401, run `sudo tailscale funnel reset` and investigate.

## 5. Back up

1. Run `./scripts/linux/setup-database.ps1 -Backup`, save the connection string in the Bitwarden host project and note its ID.
2. Run `rclone config` to create an encrypted `crypt` remote, and save its password and salt in Bitwarden.
3. Create the root-only environment file the timer reads, with `sudo install -m 0600 /dev/null /etc/guardianeye/backup.env` and `sudoedit`:

   ```ini
   BWS_ACCESS_TOKEN=<host-token>
   GuardianEye__Database__BackupConnectionStringSecretId=<backup-secret-id>
   ```

4. Install the timer, run one backup and read the log. It should end with `Off-site OK`.

   ```powershell
   ./scripts/linux/install-backup-timer.ps1 -Remote 'gdrive-crypt:<backup-folder>'
   sudo systemctl start guardianeye-backup
   Get-Content /var/log/guardianeye-backup/guardianeye-backup.log -Tail 5
   ```

5. Give the `postgres` role a password (`sudo -u postgres psql -c '\password postgres'`), then run the restore test and expect `RESTORE TEST PASSED`:

   ```powershell
   ./scripts/restore-test.ps1 -PgBin /usr/lib/postgresql/18/bin -Remote 'gdrive-crypt:<backup-folder>'
   ```

Attaching photos and videos needs [document encryption](document-encryption.md). The gateway installer creates `/srv/guardianeye/attachments`. To use another folder, pass the same `-AttachmentRoot` to `install-gateway-service.ps1` and `install-backup-timer.ps1`.

## 6. Restart, update and check

Run `sudo reboot` and repeat the checks; the service, PostgreSQL, Funnel and backup timer should return without signing in.

To update, take a backup, set the host token, then:

```powershell
git pull
./scripts/linux/setup-database.ps1 -HouseholdName 'Example Household'   # applies new migrations
./scripts/linux/install-gateway-service.ps1                             # publishes and restarts
```

Pass the same options as at install. Use `-SkipPublish` after changing only settings, `-Uninstall` to remove the service.

Health check (exit code 1 on failure):

```powershell
./scripts/check-host-health.ps1 -StoragePath /srv/guardianeye/documents,/var/backups/guardianeye `
  -PublicHealthUrl https://host.example.ts.net/healthz `
  -BackupLogPath /var/log/guardianeye-backup/guardianeye-backup.log
```

Not covered on Linux: `republish-all.ps1`, the setup wizard, `add-household-member.ps1`, local Lens publishing, call transcription setup and health-check scheduling.
