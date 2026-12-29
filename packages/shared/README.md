# @sailfold/shared

TypeScript used by both the mobile app and the web app: the Gateway client, response validation, Lens and domain
logic, capability metadata and design tokens. It has no runtime dependencies and imports no React, React Native,
Expo or browser-only module. Screens and platform adapters stay in each app.

| Import | Contents |
| --- | --- |
| `@sailfold/shared/client` | `GatewayClient`, the MCP transport, and the errors it raises |
| `.../validation`, `.../errors` | Response narrowing and member-readable failures |
| `.../lensViews`, `dashboard`, `petDetails`, `questions`, `history`, `query`, `routes` | What a screen asks for and how it reads the answer |
| `.../actions`, `grants`, `monitor`, `handoffs` | Prepare and confirm, shares, reminder checks, browser handoffs |
| `.../capabilities` | What each platform offers and why ([matrix](../../docs/capability-matrix.md)) |
| `.../activity`, `attention`, `privacy` | The activity feed, the "Needs you first" item and privacy text |
| `.../people`, `photos`, `services`, `webhooks` | Household people, photo rules, connected services and webhook setup |
| `.../tokens` | Light and dark palettes |

## Signing in

```ts
// Mobile: an access token sent to the configured origin, cookies omitted.
new GatewayClient({ kind: "bearer", origin, token }, send, expired, info);

// Web: the Gateway's session cookie on same-origin paths. No token reaches the page.
new GatewayClient({ kind: "cookie", headers }, (url, options) => fetch(url, options), expired, info);
```

`headers` supplies whatever the Gateway requires with the cookie, such as a CSRF token. The Gateway must answer an
expired session with `401`, not a redirect to sign-in: the client refuses redirects. Both kinds use the same
member identity, tool contracts and grants, and the Gateway authorizes every call.

## Using it

Add the package to the app's dependencies: `"link:../packages/shared"` for pnpm (mobile), `"file:../packages/shared"`
for npm (web). Both link the folder, so installing an app needs no separate install here. The package ships
TypeScript source, so the app's bundler compiles it: Metro needs [metro.config.js](../../mobile/metro.config.js);
Vite needs no extra step, and its TypeScript config needs `allowImportingTsExtensions`.

From this folder run `pnpm install --frozen-lockfile`, `pnpm check` and `pnpm test`. The type check has DOM types
only, so it fails on a React Native or Expo import, and the web app's build bundles the package for a browser.
