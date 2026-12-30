# GuardianAI confirmed actions

**Status:** The owner approved the four actions below. [#142](https://github.com/jakehayes12798/sailfold/issues/142) tracks the first action, pausing the personal reminder monitor. It uses the existing proposal store and is ready for deployed verification after the [read-only web chat checks](https://github.com/jakehayes12798/sailfold/issues/141). [#324](https://github.com/jakehayes12798/sailfold/issues/324) tracks the other three actions.

## Eligible action candidates

Each action needs a typed adapter, server-side eligibility and target checks, an exact preview, and tests covering the operation and its failure paths. Approval applies to the four named actions. The [#323](https://github.com/jakehayes12798/sailfold/issues/323) tool inventory tracks a wider pool of proposed writes for separate approval.

The chat allow-list for proposals is separate from the confirmation service's existing action catalog. That catalog also holds destructive actions, such as deleting health data or disconnecting a bank, which a chat proposal must never offer.

| Candidate | Exact effect shown before approval | Rule at confirmation |
| --- | --- | --- |
| Pause my personal reminder monitor | The signed-in account and change from active to paused. Existing preferences and history stay saved. | Require the same account and the reviewed active monitor version. Reuse the existing pause action. |
| Change the state of my own goal | Goal name, current state and requested state (pause with its dates, resume, archive or restore). | Require ownership, a permitted transition and an unchanged goal state since review. |
| Update my own commitment's status | Commitment name and the reviewed status transition. | Require permission to change that exact commitment and the reviewed row version. |
| Add a title to the household's watch list | Exact title, whether it is a movie or show, the release year or that none is given, and that the list is shared so the household sees it. When a listed entry has no year and one is supplied, show that the entry's year will be filled in. | Require an eligible title, kind and year and permission to write to the shared list. An existing item yields one saved outcome; if what the confirmation would change differs from what was reviewed, apply nothing. |

Deletion, access and sharing changes, provider connections or credentials, money movement, external messages, physical device control and privileged maintenance stay in their dedicated workflows. Actions with an external side effect or a target that cannot be verified against the member's authority require a separate design decision.

## Proposal and app approval

Reuse the Gateway's [confirmed action service](../Sailfold.Gateway/ConfirmedActionTools.cs) and the signed [member session](../Sailfold.Gateway/MemberSession.cs). Keep one proposal store and one transactional receipt path.

### Proposal store changes for the remaining three actions

The [stored proposal](../Sailfold.Data/ConfirmedActionProposal.cs) holds only an action name, one `Guid` resource version and a content hash. It has nowhere to keep typed arguments such as a requested goal state, a commitment status or a watch list title, kind and year. Extending it is a schema change, made in the same store rather than in a second one, with the generated schema documents updated.

Each candidate also needs a way to record and recheck the reviewed version of its target:

- The reminder monitor already has a `Guid` version that the service compares.
- A commitment's version is PostgreSQL's row version (`uint`), which the `Guid` field does not hold.
- A goal has no version. Its state comes from its archive day and pause rows, so it needs either a new version column or a fingerprint of that state.
- A new watch list title has no record yet. Confirmation has to check the list again for the same title, kind and year.

1. A model may suggest an allow-listed action and its typed arguments. The Gateway checks the action, validates the arguments, and resolves the resource using the signed-in member. Unknown names, unsupported actions and fields outside the typed contract produce no proposal.
2. The Gateway holds the canonical operation, target and reviewed version. It returns the server-built effect and expiry to the app separately from model text. The model cannot call the proposal approval tools, and its text cannot serve as an approval.
3. The app shows the exact target, before and after values, and the effect. An explicit confirm or decline from that member goes directly to the Gateway under the app session. The approval request identifies the stored proposal and its confirmation fields. The app does not send replacement action arguments.
4. The Gateway checks the member and session binding, expiry, content binding, target version and current authority before applying a change. A concurrent identical confirmation returns the saved receipt. Declined, expired, altered and cross-member requests cannot apply the action.
5. Record the action type, proposal reference, decision and outcome for the member and operator. Keep model text and sensitive payload values out of operational logs.

## Verification before extending the catalog

- Test that the model cannot call either decision tool even while the member can use both through the app.
- Verify the first [#142](https://github.com/jakehayes12798/sailfold/issues/142) action on the deployed web app before enabling the broader catalog.
- For each approved candidate, check preparation permission, confirmation permission after access changes, stale versions, duplicate or concurrent decisions, expiry, decline and member isolation with synthetic data.
- Verify the exact preview and both decisions in browser and Android emulator tests. Verify cross-account isolation with two synthetic identities.
