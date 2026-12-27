# Access to records is per person, and household membership grants none

- Status: Accepted

## Context

A household has adults, children and pets. A provider login is not the same thing as the person whose records it returns, and living together does not entitle one adult to another's medical or financial data.

## Decision

- The caller, the person or pet a record is about, the household and a provider connection are separate concepts. A sign-in is linked to a person; an unlinked caller sees no personal health data.
- A caller may see a person's health or finance records only if they are that person, an active guardian of them, or hold an active grant for that domain. Access is never reversed, passed on or inferred from membership.
- Guardianship is an explicit record with a start and optional end. Guardians currently see a child's sensitive records.
- Records are `standard` or `sensitive` (by default mental health, substance use, reproductive and genetic information). A grant covers sensitive records only if it says so.
- The subject or their guardian creates a grant, and the grantee may also revoke it. Health and call recording shares are created only at the host, so text hidden in a document or web page cannot widen access through a remote assistant. Call recordings are their own access domain.
- The node enforces this on every call. Grant changes, denials and reads of someone else's data are written to append-only logs.
- Pet records are shared across the household. Other Lenses state their own [visibility rules](0021-household-lenses.md).

The one exception is the admin database explorer. It is off until set up, names its administrators explicitly (nobody by default), is read-only, takes no SQL, hides secrets, and is served only from the host or the tailnet, never through Funnel. A named administrator can read every member's records, members are told, and each read appears in their access log ([web app](../web-app.md)).

## Consequences

- Adding a person takes a member list entry and a person link.
- An administrator sign-in is worth all household records.
