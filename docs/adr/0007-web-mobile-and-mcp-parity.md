# Web, mobile and MCP clients offer the same capabilities

- Status: Accepted

## Context

Members use a web app, a phone app and AI assistants. Without a rule, a capability appears in one and is silently missing from the others.

## Decision

- Anything the mobile app can do, an MCP client can do too. A tool may be limited to GuardianEye's own apps only if it needs the phone itself, is consent an assistant must not give itself, or would only duplicate the assistant. The [tool list](../mcp-tools.md) records which.
- A new member-facing capability is planned for both web and mobile unless it is clearly tied to one platform.
- Parity is about capability. Approval may differ: the apps bind it to a signed-in session, while other clients may use a preview and confirmation code, which does not prove that a person approved.
- The phone app is Expo and React Native with strict TypeScript, Android first. It needs a development build. Credentials and SDK types stay inside native adapters. It keeps no offline copy of records.
- All clients go through the gateway, which authorizes every request.

## Consequences

- A new mobile capability ships with its MCP counterpart or states why there is none.
- Older mobile-only tools have not all been audited against this rule.
- iOS would reuse the application code but needs its own signing, sign-in registration and device collectors. Not built.
