# Agent instructions

## Branches

Create a branch from the latest `main` before starting new work. Work directly on `main` only when the repository owner explicitly requests it. When the work has a clear related issue, include its number in the branch name (for example, `agent/123-short-description`). Use a separate worktree when the current checkout contains another agent's work.

## Private data

This repository and its Issues and PRs are public. Never commit or publish real personal information, PII, health or financial information, credentials, or secrets in code, tests, documentation, notes, logs, screenshots, attachments, PR descriptions, issues, or comments. Use synthetic examples and redact excerpts before sharing. Inspect the staged diff and all text or files about to be posted for these data.

## Security issues

Sensitive security Issues belong in the private repository [`sailfold-security`](https://github.com/jakehayes12798/sailfold-security), never here. That covers an unfixed vulnerability, an access-control or privacy gap, an exposed secret or personal value, and anything that describes how to exploit one. During Issue intake, search both repositories. Do not copy finding details or attack steps from the private repository into anything public here: Issues, comments, PR descriptions, commit messages, code comments or test names. A public PR that fixes a private Issue describes the change neutrally, may refer to it as `sailfold-security#<number>`, and leaves the `(I #DDD)` prefix off its squash subject. If you cannot reach the private repository, report the finding to the owner directly instead of filing it here.

## Change requests

For every user-requested change, follow [Issue intake](CONTRIBUTING.md#issue-intake) to find existing coverage, split distinct deliverables, settle intent, and get approval for proposed Issues and relationships before creating them.

**Web and mobile parity.** When you propose a new Issue for a member-facing capability on the web app or the mobile app, also propose a second Issue for the other one, unless an existing Issue already covers it. Skip the second Issue when the capability is clearly tied to one platform (for example Health Connect on mobile, or a dense desktop data view on the web) or the requester asks for one platform only, and say which reason applies in the first Issue. Relate the two Issues, and add a "blocked by" link only for a real prerequisite. Both go through the same intake approval.

## Issue updates

When work on an Issue hits a roadblock, test or CI failure, external dependency, or material change in approach, add a concise comment to the Issue while the finding is current. Record the symptom, confirmed cause when known, action taken, and remaining next step; add a follow-up comment when the blocker is resolved. Keep comments useful as a future troubleshooting record, and redact personal, health, financial, credential, and secret data.

## Pull requests

When opening a pull request, assign it to the repository owner, the human who answers for the change, and never to an agent or bot account. Apply the labels that fit the work: the matching `area:*` labels and one type label such as `bug`, `enhancement` or `documentation` when it applies. When the PR relates to an Issue, start from that Issue's labels. Check the live choices with `gh label list` instead of relying on a remembered list, and do not create a new label from a PR; propose it through Issue intake. Set both when you create the PR with `gh pr create --assignee <owner> --label <label>`, or add them afterward with `gh pr edit`. `gh repo view --json owner --jq .owner.login` prints the owner. Whenever resolving a PR review finding, from a human or an AI, always reply to the finding with what was done to address it.

When squash-merging, set the commit subject to `(I #DDD) <PR title> (PR #PPP)`, where `I` and `PR` are literal letters, `DDD` is the Issue number and `PPP` is the PR number: `(I #123) Add the thing (PR #122)`. This replaces GitHub's default `<PR title> (#PPP)`, in which an Issue number and a PR number look alike. Leave out any Issue number already in the PR title. List each Issue separately when there are several (`(I #123) (I #124)`), and leave the `(I #DDD)` prefix off when there is none. With the CLI, use `gh pr merge <PPP> --squash --subject "(I #DDD) <PR title> (PR #PPP)"`.

## MCP parity

Anything the mobile app can do, an MCP client can do too. A tool may be mobile-only only if it needs the phone itself, is consent the assistant must not give itself, or would only duplicate the assistant; record which in `docs/mcp-tools.md`. See [the parity decision](docs/adr/0007-web-mobile-and-mcp-parity.md).

## Database schema changes

Name tables and columns, and add timestamps, by the [database standard](docs/standards/database.md); `DatabaseNamingTests` fails when a table or column breaks a naming or timestamp rule.

Every change to the shape of the database (a schema, table, column, key or relationship, or whether a table is append-only) updates [the schema diagram](docs/database-schema.md) and its [DBML copy](docs/database-schema.dbml) in the same PR. Both files are generated, so do not edit them by hand: set `SAILFOLD_UPDATE_SCHEMA_DOC=1`, run `DatabaseSchemaDocumentTests` against a scratch database, and commit the result. That test fails while either file is out of date.

## Diagrams

[ADR-0028](docs/adr/0028-diagrams-are-first-class-engineering-documentation.md) makes diagrams maintained documentation. When a change touches components, boundaries, data flows, sign-in or access rules, ingestion, deployment or state transitions, check [the diagram index](docs/diagrams/README.md) and update every affected diagram, and the index, in the same PR. Keep each page's Status, Purpose / scope and Source of truth accurate, and mark it Verified only with a named verification you ran and its date. Draw only what the code does, check that Mermaid parses and renders, and extend an existing diagram before adding one that repeats it. The database schema diagrams are generated; see [Database schema changes](#database-schema-changes).

## Formatting

Do not run code formatters. CI does not check formatting.

## Code quality

**Tests.** Every change that adds or alters behavior ships with tests in `Sailfold.Tests`, in the same PR. CI compiling is not evidence that the behavior works. Tests that matter most, and that a change should not skip:
- Input validation at a trust boundary (tool arguments, imported files, portal or API data): each rejection path, and that the error message names the cause and the next step.
- Idempotency and duplicates: running the same import or write twice adds nothing, and a record the household already entered by hand (different casing, units or blank fields) is not duplicated.
- Access and privacy rules: a caller sees and changes only what they may, and nothing in a message, log or test fixture leaks personal data.
- Mapping to an external standard: output is checked against the standard itself (for example, FHIR R4 validation), not only against what the code happens to emit.
- Failure and partial-failure paths: what is kept, what is rolled back, and what is reported.
- A bug fix starts with a test that fails for the bug.

Use synthetic data. Database-backed tests use `[DbFact]`; `scripts/create-test-database.ps1 -Run` runs them locally. Do not add tests for plain getters or framework behavior.

**Running tests.** You do not need to run the automated tests before opening a pull request: CI runs them. Run them locally only when it helps you build or debug. Check the pull request's CI results and fix any failure, and do not report a test as passing before it has run.

**Shared logic.** Prefer one implementation when behavior, ownership, and lifecycle are genuinely shared, and when the dependency is appropriate. Keep implementations separate when they serve different products, deployment units, trust boundaries, or independently evolving responsibilities. Do not create a shared library or service merely to eliminate superficial duplication. Explain non-obvious duplication. Within this repository, when a second caller needs the same behavior and the existing owner is an appropriate dependency, extract one shared member in the same PR rather than copying it.

**Composition roots.** Keep application entry points focused on startup order, dependency composition, middleware, and application lifetime. Put substantial feature handlers and operational command workflows in named, cohesive modules. Do not introduce a generic registration or command framework unless multiple real consumers need it. Preserve security-sensitive ordering explicitly and test it.

**Cross-repository contracts.** For a file, endpoint, or configuration value consumed across repositories, identify one owning repository and the consumers. Preserve the existing shape and semantics unless a coordinated contract change is approved. Test the contract at the consumer boundary; do not create a shared package for a small static contract.

**Obsolete paths.** Before retaining a compatibility shim or obsolete path, identify a current consumer or a documented migration requirement. If none exists, prefer removal. Before deleting a public or operational entry point, search repository callers, scripts, documentation, and known external integrations, then record any required migration.

**XML doc comments.** Every public type and member in C# gets an XML doc comment with `<summary>`, plus `<param>`, `<returns>` and `<exception>` where they help. Use the `<see cref="Foo">Foo</see>` form, not the self-closing `<see cref="Foo"/>`.

## Error messages

Make every error message detailed. It must say what failed, the specific cause (the exception message, setting, file, identifier or bad value involved), and what to do next. Never surface a generic message such as "an error occurred" or "something went wrong". Do not include secrets or personal data. When the text shown to a caller has to stay limited for safety, log the full detail where the operator can read it and point to it in the message.

## Sailfold roadmap

**Android testing goes to the emulator first.** Any Android app check that an emulator can do goes under Automatable Testing, not Human-Assisted Testing: layouts, navigation, light and dark, large text, the accessibility tree and screenshots, using synthetic data. Keep a check under Human-Assisted Testing only when it needs what an emulator cannot give (a physical sensor or real Health Connect data, the owner's own sign-in, TalkBack as it sounds and feels, or the owner's judgment), and say which in the item. Apply this when writing a new Issue, and when you find an existing item that an emulator could cover, move it and comment on the Issue.

Issues are tracked in the GitHub Project named Sailfold roadmap (Project 4). Keep its Status current as work moves through Todo, Ready, In Progress, Automatable Testing, Human-Assisted Testing, Multiple-Account Testing, and Done. See the [staged testing workflow](CONTRIBUTING.md#staged-testing) for checklist syntax.

- Each Issue lists its **Criteria to move to Ready** and its **Acceptance criteria** (the criteria to move to Done), as checklists. Check an item off when it becomes true and say what satisfied it in a comment. Move a Todo issue to Ready when every Ready criterion is met and its next action is clear enough to pick up now; for an Issue without that section, use its prerequisites and scope. Move it to In Progress when implementation starts.
- Every Issue that moves past `Ready` (In Progress, any testing stage, or Done) needs an assignee. Check for one when you move the Issue, and if it is missing, assign whoever is moving the Issue forward. For an agent, that is the person it is working for, never an agent or bot account.
- Every implementation Issue includes the three testing checklists. Give each stage observable tests or the exact checked no-tests declaration. Record sanitized evidence in issue comments, including failed attempts.
- If an issue needs post-merge verification, keep it open when opening the implementing PR. Refer to it with `Related to #<issue>`, list the verification needed, and include a post-merge handoff to move the issue to Automatable Testing. GitHub's `Fixes`, `Closes`, and `Resolves` keywords, and a closing link in the PR Development sidebar, close the issue on merge.
- When implementation is ready for validation, move the issue to Automatable Testing. Move it to Done only when every applicable test and acceptance criterion is satisfied. If a test fails, preserve its evidence, reset the affected checks, and return the issue to In Progress. Restart at Automatable Testing after the fix. If all applicable verification has already passed before merge, the normal closing link may be used.
- Whenever you move an issue to Done, check the other open roadmap issues for work that this completion unblocks. Move each newly actionable issue to Ready only after confirming all of its prerequisites are complete and its next action is clear. Leave uncertain cases in Todo and report what still blocks them.
- Keep every Issue's Status true to the work as it happens, not only at the moments listed above. When your work changes an Issue's real status (you finish its last prerequisite, deliver some or all of it, find it was already delivered, or hit a new blocker), update the Status and add a comment on the Issue saying what changed and why. Do not wait to be asked.
- Treat a newly unblocked Issue the same way, whatever unblocked it. As soon as you notice an Issue is actionable, confirm its prerequisites are complete and its next action is clear, move it to Ready, comment why, and update any text on the Issue that still names the cleared blocker. If you cannot confirm it, leave it where it is and report what you could not confirm.

If project access prevents a status update, report the issue number and the needed status change in the handoff.

Use the `gh` CLI for GitHub work.
