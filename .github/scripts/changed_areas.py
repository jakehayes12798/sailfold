#!/usr/bin/env python3
"""Decides which CI jobs a change needs, so that unrelated changes do not spend Actions minutes.

Reads one changed path per line on stdin and prints `name=true|false` lines for `$GITHUB_OUTPUT`:

* `code`: something a build or test reads changed, so the JavaScript jobs run.
* `dotnet`: the .NET test shards and the OpenAPI checks run.
* `windows`: the script tests that need Windows run.

A path it does not recognize turns `code` and `dotnet` on. Pass `--all` to turn everything on without reading paths.
"""
import sys

# Documents and settings that a build or test reads, so they are not "docs only".
TESTED_DOCUMENTS = (
    "docs/brand/",
    "docs/capability-matrix.md",
    "docs/database-schema.dbml",
    "docs/database-schema.md",
    "docs/standards/http-api-guidelines.md",
)
# What the Windows job tests, and the job itself.
WINDOWS_TESTED = ("scripts/", ".github/workflows/ci.yml", "Sailfold.Tests/GatewayInstallWindows.Tests.ps1", "Sailfold.Tests/HostAlwaysOn.Tests.ps1",
                  "Sailfold.Tests/LocalInferenceWindows.Tests.ps1", "Sailfold.Tests/LocalInferenceManagement.ps1")
# Folders only the JavaScript jobs read. No .NET test or project reads them.
JAVASCRIPT_ONLY = ("web/", "mobile/", "packages/", "Sailfold.Tests/Mobile/", "Sailfold.Tests/Shared/")
# Read only by the `checks` job, which always runs, or by another workflow.
CHECKED_ELSEWHERE = (
    "LICENSE",
    ".github/ISSUE_TEMPLATE/",
    ".github/DISCUSSION_TEMPLATE/",
    ".github/dependabot.yml",
    ".github/workflows/mobile.yml",
    ".github/workflows/release.yml",
    ".github/workflows/staged-testing.yml",
    "Sailfold.Tests/test_staged_testing.py",
    "Sailfold.Tests/test_repository_hardening.py",
    "Sailfold.Tests/test_release.py",
)


def _matches(path, entries):
    """True when the path is one of the entries, or is inside an entry that ends with a slash."""
    return any(path.startswith(e) if e.endswith("/") else path == e for e in entries)


def _ignored(path):
    """True when no job other than `checks` reads the path."""
    if _matches(path, TESTED_DOCUMENTS):
        return False
    return path.endswith(".md") or path.startswith("docs/") or _matches(path, CHECKED_ELSEWHERE)


def areas(paths):
    """Returns which job groups the changed paths need. No paths at all means the difference is unknown."""
    changed = [p.strip() for p in paths if p.strip()]
    relevant = [p for p in changed if not _ignored(p)]
    return {
        "code": not changed or bool(relevant),
        "dotnet": not changed or any(not _matches(p, JAVASCRIPT_ONLY) for p in relevant),
        "windows": not changed or any(_matches(p, WINDOWS_TESTED) for p in relevant),
    }


def main(argv):
    """Prints the outputs for the paths on stdin."""
    result = areas([]) if "--all" in argv else areas(sys.stdin.read().splitlines())
    for name, needed in result.items():
        print(f"{name}={str(needed).lower()}")


if __name__ == "__main__":
    main(sys.argv[1:])
