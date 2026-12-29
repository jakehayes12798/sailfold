"""Reconcile Sailfold's staged testing statuses against current GitHub issue bodies."""

import argparse
import json
import os
import re
import subprocess
import sys
from collections import Counter
from dataclasses import dataclass

from staged_testing import DONE, STAGES, STATUS_ORDER, next_status

OWNER = "jakehayes12798"
REPOSITORY = f"{OWNER}/sailfold"
# Its Issues are private while this repository's Actions logs are public: report only counts for it.
PRIVATE_REPOSITORY = f"{OWNER}/sailfold-security"
REPOSITORIES = (REPOSITORY, PRIVATE_REPOSITORY)
PROJECT_NUMBER = 4
PROJECT_TITLE = "Sailfold roadmap"
MANAGED = (*STAGES, DONE)
PROJECT_PAGE = """
query($owner: String!, $number: Int!, $cursor: String) {
  user(login: $owner) {
    projectV2(number: $number) {
      id title viewerCanUpdate
      field(name: "Status") {
        ... on ProjectV2SingleSelectField { id options { id name } }
      }
      items(first: 100, after: $cursor) {
        pageInfo { hasNextPage endCursor }
        nodes {
          id isArchived
          fieldValueByName(name: "Status") {
            ... on ProjectV2ItemFieldSingleSelectValue { optionId }
          }
          content {
            ... on Issue { number state repository { nameWithOwner } }
          }
        }
      }
    }
  }
}
"""
READ_ITEM = """
query($item: ID!) {
  node(id: $item) {
    ... on ProjectV2Item {
      id isArchived project { id }
      fieldValueByName(name: "Status") {
        ... on ProjectV2ItemFieldSingleSelectValue { optionId }
      }
      content {
        ... on Issue {
          number state body lastEditedAt
          repository { nameWithOwner }
          author { login }
          editor { login }
        }
      }
    }
  }
}
"""
WRITE_STATUS = """
mutation($project: ID!, $item: ID!, $field: ID!, $option: String!) {
  updateProjectV2ItemFieldValue(input: {
    projectId: $project, itemId: $item, fieldId: $field,
    value: {singleSelectOptionId: $option}
  }) { projectV2Item { id } }
}
"""


class ProjectError(RuntimeError):
    """A sanitized operator-facing GitHub API or configuration error."""


def gh_api(args, operation, payload=None, *, allow_missing=False):
    result = subprocess.run(
        ["gh", "api", *args], input=payload or "", capture_output=True, encoding="utf-8", check=False
    )
    if result.returncode:
        http = re.search(r"\(HTTP (\d{3})\)", result.stderr)
        if allow_missing and http and http[1] == "404":
            return None
        status = f"HTTP {http[1]}" if http else "the GitHub CLI returned an error"
        raise ProjectError(f"{operation} failed ({status}). Check GitHub API access and retry.")
    return json.loads(result.stdout)


def graphql(query, operation, **variables):
    data = gh_api(["graphql", "--input", "-"], operation, json.dumps({"query": query, "variables": variables}))
    if data.get("errors") or not isinstance(data.get("data"), dict):
        raise ProjectError(f"{operation} returned GraphQL errors. Verify roadmap access and retry.")
    return data["data"]


@dataclass(frozen=True)
class Snapshot:
    number: int
    status: str
    body: str
    editor: str | None
    edited_at: str | None
    repository: str = REPOSITORY


