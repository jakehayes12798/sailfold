# Canonical discoveries have recipient-specific inbox entries

- Status: Proposed
- Date: 2026-12-25

## Context

GuardianEye needs one canonical finding that can be discovered through multiple sources and shared with multiple eligible household members. The people who receive a finding must be able to review, snooze, or dismiss it independently. At the same time, when the underlying finding is handled, every eligible recipient should see that shared resolution.

A single row with one lifecycle cannot represent both shared truth and independent personal review state without coupling household members' behavior. Duplicating the Discovery per recipient would make shared resolution, evidence provenance, deduplication, and correction propagation difficult and could cause the same underlying finding to drift into conflicting copies.

## Decision

Represent the underlying finding as one canonical Discovery. Associate multiple source observations/evidence references with that Discovery when they support the same real-world finding. Create a separate recipient-specific Discovery Inbox Entry for each eligible recipient.

The canonical Discovery owns domain identity, category, evidence/provenance, revision, and shared lifecycle. Each Inbox Entry owns only that recipient's personal review state (new/seen, snoozed, dismissed, cleared).

Resolution of the underlying Discovery is shared and reflected in every eligible recipient's entry. Only the owner of the data it is about, that person's guardian, or the originating Lens through a reliably verified condition can resolve it. For a pet or household finding, any adult who already has access to that data can resolve it. A child cannot resolve a Discovery, including one about their own data. A resolved Discovery is never reopened: a new occurrence is a new Discovery linked to the earlier one. Snoozing, dismissal, and clearing are personal and never resolve the canonical Discovery or alter another recipient's entry. Recipient eligibility is determined by the originating Lens and current permissions/grants, not by shared-source access alone.

## Consequences

- Multiple sources can contribute evidence to one finding without duplicating the finding or adding source balances/values together.
- What a recipient reads about a Discovery is built only from evidence they may see, so recipients can see different wording for the same finding.
- Household members can independently manage their Inbox without overwriting each other's review state.
- Shared resolution has one authoritative state and is consistent across recipients.
- Authorization and revocation must be checked independently for each recipient and each evidence access/delivery.
- The model has more relationships than a single per-user Discovery copy, but avoids duplicate domain truth and makes shared-source behavior explicit.
- A permission change may hide an Inbox Entry or its evidence while retaining only the personal history permitted by the relevant privacy policy.
- The Discovery publication and Inbox-entry workflows must be idempotent and handle recipients joining/leaving eligibility over time.
