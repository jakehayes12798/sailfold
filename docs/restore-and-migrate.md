# Restore and migrate a host

For losing a Windows host (disk failure, reinstall) or moving to a new PC. A clean-host rehearsal and measured recovery times are not yet verified on a host.

## Gather first

- The repository at the version the backup came from, PostgreSQL 18 (a dump from 17 also restores into it), the .NET SDK, Git, rclone, `bws` and Tailscale.
- Access that does not depend on the old host: the off-site storage account and its OAuth client, the rclone crypt password and salt, Secrets Manager, Auth0, the tailnet and provider registrations. Confirm from another device that you can pass sign-in and MFA.
- Your private inventory of settings, folder paths, schedules, callback URLs and secret IDs.
- A staging folder on an encrypted disk, a fresh document root and a new database name.

For a planned move, keep the old host available until the new one is verified, and use the same version for the first cutover.

## Retrieve the backup

Recreate the rclone remotes with the same crypt settings, then pick a snapshot. If file names are not readable, fix the crypt settings before going on.

```powershell
rclone lsf 'gdrive-crypt:<backup-folder>/db'
rclone copyto 'gdrive-crypt:<backup-folder>/db/<dump-name>.dump' 'C:\private-staging\sailfold.dump'
rclone copy 'gdrive-crypt:<backup-folder>/documents' 'C:\private-staging\documents'
rclone copy 'gdrive-crypt:<backup-folder>/attachments' 'C:\private-staging\attachments'
pg_restore --list 'C:\private-staging\sailfold.dump'
```

The document copy is cumulative, so it can hold files the database no longer references. Keep unreferenced files aside. Restore attachments to the folder set by `Sailfold:Attachments:Root`.

## Restore and verify locally

1. Set up the host as in the [quickstart](quickstart.md), with new machine credentials and a new database secret. Leave Funnel off.
2. Restore into an empty database owned by the app role:

   ```powershell
   createdb -h localhost -U postgres -O sailfold --template=template0 --encoding=UTF8 --locale-provider=builtin --builtin-locale=C.UTF-8 sailfold_restore
   pg_restore -h localhost -U postgres -d sailfold_restore --role=sailfold --no-owner --no-privileges --single-transaction 'C:\private-staging\sailfold.dump'
   ```

3. Point the database secret at the restored database and remove any direct connection override. Confirm `sailfold` is not a superuser.
4. Run `republish-all.ps1` with your folder options to apply migrations and grants. Leave Plaid and health system settings out and sync tasks off, so the copy cannot refresh live connections.
5. Check local `/healthz`, compare table counts with the source or a scratch restore of the same dump, open a restored document, run an authorized read for each Lens, and confirm a disallowed account is refused. If the store is encrypted, run `--verify-document-store` with the original key ([encryption](document-encryption.md)).

The restore drops the dump's privileges. `republish-all.ps1` and `setup-backup-role.ps1` set them again, including which roles may run the log maintenance functions, so run both.

## Re-check access

A dump holds access as it was when it was taken, so shares, sessions and settings ended since then are active again. Finish both steps before Funnel is turned on:

1. End every restored session, share and link. This signs out every phone, removes push registrations, stops pet care links, removes vehicle drivers, stops sharing saved weather places, revokes health, recording, finance and goal shares, makes commitments private and mailboxes personal, drops the webhook address and secrets and turns smart home control off:

   ```powershell
   psql -h localhost -U postgres -d sailfold_restore -v ON_ERROR_STOP=1 -c "UPDATE mobile.session SET revoked_at = now(), updated_at = now() WHERE revoked_at IS NULL; DELETE FROM notifications.push_registration; UPDATE pets.care_share SET revoked_at = now(), updated_at = now() WHERE revoked_at IS NULL; UPDATE core.access_grant SET revoked_at = now(), updated_at = now() WHERE revoked_at IS NULL; DELETE FROM vehicles.vehicle_driver; UPDATE weather.location SET is_shared = false, updated_at = now() WHERE is_shared; UPDATE goals.share SET revoked_at = now(), updated_at = now() WHERE revoked_at IS NULL; UPDATE commitments.commitment SET visibility = 'private', shared_with = '{}', updated_at = now() WHERE visibility <> 'private'; UPDATE mail.mailbox SET is_shared = false, updated_at = now() WHERE is_shared; DELETE FROM integrations.inbound_webhook; UPDATE smarthome.entity SET control_enabled_at = NULL, controller_ids = '{}', updated_at = now() WHERE control_enabled_at IS NOT NULL;"
   ```

2. Guardianships are not changed by that command. Have each adult check them with `list_health_shares` in the local Health Lens and end the ones that should have ended. No tool ends a guardianship, so list them and then end each by its id:

   ```powershell
   psql -h localhost -U postgres -d sailfold_restore -c "SELECT g.id, a.display_name AS guardian, c.display_name AS child, g.starts_on, g.ends_on FROM core.guardianship g JOIN core.data_subject a ON a.id = g.guardian_id JOIN core.data_subject c ON c.id = g.child_id;"
   ```

   ```powershell
   psql -h localhost -U postgres -d sailfold_restore -v ON_ERROR_STOP=1 -c "UPDATE core.guardianship SET ends_on = current_date - 1, updated_at = now() WHERE id = '<guardianship id>';"
   ```

After Funnel is on, pair phones again and turn notifications back on, have people share again what should still be shared, add vehicle drivers again, create any pet care links you still need, disconnect mailboxes that had been removed, [issue new webhook secrets](webhooks.md) and give them to the sending apps, and turn smart home control back on for the devices you choose.

## Cut over

1. Stop writes, imports and sync jobs on the old host. For a move, take a final backup and repeat the restore with it, including [the access check](#re-check-access).
2. Turn off the old Funnel. If the public address changed, update `Gateway:PublicUrl`, the audience, Auth0 API and redirect settings, provider callbacks and connector URLs, then reinstall.
3. From another device check `/healthz`, a 401 without a token and authorized reads. Then enable provider settings, writes and sync tasks.
4. Run `scripts/setup-backup-role.ps1 -ResetPassword -Database sailfold_restore` (your restored database; on Linux `./scripts/linux/setup-database.ps1 -Backup -ResetPassword -Database sailfold_restore`), re-register the backup task and confirm one backup succeeds.
5. Revoke the old host and Gateway tokens. If the old machine is untrusted, rotate every other credential too.

If validation fails before writes resume, disable the new Funnel and tasks and restart the old host. If the new host already accepted writes or refreshed a provider token, stop both and reconcile before routing clients back.

Delete decrypted staging files when done.