class Roadmap:
    """Resolve the current field options and let each transition re-read its project item."""

    def __init__(self, project_id, field_id, options):
        self.unreadable = 0
        self.project_id = project_id
        self.field_id = field_id
        self.options = options

    @classmethod
    def load(cls, issue_number=None, *, apply=False):
        cursor = None
        items = {}
        unreadable = 0
        roadmap = None
        while True:
            data = graphql(PROJECT_PAGE, "Read Sailfold roadmap", owner=OWNER, number=PROJECT_NUMBER, cursor=cursor)
            project = (data.get("user") or {}).get("projectV2") or {}
            if project.get("title") != PROJECT_TITLE or not project.get("id"):
                raise ProjectError(f"Project #{PROJECT_NUMBER} owned by {OWNER} is not readable as '{PROJECT_TITLE}'. "
                    "Check that the project exists under that title and that the token can read it.")
            if apply and not project.get("viewerCanUpdate"):
                raise ProjectError(f"The token cannot update {PROJECT_TITLE}. Configure a Project-write token.")
            field = project.get("field") or {}
            options = {option["name"]: option["id"] for option in field.get("options", [])}
            if (
                not field.get("id")
                or tuple(name for name in options if name in STATUS_ORDER) != STATUS_ORDER
                or len(options) != len(set(options.values()))
            ):
                raise ProjectError("The roadmap Status field is incomplete or out of order. Verify the testing options.")
            if roadmap and (roadmap.project_id, roadmap.field_id, roadmap.options) != (
                project["id"], field["id"], options
            ):
                raise ProjectError("The roadmap Status configuration changed during the scan. Retry after it is stable.")
            roadmap = cls(project["id"], field["id"], options)
            page = project["items"]
            candidate_options = {options[name] for name in MANAGED}
            for item in page["nodes"]:
                # GitHub returns null content for an Issue the token may not read.
                unreadable += item.get("content", {}) is None
                issue = eligible_issue(item)
                if (
                    issue is not None
                    and (issue_number is None or (repository_of(issue), issue["number"]) == (REPOSITORY, issue_number))
                    and option_id(item) in candidate_options
                ):
                    items[item["id"]] = (repository_of(issue), issue["number"])
            info = page["pageInfo"]
            if not info["hasNextPage"]:
                roadmap.unreadable = unreadable
                return roadmap, items
            if not info["endCursor"] or info["endCursor"] == cursor:
                raise ProjectError("Roadmap pagination returned no new cursor. Retry the scan.")
            cursor = info["endCursor"]

    def read(self, item_id):
        data = graphql(READ_ITEM, "Re-read a testing item", item=item_id)
        item = data.get("node") or {}
        issue = eligible_issue(item)
        if not issue or item.get("project", {}).get("id") != self.project_id:
            return None
        status = next((name for name, option in self.options.items() if option == option_id(item)), None)
        if status not in MANAGED:
            return None
        actor = issue["editor"] if issue["lastEditedAt"] else issue["author"]
        return Snapshot(
            issue["number"], status, issue["body"], (actor or {}).get("login"), issue["lastEditedAt"],
            repository_of(issue),
        )

    @staticmethod
    def trusted_editor(login, repository=REPOSITORY):
        if not login or not re.fullmatch(r"[A-Za-z0-9-]+(?:\[bot\])?", login):
            return False
        if login.casefold() == OWNER.casefold():
            return True
        permission = gh_api(
            [f"repos/{repository}/collaborators/{login}/permission"], "Check the issue editor's access",
            allow_missing=True,
        )
        return bool(permission and permission.get("permission") in {"admin", "write"})

    def write(self, item_id, target):
        data = graphql(
            WRITE_STATUS, "Update roadmap Status", project=self.project_id, item=item_id,
            field=self.field_id, option=self.options[target],
        )
        updated = (data.get("updateProjectV2ItemFieldValue") or {}).get("projectV2Item") or {}
        if updated.get("id") != item_id:
            raise ProjectError("GitHub did not confirm the Status update. Re-read the item before retrying.")


def eligible_issue(item):
    issue = item.get("content") or {}
    if (
        item.get("isArchived") is False
        and issue.get("state") == "OPEN"
        and repository_of(issue) in REPOSITORIES
    ):
        return issue
    return None


def repository_of(issue):
    return (issue.get("repository") or {}).get("nameWithOwner")


def option_id(item):
    return (item.get("fieldValueByName") or {}).get("optionId")


