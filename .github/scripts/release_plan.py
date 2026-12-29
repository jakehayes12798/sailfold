#!/usr/bin/env python3
"""Decides what the weekly release run has left to do, and prints `name=value` lines for `$GITHUB_OUTPUT`.

* `publish`: today's release is not tagged and main changed since the latest tag.
* `missing`: published releases whose notes were never offered to CHANGELOG.md, oldest first.
* `changelog`: a changelog pull request is needed, for the new release, the missing ones or both.

Run from the repository root with `gh` signed in. What it decided, and why, goes to stderr.
"""
import datetime
import json
import pathlib
import re
import subprocess
import sys

CALENDAR_TAG = re.compile(r"v\d{4}\.\d{2}\.\d{2}")


def undocumented(tags, changelog, has_pull_request):
    """Returns the releases whose notes a run still has to add, oldest first.

    `tags` is newest first. The search stops at the first release that CHANGELOG.md lists or that had its own changelog
    pull request (open, merged or closed): anything older was handled with it or was left out on purpose.
    """
    missing = []
    for tag in filter(CALENDAR_TAG.fullmatch, tags):
        if re.search(rf"^## {re.escape(tag)} ", changelog, flags=re.M) or has_pull_request(f"release-notes/{tag}"):
            break
        missing.append(tag)
    return missing[::-1]


def plan(today, tags, changelog, has_pull_request, count_changes):
    """Returns the outputs of a run on `today`, a date.

    `tags` are the `v*` tags, newest first. `count_changes(tag)` counts the commits since a tag (all of them for an
    empty tag).
    """
    version = f"v{today:%Y.%m.%d}"
    prev = tags[0] if tags else ""
    publish = version not in tags and count_changes(prev) > 0
    missing = undocumented(tags, changelog, has_pull_request)
    if not publish and missing:
        version = missing[-1]
    return {
        "version": version,
        "date": version[1:].replace(".", "-"),
        "branch": f"release-notes/{version}",
        "prev": prev if publish else "",
        "publish": publish,
        "changelog": publish or bool(missing),
        "missing": " ".join(missing),
    }


def _run(*command):
    """Returns a command's output, or stops with the command and what it reported."""
    result = subprocess.run(command, capture_output=True, text=True)
    if result.returncode:
        sys.exit(f"::error::`{' '.join(command)}` exited with code {result.returncode}: {result.stderr.strip()} "
                 "Fix what it names and rerun the release workflow.")
    return result.stdout.strip()


def _has_pull_request(branch):
    """True when a pull request, in any state, was opened from the branch."""
    return bool(json.loads(_run("gh", "pr", "list", "--head", branch, "--state", "all", "--json", "number")))


def _count_changes(tag):
    """Counts commits since the tag. Ones that only touch CHANGELOG.md (the notes pull request) do not count."""
    return int(_run("git", "rev-list", "--count", f"{tag}..HEAD" if tag else "HEAD", "--", ".", ":!CHANGELOG.md"))


def main():
    """Prints the outputs for the current checkout."""
    outputs = plan(datetime.datetime.now(datetime.timezone.utc).date(),
                   _run("git", "tag", "--list", "v*", "--sort=-v:refname").split(),
                   pathlib.Path("CHANGELOG.md").read_text(encoding="utf-8"), _has_pull_request, _count_changes)
    for name, value in outputs.items():
        print(f"{name}={str(value).lower() if isinstance(value, bool) else value}")
    what = f"publish {outputs['version']}" if outputs["publish"] else "publish nothing"
    print(f"Would {what}; earlier releases still to add to CHANGELOG.md: {outputs['missing'] or 'none'}.",
          file=sys.stderr)


if __name__ == "__main__":
    main()
