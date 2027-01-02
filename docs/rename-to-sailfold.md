# Moving a host to the Sailfold names

Draft: these steps have not been run on a real host. Read them through first.

This is for a host installed under the old name, GuardianEye, that starts again with an empty `sailfold` database (Issue #195). No database rows are carried over. Keep the old database, folders and backups until the new host has passed its checks. Do these steps as the Windows user that runs Sailfold. An older checkout of this repository still has the old scripts.

## Before you change anything

1. From the old checkout, run `.\scripts\backup-guardianeye.ps1`, then `.\scripts\restore-test.ps1`. Continue only after `Off-site OK` and `RESTORE TEST PASSED`.
2. Note the commit that checkout is on. A backup from before the rename can only be run by that release.
3. Copy the User Secrets folder (`%APPDATA%\Microsoft\UserSecrets`) to a private, encrypted place.
4. If the old database can be exported, carry your linked banks over instead: see step 1 of [the PostgreSQL move](postgresql-upgrade.md). Otherwise, while the old installation still runs, disconnect every linked bank: ask an AI client to run `disconnect_bank_connection` for each one. A connection that is only abandoned with the old database keeps billing at Plaid. Disconnecting does not free a slot on a Plaid plan that limits the number of connections, so check how many you have left first. Note which health systems are connected.

## Stop and remove the old installation

In an elevated PowerShell:

```powershell
sc.exe stop GuardianEyeGateway
sc.exe delete GuardianEyeGateway
Get-ScheduledTask -TaskName 'GuardianEye*' | Format-Table TaskName
```

Note the options of each task listed (folders, remote, times), then remove them. Old tasks run scripts that no longer exist under those names.

```powershell
Get-ScheduledTask -TaskName 'GuardianEye*' | Unregister-ScheduledTask -Confirm:$false
```

Also close any AI client or terminal that runs an old Lens.

On a Linux host, remove the old units instead. The Linux installer refuses to run while the old gateway unit is there.

```bash
sudo systemctl disable --now guardianeye-gateway guardianeye-backup.timer
sudo rm -f /etc/systemd/system/guardianeye-gateway.service /etc/systemd/system/guardianeye-backup.service /etc/systemd/system/guardianeye-backup.timer
sudo systemctl daemon-reload
```

## Rename settings and secrets

1. In each project's `secrets.json` under `%APPDATA%\Microsoft\UserSecrets`, rename every `GuardianEye:` key to `Sailfold:` and keep its value. The script below does that for the projects in this checkout. Run it from the repository root.

   ```powershell
   foreach ($project in Get-ChildItem -Filter 'Sailfold.*' -Directory) {
       $id = ([xml](Get-Content (Join-Path $project.FullName "$($project.Name).csproj") -ErrorAction SilentlyContinue)).Project.PropertyGroup.UserSecretsId
       if (-not $id) { continue }
       $file = Join-Path $env:APPDATA "Microsoft\UserSecrets\$id\secrets.json"
       if (-not (Test-Path -LiteralPath $file)) { continue }
       $text = Get-Content -LiteralPath $file -Raw
       Set-Content -LiteralPath $file -Value $text.Replace('"GuardianEye:', '"Sailfold:').Replace('"GuardianEye":', '"Sailfold":') -NoNewline
   }
   ```

   `Sailfold:Documents:EncryptionKeySecretId` matters most. It must name the same secret as before, because that key opens the stored files and their backups. Sailfold refuses to start while only the old key name is set.

2. Remove the old database secret ID so that setup creates a new connection string for the new database instead of reusing the old one:

   ```powershell
   dotnet user-secrets remove 'Sailfold:Database:ConnectionStringSecretId' --project Sailfold.Gateway
   dotnet user-secrets remove 'Sailfold:Database:ConnectionStringSecretId' --project Sailfold.Lens.Pets
   [Environment]::SetEnvironmentVariable('GuardianEye__Database__ConnectionStringSecretId', $null, 'User')
   [Environment]::SetEnvironmentVariable('GuardianEye__Database__BackupConnectionStringSecretId', $null, 'User')
   ```

   Open a new terminal afterwards.

3. Rename any other variable you set yourself from `GUARDIANEYE_` or `GuardianEye__` to `SAILFOLD_` or `Sailfold__`. These include `SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN`, `SAILFOLD_AUTH0_DOMAIN` and the four `SAILFOLD_ANDROID_KEY*` signing variables. The signing key and its alias do not change.

4. Move the saved host token, if you have one:

   ```powershell
   if (Test-Path "$env:LOCALAPPDATA\GuardianEye\host-bws-token.dpapi") {
       New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\Sailfold" | Out-Null
       Move-Item "$env:LOCALAPPDATA\GuardianEye\host-bws-token.dpapi" "$env:LOCALAPPDATA\Sailfold\"
   }
   ```

5. In Bitwarden Secrets Manager you may rename the project and secrets to `Sailfold`. Their IDs do not change. Do not delete the document encryption key. The two database connection string secrets are recreated below.

## Create the database and install

The setup scripts use port 5432 unless told otherwise, so finish the PostgreSQL 18 move in Issue #195 first, or pass the 18 server's port.

1. `.\scripts\setup-pets-database.ps1` creates the `sailfold` database and role. Store the new connection string as `Sailfold:Database:ConnectionString`.
2. Follow the [quickstart](quickstart.md) to set the database secret ID for the other projects and apply migrations.
3. `.\scripts\install-gateway-service.ps1` installs the `SailfoldGateway` service and the `sailfold_gateway` role. It needs the gateway's machine account token again, because the old settings file in `C:\ProgramData\GuardianEye` is not read. Pass your folder options.
4. `.\scripts\setup-backup-role.ps1` creates `sailfold_backup`.
5. Publish the Lenses (`publish-pets-lens.ps1`, `publish-health-lens.ps1`) and register them again in each AI client as `sailfold-pets` and `sailfold-health`. Remove the old registrations. Permissions that name the old server or tool names must be granted again.

Folders now default to `C:\Dev\sailfold`, `C:\Dev\sailfold-documents` and `D:\Sailfold\attachments`. Start them empty, since files are imported again (#195), and keep the old folders until you no longer need them.

## Enter the records again

1. Add each household member and pair their phones ([quickstart](quickstart.md)).
2. If you exported your linked banks, import them (step 4 of [the PostgreSQL move](postgresql-upgrade.md)) before linking any bank, and do not link those banks again: that uses another Plaid slot and leaves two connections to one bank. Link only the banks that were not carried over, and reconnect each health system.
3. Import your files again.

## Backups

New backups go to `gdrive-crypt:sailfold-backups` as `sailfold-<date>-<time>.dump`. Run `.\scripts\backup-sailfold.ps1 -Register`, one backup and `.\scripts\restore-test.ps1`. Register the sync and watch tasks again (`sync-health-connections.ps1 -Register`; the gateway installer registers the watch task).

Old backups stay where they are, in `gdrive-crypt:guardianeye-backups`, with their `guardianeye-*.dump` names. Do not rename or move them.

- Test one with `.\scripts\restore-test.ps1 -Remote gdrive-crypt:guardianeye-backups`. Rows will differ from the new database.
- To recover old records, restore the dump into a scratch database and run the release noted above against it. See [restore and migrate](restore-and-migrate.md). Old files open with the same encryption key.
- Nothing prunes the old folder, or the old dumps in `C:\Dev\backups`, anymore. They hold private records: delete them yourself when you no longer need them.

## Other clients

- Reinstall the phone app from this release. Its request headers and tool names changed with the gateway's. Uninstall the old app.
- In the browser, sign in again.
- Replace the old `GuardianEye Shepherd sync` userscript with `Sailfold Shepherd sync`, so only one is installed.
- In Auth0, rename the `GuardianEye allow-list` Action to `Sailfold allow-list`, or pass `-Auth0ActionName` to `add-household-member.ps1`.
- If you use the health event log, register the `SailfoldHealth` source.

## What keeps the old name

Renaming these would break stored files or what the identity provider has issued:

| Name | Why |
|---|---|
| `GuardianEyeDocument` and `GuardianEyeSegmented` file headers | Every encrypted file and backup starts with one |
| Scopes `guardianeye:read` and `guardianeye:write` | Permissions of the Auth0 API, already granted to apps and connectors |
| Audience default `guardianeye-mcp` | An Auth0 API identifier cannot be edited |

The file name `scripts/guardianeye-database-secret.ps1` also remains for now, so that permission rules naming it keep applying. Database migrations, decision records and the [PostgreSQL 17 upgrade](postgresql-upgrade.md) describe older installs and keep the names those used.
