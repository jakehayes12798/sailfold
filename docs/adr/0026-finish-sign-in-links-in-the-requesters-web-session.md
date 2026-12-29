# A sign-in or upload link is finished in the requester's web session

- Status: Accepted
- Amends: [0014](0014-connect-health-systems-from-chat.md), where `start_health_connection` returned the portal's authorization link

## Context

`start_health_connection`, `start_plaid_link`, `start_mailbox_connection` and `start_credit_report_import` give the assistant a one-use link. What is finished through that link is saved to the records chosen when it was made, so the Gateway has to know who is finishing it.

## Decision

- Every link opens a Gateway page first. The page says whose records the result is saved to, or who may read it, before anything goes to a provider or is uploaded.
- Going on needs a web app session ([0005](0005-oidc-sign-in.md)) of the person who asked for the link. Without one nothing is stored.
- The provider's sign-in address is given only after that check. Because the session cookie is `SameSite=Strict`, the Gateway also sets a `SameSite=Lax` cookie, good for one link for ten minutes, and requires it when the provider returns.
- A patient portal connection keeps its patient. A sign-in or refresh that names a different patient changes nothing.

## Consequences

- A member who finishes links needs web sign-in set up ([web app](../web-app.md)) and signed in on that browser, including a phone's.
- A Gateway restart ends web sessions, pending links and the per-link cookies together.
- The first connection still trusts the patient chosen at the portal.
