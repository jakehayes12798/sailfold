# Activity and notifications

## Activity feed

`list_activity_events` returns the newest current care reminder events and alerts (`schemaVersion: 1`, default 50, maximum 100). It is a projection of the shared reminder store (the gateway fills it at start and hourly from Health records and from pet items due within 60 days; a reminder read also stores rows for a caller who may change them, and never for anyone else, who sees a null `id` until the next pass), so replaying the same source data keeps each event's identity, and a change updates its `updatedAt`. The caller needs a signed-in app session and read access; the feed covers your own Health events and household Pets events, never source payload text. Each event carries `evidence` (deterministic sources and the rule that shows it), a per-account `read` flag (`mark_activity_event_read`, reset by a new revision) and `snoozedUntil`.

Preferences are per account, default off: quiet hours in a time zone and an optional `dailyLimit` (1 to 100, 0 for none). `snooze_activity_event` takes 1 to 720 hours, or 0 to end it, and holds only your notifications.

Alerts are also events, evaluated at start and hourly: `stale-sync` (a health connection needs sign-in or has not synced for 3 days) and `share-expiring` (a share you made ends within 7 days). They clear themselves when the condition ends.

## What gets delivered

Both phones and browsers receive only the text "Open Sailfold to check Activity." and a path to the reminder, which the app rechecks before showing. An event is delivered only if it is still active, notifications are on, you may see it, it is not snoozed, you are outside quiet hours, you are under your daily limit and you have an enrolled device. A ledger stops repeats. A worker checks every minute and only covers events changed in the last 48 hours, so longer outages drop notifications.

Delivery needs the Gateway role's permissions on the push tables; rerun the installer after upgrading.

## Browser notifications

Web Push, free. A member turns on **Notifications in this browser** under Activity. On iPhone and iPad, first add the site to the Home Screen and sign in from that icon. Delivery stops on sign-out or switching it off, after 30 days without sign-in in that browser, when another member signs in there, when the login is removed, or when the push service reports the subscription gone.

Owner setup, once. Generate a P-256 key straight to the clipboard, never a file:

```powershell
$k = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256); Set-Clipboard $k.ExportPkcs8PrivateKeyPem(); $k.Dispose()
```

Save it as a secret in the Gateway's Secrets Manager project, clear the clipboard, then:

```powershell
dotnet user-secrets set "Sailfold:WebPush:VapidKeySecretId" "<secret id>" --project Sailfold.Gateway
.\scripts\republish-all.ps1
```

`Gateway:PublicUrl` is sent as the contact address. Replacing the key invalidates every subscription.

## Phone push (Android, Firebase)

Off by default, and not verified on a device.

1. Create a Firebase project with an Android app for the package name, keep `google-services.json` outside source control and set `GOOGLE_SERVICES_JSON` before building. A build without it reports push as unavailable.
2. Store a service account JSON in Secrets Manager, give the Gateway account read access, and set `Sailfold__MobilePush__Fcm__Enabled=true`, `...__ProjectId` and `...__ServiceAccountSecretId`.
3. Enable the Firebase Cloud Messaging API for the project.

The app registers its token with `register_push_device` when permission is granted; `get_push_device_status` never returns the token. Revoking the device stops delivery.

## Home server alerts

Administrators receive an alert when a problem starts and another when it ends, such as low disk space, a media server that stops answering or a stale backup. Quiet hours hold them. See [watching storage and services](operations.md#watch-storage-and-services).

## Not built

iOS push (the `apns` provider is reserved and rejected), per-category limits, and a readable record of failed deliveries.
