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
rclone copyto 'gdrive-crypt:<backup-folder>/db/<dump-name>.dump' 'C:\private-staging\guardianeye.dump'
rclone copy 'gdrive-crypt:<backup-folder>/documents' 'C:\private-staging\documents'
rclone copy 'gdrive-crypt:<backup-folder>/attachments' 'C:\private-staging\attachments'
pg_restore --list 'C:\private-staging\guardianeye.dump'
```

The document copy is cumulative, so it can hold files the database no longer references. Keep unreferenced files aside. Restore attachments to the folder set by `GuardianEye:Attachments:Root`.

## Restore and verify locally

1. Set up the host as in the [quickstart](quickstart.md), with new machine credentials and a new database secret. Leave Funnel off.
2. Restore into an empty database owned by the app role:

   ```powershell
   createdb -h localhost -U postgres -O guardianeye guardianeye_restore
   pg_restore -h localhost -U postgres -d guardianeye_restore --role=guardianeye --no-owner --no-privileges --single-transaction 'C:\private-staging\guardianeye.dump'
   ```

3. Point the database secret at the restored database and remove any direct connection override. Confirm `guardianeye` is neither a superuser nor `BYPASSRLS`.
4. Run `republish-all.ps1` with your folder options to apply migrations and grants. Leave Plaid and health system settings out and sync tasks off, so the copy cannot refresh live connections.
5. Check local `/healthz`, compare table counts with the source or a scratch restore of the same dump, open a restored document, run an authorized read for each Lens, and confirm a disallowed account is refused. If the store is encrypted, run `--verify-document-store` with the original key ([encryption](document-encryption.md)).

## Cut over

1. Stop writes, imports and sync jobs on the old host. For a move, take a final backup and repeat the restore with it.
2. Turn off the old Funnel. If the public address changed, update `Gateway:PublicUrl`, the audience, Auth0 API and redirect settings, provider callbacks and connector URLs, then reinstall.
3. From another device check `/healthz`, a 401 without a token and authorized reads. Then enable provider settings, writes and sync tasks.
4. Run `scripts/setup-backup-role.ps1 -ResetPassword`, re-register the backup task and confirm one backup succeeds.
5. Revoke the old host and Gateway tokens. If the old machine is untrusted, rotate every other credential too.

If validation fails before writes resume, disable the new Funnel and tasks and restart the old host. If the new host already accepted writes or refreshed a provider token, stop both and reconcile before routing clients back.

Delete decrypted staging files when done.
