# Contributing

Sailfold is a personal project made public. Issues and pull requests are welcome, but it is built for households that run it themselves and the maintainer decides what fits.

## License of contributions

Sailfold is source-available under the [PolyForm Noncommercial License 1.0.0](LICENSE). By submitting a contribution you confirm that you have the right to submit it, you license it under the same terms, and you grant the maintainer a perpetual, worldwide, royalty-free right to use, modify, sublicense and relicense it, including commercially. If you cannot agree, do not submit it.

## Before you start

- Read [CONTEXT.md](CONTEXT.md) (terms) and the [decision records](docs/adr/README.md). A change that contradicts an accepted record needs a new one that supersedes it.
- Follow the [.NET naming standard](docs/standards/dotnet-naming-and-code-organization.md), the [database standard](docs/standards/database.md) for tables and columns, and, for JSON endpoints, the [HTTP API standard](docs/standards/http-api-guidelines.md).
- For anything beyond a small fix, open an issue first so the approach can be agreed.
- To suggest an integration, search existing Discussions and Issues (including alternate service names), then start a discussion in Integrations. Discussions are exploratory; accepted ideas become Issues.
- Report security problems privately; see [SECURITY.md](SECURITY.md).

## Keep private data out

This repository is public. Never commit secrets, connection strings, tokens, real health or financial records, or logs from a real system. Test fixtures must be synthetic. Secrets belong in Bitwarden Secrets Manager or .NET User Secrets.

## Build and test

Requires the .NET 11 SDK and, for database tests, PostgreSQL 18.

```powershell
dotnet build Sailfold.slnx
```

To run the Gateway without any outside account, see [Run it locally](docs/quickstart-local.md).

Database tests run against a scratch database named by the `SAILFOLD_TEST_DB` connection string; without it they are skipped. `scripts\create-test-database.ps1 -Run` recreates one empty and runs the tests (`-Reuse` keeps its contents). Each test class runs in its own database cloned from a migrated template, so the role needs `CREATEDB` and not `SUPERUSER`. `GatewayRoleGrantTests` also needs `CREATEROLE` and is skipped locally without it; CI runs it. Use `IClassFixture<DbFixture>` for a new database test class, and do not give it rows another class wrote. The database name must contain `test`, because the tests create synthetic records that cannot be cleaned out of a real store.

The web app (`web/`) uses `npm ci`, `npm test` and `npm run build`. The [mobile app](mobile/README.md) and [shared package](packages/shared/README.md) use pnpm.

NuGet packages are locked in each project's `packages.lock.json`, and CI restores in locked mode. After changing a package or project reference, run `dotnet restore Sailfold.slnx` and commit the lock files. The Python packages CI installs are listed with their hashes in `.github/scripts/requirements-*.txt`, and CI's pnpm comes from `.github/tools/pnpm`; keep its version equal to `packageManager`.

The repository does not register MCP servers for coding assistants. Register any you use in your own user-level settings (for Codex, `~/.codex/config.toml`).

## Code rules

Runtime async: every project compiles with `runtime-async=on`, set in `Directory.Build.props`. To opt a project out, set `<UseRuntimeAsync>false</UseRuntimeAsync>` and say why in the pull request. A project that sets `Features` must append to it (`$(Features);...`). `RuntimeAsyncTests` fails when a shipped assembly has no runtime-async method.

Tool errors: the MCP library hides every exception message except `McpException`. Run every `[McpServerTool]` body through `ToolErrors.RunAsync("tool_name", ...)` (`Sailfold.Core.Tools`). Throw `ToolException` for a failure the caller can act on, with what failed, the cause and the next step, and no secret or personal data. Register `ToolArgumentErrors.Filter` on any new MCP server. Tests fail otherwise.

Formatting: CI does not check it, and agents do not run formatters. The pinned CSharpier tool is available by hand (`dotnet tool restore`, `dotnet csharpier format .`).

## Pull requests

- Branch from `main`; keep a pull request to one logical change.
- Add or update tests with the change. Database behavior needs a test against real PostgreSQL.
- Do not edit [CHANGELOG.md](CHANGELOG.md). Release notes are generated from pull request titles.
- Update the docs that describe what you changed.
- Pin every GitHub Action to a full commit SHA with the version in a trailing comment.
- Line endings are LF. Pull requests are squash merged, so write the title as the commit message you want.

## Issue intake

Use this when someone requests a change. The outcome is an existing Issue or an approved set of Issues with clear scope, relationships and roadmap placement.