def reconcile(roadmap, item_id, *, apply=False, show_private=False):
    """Move one item if its checklist calls for it, and return what happened as a countable outcome."""
    for _ in range(3):
        current = roadmap.read(item_id)
        if current is None:
            return "skipped"
        label = f"{current.repository.split('/')[-1]}#{current.number}"
        visible = show_private or current.repository != PRIVATE_REPOSITORY

        def report(message):
            if visible:
                print(f"{label} {message}")

        issue_url = f"https://github.com/{current.repository}/issues/{current.number}"
        decision = next_status(current.status, current.body, issue_url)
        if not decision.target:
            if decision.reason:
                report(decision.reason)
            return "unchanged"
        if not roadmap.trusted_editor(current.editor, current.repository):
            report("Ask a repository maintainer to review and save the checklist before advancing.")
            return "awaiting a maintainer's save"
        if not apply:
            report(f"would move from {current.status} to {decision.target}. {decision.reason}")
            return "would move"
        if roadmap.read(item_id) != current:
            continue
        roadmap.write(item_id, decision.target)
        report(f"moved from {current.status} to {decision.target}. {decision.reason}")
        if decision.target not in MANAGED:
            return "moved"
        # Reconcile edits that arrived while the field mutation was in flight. A different
        # Status means another writer took over, so let the next scheduled scan handle it.
        latest = roadmap.read(item_id)
        if latest is None or latest.status != decision.target:
            return "moved"
        if (latest.body, latest.editor, latest.edited_at) == (current.body, current.editor, current.edited_at):
            return "moved"
    report("changed during reconciliation. The next run will re-read the issue.")
    return "changed during the run"


def reconcile_all(roadmap, items, *, apply=False, show_private=False):
    """Reconcile every item, naming only public Issues in the output. Return True if any failed."""
    failed = False
    private = Counter()
    for item_id, (repository, number) in items.items():
        hidden = repository == PRIVATE_REPOSITORY and not show_private
        try:
            outcome = reconcile(roadmap, item_id, apply=apply, show_private=show_private)
        except Exception as error:
            # An unexpected exception's text could quote a private Issue, so only ProjectError's is printed.
            if not hidden and not isinstance(error, ProjectError):
                raise
            label = "A private item" if hidden else f"{repository.split('/')[-1]}#{number}"
            cause = str(error) if isinstance(error, ProjectError) else (
                f"Unexpected {type(error).__name__}. Run this script locally with --show-private for details.")
            print(f"{label} failed. {cause}", file=sys.stderr)
            outcome, failed = "failed", True
        if repository == PRIVATE_REPOSITORY:
            private[outcome] += 1
    if private:
        summary = ", ".join(f"{count} {outcome}" for outcome, count in sorted(private.items()))
        print(f"{PRIVATE_REPOSITORY}: {summary}.")
    return failed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--issue", type=int, help="Reconcile a single issue number instead of the whole roadmap.")
    parser.add_argument("--apply", action="store_true", help="Write transitions. The default is a dry run.")
    parser.add_argument("--show-private", action="store_true",
        help=f"Name {PRIVATE_REPOSITORY} Issues in the output. For local runs only.")
    args = parser.parse_args()
    if args.show_private and os.environ.get("GITHUB_ACTIONS") == "true":
        parser.error("--show-private would write private Issues to a public Actions log. Run the script locally.")
    if args.issue is not None and args.issue < 1:
        parser.error("--issue must be a positive GitHub issue number.")
    try:
        roadmap, items = Roadmap.load(args.issue, apply=args.apply)
        if args.issue is not None and not items:
            print(f"#{args.issue} has no open, active item in a managed Status.")
        if roadmap.unreadable:
            print(f"{roadmap.unreadable} roadmap items are not readable with this token, so they were skipped. "
                f"To include {PRIVATE_REPOSITORY}, give the token access to it.")
        return int(reconcile_all(roadmap, items, apply=args.apply, show_private=args.show_private))
    except (ProjectError, OSError, ValueError, KeyError) as error:
        message = str(error) if isinstance(error, ProjectError) else "Check the GitHub CLI and API response, then retry."
        print(f"Staged testing reconciliation failed. {message}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
