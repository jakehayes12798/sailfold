# Discovery Inbox & Notifications

- Status: Proposed specification for Milestone 10
- Last updated: 2026-12-26
- Vocabulary: [CONTEXT.md](../../CONTEXT.md)
- Architecture decision: [ADR-0022 — Canonical discoveries and recipient-specific inbox entries](../adr/0022-canonical-discoveries-and-recipient-inbox-entries.md)

## 1. Purpose

Provide one cross-Lens place where each person can review meaningful findings GuardianEye discovers on their behalf, understand why each finding appeared, and take an appropriate action.

A Discovery may call for a decision or action, or it may simply be useful information. The Inbox must distinguish those cases without forcing every event or analytical insight into the Discovery model.

The platform owns the shared Discovery workflow and experience. Each Lens remains responsible for deciding what is meaningful in its domain, supplying domain evidence, determining domain-specific resolution, and offering domain-specific actions.

## 2. Goals

- Publish actionable and informational Discoveries from any participating Lens into one consistent experience.
- Deduplicate multiple observations of the same underlying finding while preserving all supporting evidence and provenance.
- Give each authorized recipient an independent Inbox entry and personal review state.
- Allow the underlying Discovery to be resolved once, with that resolution visible to every recipient.
- Enforce person, household, domain, record, and grant authorization before retrieval, correlation, model context, action, and notification.
- Explain why a Discovery exists and let the user inspect its authorized supporting evidence.
- Let users configure notification behavior, channels, opt-outs, urgency rules, and rate limits independently for each Discovery category.
- Integrate with existing event, activity, and notification foundations rather than creating parallel infrastructure.

## 3. Non-goals

