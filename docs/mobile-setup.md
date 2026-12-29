# Mobile app setup

For the household administrator and the people signing in on their phones. No public app store release exists, and device behavior described here is not verified on a device.

## Requirements

- A working Gateway at a public HTTPS origin. Never expose PostgreSQL, the document store or local Lens processes.
- An Auth0 **Native** application per environment, using Authorization Code with PKCE, no client secret, refresh token rotation and offline access.
- The Gateway's API audience and the permissions `guardianeye:read` and, only for members who write, `guardianeye:write`.
- The public native client ID, audience and Gateway origin (not secrets).

## Configure

1. In the Auth0 application, register callback and logout URLs:
   - Android: `ID.auth0://DOMAIN/android/ID/callback`
   - iOS: `ID.auth0://DOMAIN/ios/ID/callback`

   `ID` is `app.sailfold.mobile.dev` (development and preview) or `app.sailfold.mobile` (production). `DOMAIN` is the Auth0 hostname without a scheme.
2. Add the client ID to `Gateway:MobileClientIds`.
3. Set `Gateway:MobileSessionClaim` to an issuer-signed access-token claim that identifies one interactive native login and stays stable across refreshes. Not a device ID, a platform header, `sub` or a token ID.
4. [Add each member](configuration.md#add-a-household-member). The Auth0 allow-list and `Gateway:Users` must both accept them.
5. Apply migrations and reinstall the Gateway.

Keep tenant values and secrets in protected configuration, never in the repository.

## Install

Build profiles in `mobile/eas.json`: `development` (development client), `preview` (internal Android APK, for household devices) and `production` (signed Android App Bundle). Share builds privately with your members and do not use mirrors. Android 8.0 (API 26) is the minimum. iOS needs your own Apple signing and a registered callback. Expo Go does not validate native sign-in. See [mobile/README.md](../mobile/README.md) for build commands and environment variables.

## Sign in and add members

Install, open the app, confirm the environment, and sign in with the Auth0 account linked to your person. A new member's first attempt is refused until they are [added](configuration.md#add-a-household-member). Verify with their own account that they see only what was granted.

## Change the server address

On Android, when the app was built with `GATEWAY_AUDIENCE` set to `<GATEWAY_ORIGIN>/mcp`, after the home server's address changes, open **Server address** on the sign-in or "Home server unavailable" screen and enter the new one. Enter only an address you got from the person who manages the server. The app checks that the server there names that address and uses this app's Auth0 tenant, then signs you out, removes the stored session, and keeps the new address. Sign in again. No new build is needed, and the audience follows the address. A build with any other audience has no **Server address** setting and keeps its built address, including when an earlier version saved another one: build and install it again with the new `GATEWAY_ORIGIN`. iOS and the web app have no such setting: iOS needs a rebuild, and the web app uses the address it is served from.

## Lost or retired phones

Sign out in the app to switch accounts. For a lost phone, revoke its Auth0 refresh token and session and revoke it on the Household screen or remove the member's access; uninstalling is not enough. Revoked native sessions stay rejected even with a renewed token. Signing out does not remove the server registration.

## Platform differences

Android can report Health Connect availability, show notifications and sync app usage after the person turns on Usage Access. iOS does not request HealthKit or Screen Time, has no app usage sync and needs separate setup for push.

## Verify

With two synthetic accounts: `/healthz` answers 200; sign-in works and reaches the Gateway; a member cannot read another adult's records without a grant; revoking a session rejects the next request; sign-out clears credentials; and accessibility, large text, dark mode and Back behave.

## Troubleshooting

The app logs only a stage and error code. Do not post raw logs, tokens or household data.

| Message | Next step |
|---|---|
| `authorize` error | Member not yet added; otherwise check callback and logout URLs, domain, audience, application type and scopes |
| `secure_store` error | Check device secure storage and screen lock |
| "Native session rejected" | Sign in again; if it repeats, check the session claim, the linked login and the session record |
| "Home server access denied" | Check `Gateway:Users`, `MobileClientIds`, audience, scopes and grants |
| "request limit was reached" | Wait a minute |
| "unexpected response" | Update app and Gateway together |
| Network message | Check the connection, public origin and host |
