# Web app

The Gateway serves the web app at `Gateway:PublicUrl`. Design and security decisions are in [sign-in](adr/0005-oidc-sign-in.md) and [access](adr/0006-access-is-per-person.md).

## Owner setup (once)

Until these are done the app says web sign-in is not set up.

1. In Auth0, create a **Regular Web Application** (not the mobile app's). Callback URL `https://<host>/web/signin-callback`, logout URL `https://<host>/`, grant type Authorization Code, client secret (Post), ID tokens signed RS256.
2. Enable only the Google connection, so there is no password sign-in or self-service sign-up. The Gateway refuses other sign-in methods.
3. Before adding a member, confirm 2-step verification or a passkey is on for their Google account. Neither Auth0 nor the Gateway checks this.
4. Allow the application the Gateway API with `guardianeye:read` and `guardianeye:write`, and apply any allow-list Action to it.
5. Store the client secret in the Gateway's Secrets Manager project, then:

```powershell
dotnet user-secrets set "Gateway:Web:ClientId" "<client id>" --project Sailfold.Gateway
dotnet user-secrets set "Gateway:Web:ClientSecretSecretId" "<secret id>" --project Sailfold.Gateway
.\scripts\republish-all.ps1
```

Add members with [`add-household-member.ps1`](configuration.md#add-a-household-member). Signing out of Sailfold does not sign out of Google, so do both on a shared computer.

| Setting | Default | Meaning |
|---|---|---|
| `Gateway:Web:ClientId` | none | Web application client ID |
| `Gateway:Web:ClientSecretSecretId` | none | Secrets Manager ID of its secret |
| `Gateway:Web:IdleMinutes` | 30 | Sign out after this long idle |
| `Gateway:Web:AbsoluteHours` | 8 | Sign out this long after sign-in |
| `Gateway:Web:StaticRoot` | `webapp` beside the Gateway | Built app folder |

## Links from your assistant

Bank, patient portal, mailbox and credit report links open a Gateway page that says whose records the result is saved to. Only the member who asked can go on, in a browser signed in here as themself; open the sign-in first if the page asks, then press the button again. The reason is in [the decision record](adr/0026-finish-sign-in-links-in-the-requesters-web-session.md). Without web sign-in set up, these links cannot be finished.

## What is in it

- Home shows your open reminders and account balances. Household shows whose Health and Finance records you can read, and pet care. One card per view can be pinned in that browser.
- Ask offers curated questions that each call one read tool. With [local chat](configuration.md#local-chat) set up it also takes free text. Nothing you ask is saved.
- Activity shows reminders, access history for every area (yours and your children's), approval history, active Health shares, [browser notifications](notifications.md#browser-notifications) and reminder checks. Stopping a share shows its exact effect and waits for Approve or Deny; an approval lasts 5 minutes and only the sign-in that prepared it can use it. AI connectors cannot see reminder checks.
- The Pets Lens lists what is due today or overdue, then a card for each pet in order of urgency. A pet’s page lists its care, with a switcher to the other pets. A member with write access can mark a reminder done after confirming; nothing in Sailfold reopens it.
- A pet's page shows its photos and videos, and a member with write access can add, caption and remove them. Photos (JPEG, PNG, WebP, HEIC) up to 50 MB and videos (MP4, MOV, 3GP, WebM) up to 500 MB are copied into encrypted storage; the Gateway needs the [document key](document-encryption.md) and `Sailfold:Attachments:Root`. Some browsers cannot show HEIC or play HEVC or MOV; download those. An interrupted upload restarts, and retrying never adds a second copy.
- A person or pet has at most one profile photo. A pet's is shared by the household; a person's is visible to them, their guardians and people they share with. Both apps show and change a person's photo under Household; a person who only shared with you is shown without change controls. MCP can list, view and remove one.
- `/dashboard/recordings` plays call recordings you may access, with no upload, delete, share or transcript. Every request rechecks access and is logged. Audio already downloaded cannot be taken back after a share is revoked.
- Lenses has a page each for Health, Finance and Pets, limited to what your login offers, and says what that Lens does only elsewhere.
- Health shows one person at a time, with a switcher when your login can see more than one. The chosen name is not put in the address.
- Finance connects a bank (and reconnects or disconnects one) and imports a credit report, for your own account. Health connects a patient portal, and disconnects one of your own or your child's after showing what that does. Each sign-in or upload finishes on a separate page opened from a one-use link.
- Services, in the header, opens the household's other apps. Its settings page (`/dashboard/services`) adds, edits, orders and disables them, and sets up [events from those apps](webhooks.md), which Activity lists under "From your apps".

## Browsers, screen sizes and accessibility

The app is built for current Chrome, Edge, Firefox and Safari, on a computer, tablet or phone. It needs JavaScript and nothing installed; the Android app is not required. Older browsers without the popover attribute cannot open the account or Services menu.

| Window width | Layout |
|---|---|
| Up to 600 px | Menu fixed at the bottom; tables stack into blocks |
| 601 to 1100 px | Menu on its own row under the lockup and account |
| Wider | One top bar; Ask, Activity, Lenses and Recordings use side-by-side columns where they fit |

The target is WCAG 2.2 AA: a skip link, landmarks and headings, visible focus that the fixed menu and player do not cover, focus moved to the page after navigation (including Back and Forward), reflow at 320 px (400% zoom), light and dark themes, forced-colors support and no motion when the device asks for less. The automated checks do not replace a screen reader or a real phone, so those are still manual.

There are no app keyboard shortcuts and no drag and drop: every control is a standard link, button or field, so the browser's and screen reader's own keys work. Photos are added with the file chooser.

Screens say when they are loading, empty, refused, failed (with Try again) or offline, and an ended session returns to sign-in. The app keeps no offline copy.

Differences from the Android app, beyond [what each app offers](capability-matrix.md):

- The browser keeps only a pinned card and a notification subscription, and there is no biometric lock. Sign out on a shared computer.
- Notifications use [browser notifications](notifications.md#browser-notifications).
- The menu moves to the top on wider windows, and lists become tables.

## Admin database explorer

A read-only view of the stored database for named administrators, at `/dashboard/admin` on a second, tailnet-only address. It is off until set up. An administrator can read every member's records, so tell them first. Reads appear in each member's access log. It takes no SQL, writes nothing, hides secret columns and redacts credential-looking text, though a credential typed into a note could still show. A hosted service would never include it.

1. Set the address and administrators (the `Subject` from `Gateway:Users`):

```powershell
dotnet user-secrets set "Gateway:Admin:ListenUrl" "http://127.0.0.1:5181" --project Sailfold.Gateway
dotnet user-secrets set "Gateway:Admin:PublicUrl" "https://<host>:8443" --project Sailfold.Gateway
dotnet user-secrets set "Gateway:Admin:Users:0" "<issuer>|google-oauth2|<id>" --project Sailfold.Gateway
.\scripts\republish-all.ps1
```

2. Serve it to the tailnet only. Use `serve`, never `funnel`:

```powershell
tailscale serve --bg --https=8443 5181
.\scripts\check-admin-funnel.ps1 -AdminPort 5181
```

3. Sign in on the public site, then open `https://<host>:8443/dashboard/admin`.

## When something fails

| What you see | Cause and next step |
|---|---|
| Brand landing page at `/` | Published without a web build; rerun the installer and read its build step |
| "Web sign-in is not set up" | A setting is missing or the secret unreadable; the Gateway log says which |
| "accepts only Google sign-in" | Turn off the other connections |
| "not allowed to use this Sailfold" | Not in `Gateway:Users`, or lacks `guardianeye:read` |
| Activity is empty of care activity | The sign-in is linked to no person; run `add-household-member.ps1` |
| "Sign-in did not finish" | Check callback URL, client secret and API audience |
| 404 on admin pages | You are on the public address; use port 8443 |
| "This recording could not be played" | Access or sign-in ended, or a storage or encryption fault in the log |
| "rate limit" | 120 audio requests a minute per member; wait and retry |

## Develop

```powershell
npm --prefix web ci
npm --prefix web test
npm --prefix web run build
```

`npm test` includes `test/layout.test.ts`, which measures layout, keyboard focus and the axe accessibility rules in an installed Edge or Chrome against a made-up household. It is skipped, and says so, without one; set `CHROME_PATH` to point at another Chromium browser.

The app imports the Gateway client from [packages/shared](../packages/shared/README.md), so keep the whole repository when building. A Gateway build copies `web/dist`. For local sign-in, a Development run may set `Gateway:Web:ClientSecret`, and `Gateway:PublicUrl` must match the browser address and be registered as a callback.

Design follows the [web design system](design/web-design-system.md), which is being built, and the [Sailfold brand guide](brand/sailfold/STYLE-GUIDE.md). Colors are in `web/src/design/tokens.css`; build screens from `web/src/components.tsx` inside `web/src/Shell.tsx`. The signed-out page is public: keep household data off it and get the owner's approval before changing its wording.
