"""Checks what a release run decides and how notes are added to CHANGELOG.md, with made-up releases."""

import datetime
import pathlib
import subprocess
import sys
import tempfile
import unittest

SCRIPTS = pathlib.Path(__file__).resolve().parents[1] / ".github" / "scripts"
sys.path.insert(0, str(SCRIPTS))

from release_plan import plan  # noqa: E402

PREPEND = SCRIPTS / "prepend-release-notes.py"
TODAY = datetime.date(2030, 3, 18)
OLD, LAST, NEW = "v2030.03.04", "v2030.03.11", "v2030.03.18"


def decide(tags, documented=(), pull_requests=(), changes=1):
    """Runs the plan with the releases CHANGELOG.md lists and the ones that had a changelog pull request."""
    changelog = "# Changelog\n\n" + "".join(f"## {tag} (date)\n\n" for tag in documented)
    branches = {f"release-notes/{tag}" for tag in pull_requests}
    return plan(TODAY, list(tags), changelog, branches.__contains__, lambda _: changes)


class PlanTests(unittest.TestCase):
    def test_changes_since_the_latest_release_are_published(self):
        result = decide([LAST], documented=[LAST])
        self.assertEqual((True, True, NEW, LAST, ""),
                         tuple(result[k] for k in ("publish", "changelog", "version", "prev", "missing")))
        self.assertEqual(("2030-03-18", f"release-notes/{NEW}"), (result["date"], result["branch"]))

    def test_nothing_new_and_nothing_missing_does_nothing(self):
        result = decide([LAST], pull_requests=[LAST], changes=0)
        self.assertEqual((False, False), (result["publish"], result["changelog"]))

    def test_a_changelog_that_failed_on_an_earlier_day_is_recovered(self):
        result = decide([LAST, OLD], documented=[OLD], changes=0)
        self.assertEqual((False, True, LAST, LAST), tuple(result[k] for k in ("publish", "changelog", "version", "missing")))
        self.assertEqual(f"release-notes/{LAST}", result["branch"])

    def test_a_missing_changelog_is_added_along_with_a_new_release(self):
        result = decide([LAST, OLD])
        self.assertEqual((True, NEW, LAST, f"{OLD} {LAST}"),
                         tuple(result[k] for k in ("publish", "version", "prev", "missing")))

    def test_a_release_is_not_published_twice_in_a_day(self):
        result = decide([NEW, LAST], documented=[LAST])
        self.assertEqual((False, NEW), (result["publish"], result["missing"]))

    def test_releases_older_than_one_with_a_pull_request_are_left_alone(self):
        self.assertEqual("", decide([LAST, OLD], pull_requests=[LAST], changes=0)["missing"])

    def test_the_first_release(self):
        result = decide([])
        self.assertEqual((True, "", ""), (result["publish"], result["prev"], result["missing"]))


class PrependTests(unittest.TestCase):
    def prepend(self, changelog):
        with tempfile.TemporaryDirectory() as folder:
            root = pathlib.Path(folder)
            (root / "CHANGELOG.md").write_text(changelog, encoding="utf-8")
            (root / "notes.md").write_bytes(b"## What's Changed\r\n* A made-up change\r\n")
            subprocess.run([sys.executable, str(PREPEND), NEW, "2030-03-18", "notes.md"], cwd=root, check=True)
            return (root / "CHANGELOG.md").read_text(encoding="utf-8")

    def test_the_new_section_goes_above_the_newest_and_its_headings_nest(self):
        self.assertEqual(
            f"# Changelog\n\n## {NEW} (2030-03-18)\n\n### What's Changed\n* A made-up change\n\n## {LAST} (x)\n",
            self.prepend(f"# Changelog\n\n## {LAST} (x)\n"))

    def test_the_first_section_is_appended(self):
        self.assertEqual(
            f"# Changelog\n\n## {NEW} (2030-03-18)\n\n### What's Changed\n* A made-up change\n",
            self.prepend("# Changelog\n"))


if __name__ == "__main__":
    unittest.main()
