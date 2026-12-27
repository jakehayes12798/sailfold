# Mailboxes are read through the gateway, read-only, using Google's Gmail MCP server

- Status: Accepted

## Context

Households want to search Gmail from an assistant. Connecting the assistant directly to Google would skip GuardianEye's access rules and audit, and would offer send and trash tools.

## Decision

- The gateway owns the Google sign-in and refresh tokens, kept in the secrets manager, and calls Google's Gmail MCP server itself.
- It requests only `gmail.readonly` and exposes only search and read. Each call names a mailbox.
- A personal mailbox is visible only to its owner; guardianship and access grants do not apply. A shared mailbox is visible to every adult (a person with no active guardian).
- No address or message content is stored.
- All Google calls are kept in the Mail Lens.

## Consequences

- A connection link is a bearer value for ten minutes. The gateway shows who will get access before going to Google but cannot prove who opened the link.
- Google's tools and limits can change.
- Revoking access at Google ends every GuardianEye connection to that account.
