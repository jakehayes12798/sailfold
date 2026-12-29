# Gmail app verification: requirements, cost and options

- Status: Decided 2026-12-29: option B, publish to production unverified. The eight-day test has not been run. Nothing is submitted or paid for.
- Sources checked: 2026-12-27. Google's terms change; check them again before acting.
- Issue: #91. This is a research summary, not legal advice.

## What applies to Sailfold

Sailfold requests only `gmail.readonly` and each household uses its own Google Cloud project ([Connect Google mailboxes](../configuration.md#connect-google-mailboxes), [ADR 0019](../adr/0019-mailboxes-through-the-gateway.md)). So verification, if needed, is a question for each household's project.

- `gmail.readonly` is a [restricted scope](https://developers.google.com/workspace/gmail/api/auth/scopes).
- A project in Testing status issues grants and refresh tokens that [expire after seven days](https://support.google.com/cloud/answer/15549945), with at most 100 test users.
- Google says verification is [not needed](https://support.google.com/cloud/answer/13464323) when the app is used by only you, or by a few users all known personally to you.
- An unverified app that requests a restricted scope shows a warning screen and is [capped at 100 new users in total](https://support.google.com/cloud/answer/15549945). The cap cannot be reset.
- The seven-day rule is written only for Testing. Publishing to production without verification therefore appears to remove it. This is an inference, not something Google states, and it has not been tried.
- A refresh token can still stop working for [other reasons](https://developers.google.com/identity/protocols/oauth2), including revocation, six months without use, and a password change on an account that granted Gmail scopes.

## What verification involves

For restricted scopes, Google's [verification page](https://developers.google.com/identity/protocols/oauth2/production-readiness/restricted-scope-verification) asks for:

- A public home page and a privacy policy on a domain you own and have verified. The home page cannot be only a sign-in page.
- A justification for each restricted scope, including why a narrower one is not enough.
- An unlisted demo video of the consent flow and each scope in use.
- A [security assessment](https://support.google.com/cloud/answer/13465431) if restricted data is stored on or sent through a server, repeated at least every 12 months, performed by an [authorized CASA lab](https://www.appdefensealliance.org/standards/casa).

Use of the data is bound by the [Limited Use policy](https://developers.google.com/terms/api-services-user-data-policy), which restricts use to prominent user-facing features and limits transfers and human reading.

A household's `ts.net` address is very unlikely to qualify as a domain the household owns, so verifying would probably also mean buying a domain. This is an inference.

## Cost

Google's pages read for this draft state no price. The lab sets it. The assessor page that would confirm current prices (TAC Security) refused automated access, so the figures below are **third-party reports and unconfirmed**.

| Reported price | Source |
|---|---|
| TAC Security, assurance level 1: US$675 or US$855 (currency assumed); level 2: US$5,400 | [Gladis](https://gladistechnologies.com/guides/google-casa-security-assessment/), [DeepStrike](https://deepstrike.io/blog/google-casa-security-assessment-2025) |
| Secusy, assurance level 1: US$499; level 2: US$2,999 | [Secusy](https://www.secusy.ai/blog/casa-security-assessment) (the vendor's own page) |

Add the yearly reassessment, a domain, and the time to prepare the submission and fix findings.

## Options

| Option | Cost | Reconnects | Trade-off |
|---|---|---|---|
| A. Stay in Testing | None | About weekly | Works today. Tiresome, and search fails until reconnected. |
| B. Publish to production, unverified, under the few-known-users exception | None expected | Only for the other reasons above | Each member sees a warning screen once. Rests on an inference that needs a real test. |
| C. Verify with a security assessment | Lab fee every year, plus a domain | Only for the other reasons above | Large recurring effort for one household. |
| D. Drop the mailbox feature | None | None | Loses email search. |

## Unknowns

- Whether a self-hosted gateway on the household's own machine counts as a "server" for the assessment rule.
- Whether passing message text to the member's chosen AI assistant counts as a transfer under Limited Use. The fetched pages do not address it, and the separate Workspace user data policy was not read.
- Whether Google's Gmail MCP server adds requirements or costs of its own.
- Whether a Google Workspace organisation could use an Internal app instead. Not researched.
- The exact current lab prices and which assurance level Google would require.

## Decision

The owner chose option B on 2026-12-29:

- Publish the project to production without verification, reconnect one mailbox and confirm it still works on the eighth day or later. Record the result on #91.
- If the test fails, fall back to option A.
- Spend nothing on verification, an assessment or a domain without a separate decision.
- Revisit option C only if Sailfold is offered as a shared app to people the owner does not know.

Record the decision as an ADR once the test result is known.