- Replacing the Event and Intelligence Engine, its event/observation contracts, correlation pipeline, or derived-insight models (#235).
- Replacing the Activity Center, device registry, push providers, or generic delivery worker (#255).
- Turning every event, reminder, or analytical insight into a Discovery.
- Defining every Lens's domain schema, provider integration, or business rules.
- Making consequential external changes automatically. Existing prepare/confirm and action authorization rules continue to apply.
- Creating a universal cross-domain record model or copying source payloads into a central Discovery store.
- Guaranteeing delivery when a user disables a channel, opts out, or the operating system/provider prevents delivery.

## 4. Domain model and ownership

### 4.1 Discovery

A Discovery is a canonical, user-reviewable finding about a newly observed item, change, or opportunity that is meaningfully relevant to awareness, review, or decision-making.

A Discovery has:
- A stable identity within its originating domain and semantic scope.
- An originating Lens and a Lens-defined category.
- A concise, user-safe summary and a classification indicating whether it is actionable or informational.
- A canonical lifecycle independent of any recipient's Inbox state.
- One or more evidence references and an explainable rationale.
- A revision/version so material changes can update the existing finding rather than create duplicates.
- A domain-owned resolution/expiration policy.

A Discovery is not merely an event or insight. A Lens publishes a Discovery only when the finding merits a person's attention or awareness.

### 4.2 Discovery Evidence

Evidence is a source-linked observation or artifact supporting a Discovery. Evidence should retain references and metadata needed to explain the finding, including source identity, source record/reference, observation or effective time, retrieval/recording time, confidence or verification state, and the applicable rule or rationale.

Evidence is not a second copy of the source record. Source content remains owned by its originating Lens/provider and is retrieved only after authorization. A Discovery may have evidence from multiple sources. If observations conflict, preserve the conflict and explain uncertainty; do not silently choose one or add conflicting values together.

### 4.3 Discovery Inbox Entry

A Discovery Inbox Entry is the recipient-specific representation of a canonical Discovery. Each eligible recipient has their own entry, even when the underlying source and Discovery are shared.

The entry tracks only that recipient's personal interaction state, such as whether it has been seen, snoozed, dismissed, or cleared. It does not own or duplicate the Discovery's evidence, category, or shared resolution.

### 4.4 Lens and platform responsibilities

**Each Lens owns:**
- Deciding which domain findings qualify as Discoveries.
- Stable domain identity/correlation keys and the meaning of a Discovery category.
- Domain-specific evidence references and explanation/rationale.
- Recipient eligibility policy, based on the data subject, source, permissions, grants, and domain rules.
- Domain-specific actions and the conditions under which the underlying finding is reliably resolved or expired.
- Any source-specific retention requirements.

**The shared platform owns:**
- The canonical Discovery registry/workflow and Lens publication contract.
- Cross-source evidence association and deterministic deduplication coordination.
- Recipient-specific Inbox Entries and personal review state.
- The unified Inbox experience, common actions, history, and filtering.
- Notification policy evaluation, user preferences, and routing through existing delivery infrastructure.
- Shared resolution propagation and permission-aware read/action/delivery enforcement.

## 5. Discovery publication, identity, and updates

### 5.1 Publication

A Lens publishes a Discovery when it has a meaningful finding, not for every underlying event. Publication must include enough domain metadata for the platform to identify the category, determine recipients, display a safe summary, explain the finding, and link back to the authorized domain detail.

The publication contract must be versioned and idempotent. Replaying the same source observation must not create a second Discovery or duplicate evidence.

### 5.2 Identity and deduplication

- The originating Lens supplies a stable semantic identity for the underlying finding, scoped to the relevant household/person/domain context.
- Repeated observations of the same real-world finding update the canonical Discovery and attach or revise evidence; they do not create separate Inbox items.
- For example, a subscription receipt from Gmail and a matching recurring transaction from Finance can support one subscription Discovery.
- Related findings that represent different underlying facts remain separate Discoveries.
- Do not merge solely because descriptions, amounts, merchants, or generated summaries look similar. Fuzzy similarity may suggest a candidate relationship for review, but must not silently merge canonical identities.
- Preserve source provenance for every attached observation. If two sources disagree, retain both observations and make the disagreement visible where relevant.

- If a resolved or expired finding occurs again, the Lens publishes a new Discovery linked to the earlier one. It does not reopen the earlier one, and earlier dismissals do not apply to it. Each Lens defines what makes a new occurrence for each category; replaying an observation already seen is still a no-op.

### 5.3 Revisions and corrections

Material changes to the finding or its evidence create a new Discovery revision while preserving stable identity and history. Reprocessing unchanged observations is a no-op. Corrections, source withdrawals, or revoked evidence access must update or invalidate dependent Discovery explanations and any derived summaries. Do not leave stale claims presented as current.

## 6. Lifecycle

### 6.1 Canonical Discovery lifecycle

The canonical Discovery lifecycle is separate from recipient interaction state.

- **Active:** The underlying finding remains relevant and may be presented to eligible recipients.
- **Resolved:** A person allowed to resolve it (below) has handled the underlying finding, or the Lens can reliably verify that it is no longer outstanding.
- **Expired:** The Lens's domain policy determines that the finding is no longer current or actionable, without asserting that it was handled.

A Lens may resolve a Discovery automatically only when it can reliably verify the underlying condition has been handled or no longer exists. Otherwise resolution requires an explicit action by the owner of the data the Discovery is about, or by that person's guardian. Other recipients, including anyone who sees it through a read grant or share, cannot resolve it; they can only change their own Inbox Entry. A Discovery about a pet or the household as a whole has no single owner, so any adult who already has access to that data can resolve it. A child is never allowed to resolve a Discovery, including one about their own data; only their guardian or a reliably verified Lens condition can. A child with their own sign-in can still receive Discoveries and change their own Inbox Entry where the Lens's recipient policy allows. A correction or withdrawal may also invalidate a Discovery; the Lens must communicate whether it is resolved, expired, or otherwise no longer valid rather than silently deleting it.

Resolving or expiring the canonical Discovery updates every recipient's view. It does not silently clear their personal Inbox Entries.

### 6.2 Recipient-specific Inbox state

Each recipient's entry independently supports:
- **New/unseen:** The recipient has not opened or reviewed the entry.
- **Seen/reviewed:** The recipient has viewed or acknowledged it.
- **Snoozed:** The recipient wants to revisit it later. Snoozing affects only that recipient's entry and notification delivery for that entry.
- **Dismissed:** The recipient does not want this Discovery in their active Inbox. Dismissal is personal and does not resolve the underlying finding or dismiss it for anyone else.
- **Cleared:** The recipient removes the entry from their active Inbox/history view according to the product's retention behavior. Clearing is personal and does not resolve the Discovery.

The platform must distinguish personal dismissal from shared resolution. A dismissed entry returns, and may notify again, only when a later revision escalates the finding: its urgency rises, or an informational finding becomes actionable. Other revisions update the entry where it is, without returning it or notifying. Returning reuses the same entry and never creates a duplicate.

### 6.3 Shared resolution

When a Discovery is resolved, all recipient entries show that the underlying finding has been handled. Each recipient retains their own entry and may clear it independently. Dismissing or snoozing one entry never changes another recipient's state.

## 7. Recipients, sharing, and authorization

### 7.1 Recipient selection

A shared source does not automatically make every person who can access that source an eligible recipient for every Discovery.

The originating Lens determines eligible recipients using the actual data subject, source visibility, domain permissions, active grants, and relevant household rules. The platform creates one recipient-specific Inbox Entry for each eligible person.

Recipient selection is evaluated when the Discovery is published and re-evaluated when the recipient reads, opens evidence, invokes an action, or receives a notification. A recipient must never gain access to a Discovery merely because another household member can see it.

When someone newly becomes eligible, for example through a new grant, active Discoveries appear in their Inbox without notifications. Later changes to them notify normally under that person's preferences.

### 7.2 Authorization checks

Authorization must occur before:
- A source observation or evidence is retrieved for Discovery correlation.
- A Discovery or evidence is included in an assistant/model context.
- A summary, preview, or notification payload is generated.
- A user opens Discovery detail or follows an evidence link.
- A common or Lens-specific action is offered or executed.
- A cached or historical representation is returned.

The UI is not an authorization boundary. All read and write paths must enforce the current caller identity and grants at the trusted server/node boundary.

### 7.3 Revoked or changed access

When a grant is revoked, expires, or otherwise changes:
- Re-check the recipient's access immediately on subsequent reads, evidence access, actions, and deliveries.
- Hide evidence/details the recipient may no longer access.
- If even the existence or category of the Discovery is sensitive, hide the Discovery and its Inbox Entry from that recipient.
- Preserve only personal review history that the applicable domain/privacy policy permits retaining without revealing restricted information.
- Do not treat an old Inbox Entry, notification, cached response, or previously generated summary as continuing authorization.

A Discovery may draw on evidence that not every recipient may see. Each recipient's summary, explanation, preview and notification are built only from evidence that recipient is authorized to see. A recipient who may see none of the evidence does not see the Discovery.

### 7.4 Shared-source example

A shared mailbox may produce a Discovery visible to two household members if both are independently eligible under the Lens's policy and grants. Each receives a separate Inbox Entry. One member's dismissal or snooze affects only that member. A verified resolution is shared and visible to both.

## 8. Evidence, explanations, and user trust

Every Discovery must explain:
- What GuardianEye noticed.
- Why it believes the finding is relevant.
- Which Lens/category produced it.
- When it was observed and how current the information is.
- Which authorized evidence supports it.
- Whether the conclusion is deterministic, verified, inferred, or uncertain.

The user should be able to inspect the supporting evidence and navigate to the originating Lens record when authorized. Where multiple sources support one Discovery, show the source contributions without implying that each source represents a separate underlying finding.

The platform must preserve source references, timestamps, confidence/verification state, and the rule or rationale used. It must not expose internal source keys, credentials, secrets, or unnecessary source payload text. AI-generated explanations are derived descriptions, not canonical evidence.

## 9. Notification policy and preferences

### 9.1 Three delivery behaviors

Every Discovery category declares a sensible recommended default behavior. The platform evaluates the recipient's saved preferences to determine actual delivery.

- **Passive:** The Discovery appears in the Inbox but does not actively notify the recipient.
- **Proactive:** The platform actively notifies the recipient through their configured delivery routes.
- **Urgent:** The platform uses the recipient's configured urgent-notification behavior and routes for a finding that meets the category's urgency criteria.

These are delivery behaviors, not canonical Discovery lifecycle states. A Discovery can remain active whether it is passive, proactive, or urgent.

Urgent does not mean guaranteed immediate delivery. Provider availability, device permissions, user settings, and network conditions still apply.

### 9.2 Per-category user preferences

Users must be able to configure preferences in GuardianEye itself, without needing an assistant or MCP client. Preferences are per user, not household-wide, and independently configurable for each Lens-defined Discovery category.

For each category, the settings experience should support:
- Delivery behavior: passive, proactive, or urgent.
- Independent opt-out of actionable and informational Discovery notifications where applicable.
- Enabled delivery routes/channels (for example, app push and email when supported).
- Urgency criteria/thresholds where the category supports them.
- Rate limits and grouping/digest behavior.
- Quiet hours or other delivery windows where supported.
- Whether urgent alerts in this category may break quiet hours. This is off until the user opts in, and setup offers it clearly. Without the opt-in, urgent alerts wait for quiet hours to end.

The UI should expose controls in plain language, explain the effect of each choice, and preselect sensible defaults. Lenses provide category descriptions, supported capabilities, and recommended defaults; the platform presents and persists the user's overrides. Adding a new category must not silently override existing user preferences.

The user's preference for a category affects only their own delivery and Inbox behavior. It does not change another recipient's settings or the underlying Discovery.

### 9.3 User control and opt-outs

An explicit user opt-out is authoritative, including for urgent notifications. GuardianEye may recommend enabling an important alert and explain the consequences of disabling it, but it must never silently override the user's choice.

An OS-level permission denial, unavailable provider, or disabled route must be represented accurately in settings. GuardianEye must not imply that a channel is active when the platform cannot deliver through it.

### 9.4 Delivery safety

- Evaluate category behavior, recipient eligibility, user preferences, channel state, quiet hours, and rate limits before creating a notification payload.
- Re-check authorization at send time and when the user opens the destination.
- Use existing notification transport, idempotency, retry, and failure handling from #235/#255.
- A notification should contain only the minimum safe text and a path/reference to GuardianEye. Sensitive financial, health, household, or source content must not appear in lock-screen previews unless a separate explicit and authorized policy permits it.
- Delivery attempts must be idempotent for a given recipient, Discovery revision, and route. A changed revision may be eligible for a new notification according to preferences and rate limits, except for a dismissed entry, which follows the escalation rule in 6.2.
- A transient provider failure must not consume the delivery opportunity permanently; retry behavior belongs to the shared delivery infrastructure.
- Rate limits and grouping are evaluated per recipient and per category, with any global safety cap applied in addition.
- Urgent alerts skip category rate limits but still obey the global safety cap. An urgent alert over the cap is delayed, never dropped.

## 10. Inbox experience and actions

### 10.1 Unified experience

The Discovery Inbox is a cross-Lens experience integrated with the existing Activity Center rather than a competing event feed or second notification center.

It must distinguish:
- Actionable findings that need review or may warrant an action.
- Informational findings that are useful to know but do not require action.
- Canonical status (active, resolved, expired) from personal Inbox state (new, seen, snoozed, dismissed, cleared).

Users should be able to filter by Lens/category, actionable versus informational, canonical status, and personal state. The experience should make source freshness and the reason for surfacing a Discovery understandable.

### 10.2 Common platform actions

The platform provides consistent actions where applicable:
- Mark as seen/reviewed.
- Snooze.
- Dismiss from the current recipient's Inbox.
- Clear/archive the recipient's entry.
- Open the Discovery's authorized details and evidence.

These actions modify only the recipient's Inbox Entry unless explicitly stated otherwise.

### 10.3 Lens-specific actions

The originating Lens provides domain-specific actions, such as confirming ownership of a discovered account, assigning it to a Wallet, marking a transaction as recognized, or reviewing a subscription. The platform renders these actions through a consistent extension point but does not invent their domain semantics.

Actions that create consequential external side effects must use the existing prepare/confirm policy (including #217). A Discovery by itself is not authorization to perform an action.

## 11. Retention and history

- Active Discoveries remain available while their domain lifecycle says they are relevant.
- Dismissed entries remain in personal history according to user/domain retention rules and can be reviewed where permitted.
- Resolved Discoveries remain in history with the resolution time, source, and resolution explanation.
- Expired Discoveries retain enough history to explain why they are no longer active.
- Recipient-specific review history remains independent, subject to privacy, deletion, and audit rules.
- Evidence follows the originating source's retention and authorization rules. A Discovery reference does not authorize indefinite retention or copying of source content.
- Retention, deletion, and revocation must avoid leaving sensitive payloads in notification logs, caches, search indexes, or derived summaries after the user loses access or the source is deleted.

## 12. Integration boundaries

### #235 — Event and Intelligence Engine

Reuse:
- Versioned event/observation contracts and stable event identity/revisions.
- Provenance, evidence references, confidence, and authorization semantics.
- Cross-Lens ingestion, replay, correlation, and correction propagation.
- Authorized read surfaces and generic notification delivery primitives.

Do not:
- Add a second event bus or intelligence engine.
- Make the event/insight lifecycle double as Discovery lifecycle or personal Inbox state.
- Turn every event or insight into a Discovery.

### #255 — Activity Center and mobile push

Reuse:
- Existing Activity Center presentation, device enrollment, provider integration, push delivery, delivery ledger, retries, and deep-link safety where they fit.
- Existing OS permission education and recovery patterns.

Extend only where Discovery requirements are not represented, including Discovery-specific presentation, recipient entries, category preferences, notification behavior, and Lens action affordances. Do not create a second device registry, push dispatcher, or generic notification transport.

### Lens integrations

Finance, Bills, Crypto, Health, and other Lenses publish Discoveries through the same platform contract. Each Lens owns its domain category definitions, stable identity, recipient eligibility, evidence references, actions, and resolution semantics. Initial adoption should demonstrate at least two materially different Lenses and should not require all Lenses to migrate at once.

## 13. Security, privacy, and operational requirements

- Enforce least privilege and household/person isolation across all Discovery and Inbox queries.
- Authorization must precede evidence retrieval, correlation, assistant context construction, notification generation, and actions.
- Do not infer sensitive traits or create hidden profiles from Discovery history.
- Never log secrets, sensitive source payloads, or private notification content.
- Make publication, recipient creation, resolution, and delivery idempotent and safe to retry.
- Record sufficient audit metadata to explain who published/resolved a Discovery, which recipient entries were created, and which actions/deliveries occurred, without retaining unnecessary sensitive content.
- Handle partial Lens outages and stale evidence explicitly; unavailable data must not be represented as proof that a finding has disappeared.
- A provider outage must not erase a Discovery or its history.
- Corrected or withdrawn source data must invalidate or revise dependent Discovery content and summaries.

## 14. Verification and acceptance criteria

The feature is complete when all applicable criteria are demonstrated:

- [ ] A versioned Lens-to-platform publication contract exists and at least two Lenses can publish Discoveries.
- [ ] Actionable and informational Discoveries are both supported and visibly distinguishable.
- [ ] Replaying the same observation is idempotent.
- [ ] A recurrence after resolution or expiry produces a new Discovery linked to the earlier one.
- [ ] Two observations of the same underlying finding produce one canonical Discovery with multiple evidence references.
- [ ] Related but distinct findings remain separate; fuzzy text similarity alone never silently merges them.
- [ ] Evidence, provenance, freshness, confidence/verification state, and rationale are inspectable by an authorized recipient.
- [ ] A canonical Discovery can be resolved automatically only under a reliable Lens-defined condition, or explicitly by the data owner or their guardian, or, for pet and household findings, by an adult with access to that data; tests show others are refused.
- [ ] Dismissal, snoozing, and clearing affect only the relevant recipient's Inbox Entry.
- [ ] A dismissed entry returns only when urgency rises or an informational finding becomes actionable.
- [ ] Urgent alerts are not held back by category rate limits, and one over the global cap is delayed rather than dropped.
- [ ] A child cannot resolve any Discovery, including one about themselves; their guardian can.
- [ ] A shared resolution is reflected in all eligible recipients' entries without clearing their personal entries.
- [ ] A recipient who may see only some of a Discovery's evidence gets a summary, explanation and notification that reveal nothing from the rest; one who may see none does not see the Discovery.
- [ ] Shared-source recipient selection respects subject, source visibility, grants, and Lens policy.
- [ ] A newly eligible recipient gets entries for active Discoveries without any notification for them; later changes notify normally.
- [ ] Revoking a grant removes access to restricted details/evidence and hides the Discovery itself when its existence is sensitive.
- [ ] Authorization is tested before retrieval, correlation, model context, reads, actions, and notification payload generation/delivery.
- [ ] Per-category settings support passive/proactive/urgent behavior, actionable/informational opt-outs, supported routes, urgency controls, and rate limits with sensible defaults.
- [ ] Explicit user opt-outs are respected even for urgent notifications.
- [ ] Urgent alerts break quiet hours only where the user has opted in for that category.
- [ ] Notification retries and duplicate suppression reuse existing delivery infrastructure and are scoped per recipient/revision/route.
- [ ] Notifications do not leak sensitive content and deep links re-check authorization.
- [ ] Common Inbox actions and Lens-specific actions are both supported; consequential actions use prepare/confirm.
- [ ] Dismissed, resolved, and expired history follows documented retention and deletion behavior.
- [ ] Corrections, source withdrawal, and changed permissions update or invalidate stale Discovery explanations.
- [ ] Tests cover idempotency, cross-account isolation, grant revocation, shared-source recipients, shared resolution, notification preferences, delivery failures, and partial-source failures.
- [ ] The implementation reuses #235 and #255 foundations and introduces no parallel event bus, Activity Center, device registry, or push dispatcher.

## 15. Delivery approach

This specification defines the target behavior, not a mandate to implement everything in one change. Break implementation into independently verifiable slices after the spec is accepted. A sensible order is:

1. Discovery publication contract and canonical identity/evidence model.
2. Recipient eligibility and recipient-specific Inbox Entries, including shared resolution and personal review state.
3. Unified Activity Center Discovery experience and common/Lens action extension points.
4. Per-category preference model and settings UI.
5. Passive/proactive/urgent policy evaluation integrated with existing delivery infrastructure.
6. Retention, correction/revocation propagation, observability, and cross-Lens adoption.

The delivery plan must identify real prerequisites and preserve the boundaries with #235 and #255. Do not create implementation tickets until the requester approves the proposed breakdown and metadata under the repository's Issue intake process.