1. Search open and closed Issues and roadmap items, including alternate terms and related work. Reuse an Issue that covers the request; propose a scope correction instead of a duplicate.
2. Check the code, docs, decisions and dependencies yourself. Ask the requester only about intent and trade-offs evidence cannot settle, recommending an answer for each.
3. Split a broad request when parts have distinct outcomes, prerequisites or verification. Use a parent Issue with sub-issues for one larger outcome. A parent link groups work; only a native "blocked by" link marks a prerequisite.
4. Draft every proposed Issue in chat first, using the [implementation template](.github/ISSUE_TEMPLATE/implementation.md): a concrete title, why, scope, criteria to move to Ready (approval, prerequisites, anything only the owner can supply; omit only when created Ready), acceptance criteria, dependencies, verification, the three testing checklists, and out of scope when needed.
5. Propose labels, milestone and Status from the repository's live choices. Apply matching `area:*` labels; propose a new area label only for a distinct reusable area. Use `idea` for speculative work. Do not force a milestone. Set Ready only when every Ready criterion is met, otherwise Todo with the blocker named.
6. Wait for approval. Then create or update the Issues, add them to the roadmap, set the fields, create the parent and "blocked by" links, verify them, and report the links and the next unblocked Issue.

## Staged testing

Status order: `Todo`, `Ready`, `In Progress`, `Automatable Testing`, `Human-Assisted Testing`, `Multiple-Account Testing`, `Done`.

- Automatable Testing: checks an agent can run and evaluate itself, including with synthetic identities it controls.
- Human-Assisted Testing: checks that need the owner, a real device, a manually run script or human judgment.
- Multiple-Account Testing: checks that need another person, account, device or participant outside the agent's control.

### Issue checklist contract

Use these three level-two headings in this order, with one top-level task per line and an observable pass condition.

```markdown
## Automatable Testing
- [ ] Run the transition suite and confirm that all tests pass.

## Human-Assisted Testing
- [x] No Human-Assisted Testing required.

## Multiple-Account Testing
- [x] No Multiple-Account Testing required.
```

For a stage with no applicable tests, use exactly `- [x] No Automatable Testing required.`, `- [x] No Human-Assisted Testing required.` or `- [x] No Multiple-Account Testing required.` as its only item. Missing, blank, duplicated, malformed and mixed sections block advancement. Put notes and evidence in comments or under another level-two heading. Use the same flat task format under `## Acceptance criteria`.

Check a task only after its condition passes. A maintainer with write access must save the checklist before it can drive a Status change.

### Transition rules

1. Move the Issue from In Progress to Automatable Testing when implementation is ready.
2. The reconciler picks the earliest stage with an unchecked task, passing over completed and no-tests stages.
3. When all three stages pass it sets Done once the acceptance criteria are checked; otherwise the Issue waits in its current stage.
4. If a test fails, record the check, context and sanitized evidence in a comment, uncheck the affected tasks, and add `## Testing Failure` with one bullet holding the comment permalink, as `- https://github.com/OWNER/REPO/issues/NUMBER#issuecomment-ID`. The reconciler returns the Issue to In Progress.
5. After the fix, remove the Testing Failure section, keep the evidence comment, move back to Automatable Testing and rerun the affected checks.

The reconciler changes only the Project Status field. It also returns a Done item that is still open when a test fails or is unchecked. Issue body edits trigger it, and a daily scan picks up missed events and Status changes made in the Project.

It covers `sailfold` and `sailfold-security` Issues on the same Project. This repository's Actions logs are public, so a run only counts `sailfold-security` outcomes and never names those Issues. Their edits cannot trigger the workflow, so the daily scan or a manual scan picks them up. To see which private Issues a run would move, run the script locally with `--show-private`.

### Automation setup

1. Create the Status options in the order above. Disable or retarget built-in Project workflows that write Status or close Issues and could bypass verification.
2. Save a classic personal access token with the `project` scope as the `SAILFOLD_PROJECT_TOKEN` Actions secret, from an account that can update the roadmap and check collaborator access. Reading `sailfold-security` needs access to that private repository as well, which for a classic token means the `repo` scope; that scope grants write access to every repository of the account. Without it, those items are skipped and the run says how many it could not read.
3. Check that the owner, repository and project number in `.github/scripts/reconcile_staged_testing.py` and `.github/workflows/staged-testing.yml` match this repository.
4. Run the Reconcile staged testing workflow with Apply transitions unchecked, review the log, then set the Actions variable `SAILFOLD_STAGED_TESTING_ENABLED` to `true`.

For a local dry run, install `.github/scripts/requirements-staged-testing.txt` and run `python .github/scripts/reconcile_staged_testing.py --issue NUMBER`.
