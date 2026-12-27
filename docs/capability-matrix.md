# Capability matrix

What the web, Android and iOS apps offer, and why they differ. Parity between web and mobile is the default; a
difference must come from a device or operating system limit, consent or approval semantics, or an
improvement that only suits one surface. Draft: each difference still needs the owner's review (issue 482).

The entries are kept by hand: no app screen reads them yet, so the tests do not show that a screen exists. iOS
"Yes" means the code is shared with Android; it has not been verified on an iOS device.

The source is [capabilities.ts](../packages/shared/src/capabilities.ts). Change it there, then copy the output of
`capabilityMatrix()` over the table below; a test fails while they differ.

| Capability | Web | Android | iOS | Why it differs |
| --- | --- | --- | --- | --- |
| Health reminders | Yes | Yes | Yes |  |
| Recent health records | Yes | Yes | Yes |  |
| Account balances | Yes | Yes | Yes |  |
| Household pet care due | Yes | Yes | Yes |  |
| Household pets | Yes | Yes | Yes |  |
| Pet profile and care | Yes | Yes | Yes |  |
| Whose health records you can see | Yes | Yes | Yes |  |
| Whose finances you can see | Yes | Yes | Yes |  |
| Review and revoke Health shares | Yes | Yes | Yes |  |
| Health access history | Yes | Yes | Yes |  |
| Ask curated questions | Yes | Yes | Yes |  |
| Ask a hosted model about one pet | No | Yes | Yes | web: The web Ask offers only the curated questions, so it adds no model cost; the Gateway offers this tool to phones only. |
| Care activity feed and notification choices | Yes | Yes | Yes |  |
| Events from your apps | Yes | Yes | Yes |  |
| Approve or deny consequential actions | Yes | Yes | Yes |  |
| Approve and pause reminder checks | Yes | Yes | Yes |  |
| Manage signed-in phones | No | Yes | Yes | web: The Gateway offers these tools only to a registered phone session. A browser session is not a registered phone. |
| Bank connections | Yes | Yes | Yes |  |
| Patient portal connections | Yes | Yes | Yes |  |
| Import a credit report | Yes | Yes | Yes |  |
| Phone push notifications | No | Yes | No | web: Browsers enroll through their own control; see Browser notifications. ios: Apple push needs signing and entitlements this build does not have. |
| Browser notifications | Yes | No | No | android: The Android app has its own push notifications. ios: On iPhone and iPad, add the web app to the Home Screen; the iOS app has no push. |
| Sync Health Connect summaries | No | Yes | No | web: Health Connect is an Android service. ios: No HealthKit collector is built. |
| Save a call recording shared from the phone | No | Yes | No | web: Recordings arrive through the Android share sheet. ios: No iOS share extension is built. |
| Play saved call recordings | Yes | Yes | No | ios: No iOS player is built. |
| Appearance and pinned Home card | Planned (#487) | Yes | Yes | web: The web app pins Home cards but has no appearance setting yet. |
| Restore the session with the device unlock | No | Yes | No | web: The web app signs in with a Gateway session cookie, not a stored phone credential. ios: The unlock restore is built for Android only. |
| Block screenshots of private screens | No | Yes | Yes | web: A browser cannot block screenshots or screen recording. |

## How a capability is exposed or refused

- `offered(platform, gateway)` returns what is built for that platform and whose tools the Gateway listed for this
  member. It only decides what a screen shows.
- `requireSupported(id, platform)` throws `UnsupportedCapabilityError`, naming the platform and the reason.
- A tool the Gateway did not list is refused by the client before any request, and the Gateway authorizes every
  call it does receive. Nothing in this file grants access or changes a grant.
- "Planned" means the difference is temporary and names the issue that removes it. "No" is deliberate.
- A web screen becomes "available" in the same change that ships it.
