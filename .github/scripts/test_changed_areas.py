"""Checks which jobs each kind of change runs, with made-up file lists."""

import unittest

from changed_areas import areas

EVERYTHING = {"code": True, "dotnet": True, "windows": True}
LINUX = {"code": True, "dotnet": True, "windows": False}
JAVASCRIPT = {"code": True, "dotnet": False, "windows": False}
NOTHING = {"code": False, "dotnet": False, "windows": False}


class AreaTests(unittest.TestCase):
    def test_documents_alone_skip_the_builds(self):
        paths = ["README.md", "docs/adr/0001-example.md", "mobile/README.md", "LICENSE", ".github/ISSUE_TEMPLATE/bug.yml"]
        self.assertEqual(NOTHING, areas(paths))

    def test_documents_a_test_reads_run_the_builds(self):
        for path in ("docs/brand/sailfold/tokens.json", "docs/capability-matrix.md", "docs/database-schema.md",
                     "docs/database-schema.dbml", "docs/standards/http-api-guidelines.md"):
            with self.subTest(path=path):
                self.assertEqual(LINUX, areas([path]))

    def test_javascript_changes_skip_the_dotnet_jobs(self):
        for path in ("web/src/app.ts", "mobile/package.json", "packages/shared/src/tokens.ts",
                     "Sailfold.Tests/Mobile/push.test.mjs", "Sailfold.Tests/Shared/client.test.mjs"):
            with self.subTest(path=path):
                self.assertEqual(JAVASCRIPT, areas([path]))

    def test_other_code_and_unknown_paths_run_everything(self):
        for path in ("Sailfold.Gateway/Program.cs", "global.json", ".github/scripts/shard_filter.py",
                     "new-folder/file.txt"):
            with self.subTest(path=path):
                self.assertEqual(LINUX, areas(["README.md", path]))

    def test_script_and_workflow_changes_also_run_the_windows_job(self):
        for path in ("scripts/set-private-folder-acl.ps1", "scripts/sql/gateway-role.sql", ".github/workflows/ci.yml",
                     "Sailfold.Tests/HostAlwaysOn.Tests.ps1", "Sailfold.Tests/LocalInferenceWindows.Tests.ps1",
                     "Sailfold.Tests/LocalInferenceManagement.ps1"):
            with self.subTest(path=path):
                self.assertEqual(EVERYTHING, areas(["README.md", path]))

    def test_an_unknown_difference_runs_everything(self):
        self.assertEqual(EVERYTHING, areas([]))
        self.assertEqual(EVERYTHING, areas(["", "  "]))


if __name__ == "__main__":
    unittest.main()
