"""Keeps the release workflow, dependency pins, ignore rules and tracked tool settings as they are meant to be.

Run from the repository root: ``python -m unittest discover -s Sailfold.Tests -p "test_*.py"``.
"""
import json
import re
import subprocess
import unittest
from pathlib import Path
from xml.etree import ElementTree

import yaml

ROOT = Path(__file__).resolve().parents[1]
WORKFLOWS = ROOT / ".github" / "workflows"
PNPM = ROOT / ".github" / "tools" / "pnpm"


def workflow(name):
    """Returns the parsed workflow file."""
    return yaml.safe_load((WORKFLOWS / name).read_text(encoding="utf-8"))


def tracked(*patterns):
    """Returns the tracked paths that match the Git pathspecs."""
    out = subprocess.run(["git", "ls-files", "--", *patterns], cwd=ROOT, check=True, capture_output=True, text=True)
    return out.stdout.splitlines()


def commands(job):
    """Returns the shell commands of a job as one string."""
    return "\n".join(step.get("run", "") for step in job["steps"])


def ignored(path):
    """True when .gitignore rules cover the path, whether or not it exists."""
    code = subprocess.run(["git", "check-ignore", "--quiet", "--no-index", path], cwd=ROOT).returncode
    if code not in (0, 1):
        raise RuntimeError(f"git check-ignore exited {code} for {path}. Run the test inside a Git checkout.")
    return code == 0


class ReleaseWorkflowTests(unittest.TestCase):
    """The release jobs that restore and build packages cannot write to the repository."""

    def setUp(self):
        self.release = workflow("release.yml")

    def test_default_permission_is_read(self):
        self.assertEqual({"contents": "read"}, self.release["permissions"])

    def test_jobs_that_run_dotnet_are_read_only(self):
        builders = {n: j for n, j in self.release["jobs"].items() if "dotnet " in commands(j)}
        self.assertTrue(builders, "No job generates the OpenAPI document.")
        for name, job in builders.items():
            with self.subTest(job=name):
                self.assertEqual({"contents": "read"}, job.get("permissions", self.release["permissions"]))
                self.assertNotIn("GH_TOKEN", yaml.safe_dump(job))
                checkouts = [s for s in job["steps"] if s.get("uses", "").startswith("actions/checkout@")]
                self.assertTrue(checkouts)
                for step in checkouts:
                    self.assertIs(False, step["with"]["persist-credentials"])

    def test_jobs_that_can_write_build_nothing(self):
        for name, job in self.release["jobs"].items():
            if "write" not in job.get("permissions", self.release["permissions"]).values():
                continue
            with self.subTest(job=name):
                self.assertNotRegex(commands(job), r"\b(dotnet|npm|pnpm|pip)\b")
                self.assertFalse([s for s in job["steps"] if "setup-" in s.get("uses", "")])

    def test_publishing_again_finishes_the_existing_release(self):
        steps = self.release["jobs"]["publish"]["steps"]
        script = next(s["run"] for s in steps if s.get("name") == "Publish the release")
        existing, create = script.split("else", 1)
        self.assertIn("if gh release view", existing)
        self.assertNotIn("gh release create", existing)
        self.assertIn("gh release upload", existing)
        self.assertIn("--json body --jq .body > notes.md", existing)
        self.assertIn("gh release create", create)


class DependencyPinTests(unittest.TestCase):
    """Packages, tools and images come from a reviewed version and hash."""

    def test_every_project_has_a_lock_file(self):
        missing = [p for p in tracked("*.csproj") if not tracked(str(Path(p).parent / "packages.lock.json"))]
        self.assertEqual([], missing, "Run `dotnet restore Sailfold.slnx` and commit the packages.lock.json files.")

    def test_restore_uses_lock_files_and_is_locked_in_ci(self):
        props = ElementTree.parse(ROOT / "Directory.Build.props").getroot()
        self.assertEqual("true", props.findtext(".//RestorePackagesWithLockFile"))
        locked = props.find(".//RestoreLockedMode")
        self.assertIsNotNone(locked)
        self.assertIn("GITHUB_ACTIONS", locked.get("Condition", ""))
        self.assertIn("dotnet restore Sailfold.slnx --locked-mode", commands(workflow("ci.yml")["jobs"]["test-shard"]))

    def test_only_nuget_org_is_a_package_source(self):
        config = ElementTree.parse(ROOT / "NuGet.config").getroot()
        self.assertEqual("clear", config.find("packageSources")[0].tag)
        self.assertEqual(["nuget.org"], [e.get("key") for e in config.findall("packageSources/add")])
        self.assertEqual(["*"], [e.get("pattern") for e in config.findall("packageSourceMapping/packageSource/package")])

    def test_pip_installs_require_hashes(self):
        for name in ("ci.yml", "release.yml", "staged-testing.yml", "mobile.yml"):
            for line in (WORKFLOWS / name).read_text(encoding="utf-8").splitlines():
                if "pip install" in line:
                    with self.subTest(workflow=name, line=line.strip()):
                        self.assertIn("--require-hashes", line)

    def test_every_requirement_has_a_version_and_a_hash(self):
        files = tracked(".github/scripts/requirements-*.txt")
        self.assertTrue(files)
        for path in files:
            text = (ROOT / path).read_text(encoding="utf-8").replace("\\\n", " ")
            for line in filter(lambda l: l.strip() and not l.startswith("#"), text.splitlines()):
                with self.subTest(file=path, requirement=line.split()[0]):
                    self.assertRegex(line, r"^[\w.\-\[\]]+==\S+(\s+--hash=sha256:[0-9a-f]{64})+\s*$")

    def test_pnpm_comes_from_a_lock_file_that_matches_the_projects(self):
        version = json.loads((PNPM / "package.json").read_text(encoding="utf-8"))["dependencies"]["pnpm"]
        for project in ("mobile", "packages/shared"):
            declared = json.loads((ROOT / project / "package.json").read_text(encoding="utf-8"))["packageManager"]
            self.assertEqual(f"pnpm@{version}", declared, f"Update .github/tools/pnpm to match {project}.")
        lock = json.loads((PNPM / "package-lock.json").read_text(encoding="utf-8"))["packages"]
        for name, package in lock.items():
            if name:
                with self.subTest(package=name):
                    self.assertTrue(package.get("integrity", "").startswith("sha512-"))
        for name in ("ci.yml", "mobile.yml"):
            text = (WORKFLOWS / name).read_text(encoding="utf-8")
            self.assertNotIn("npm install --global", text)
            self.assertIn(".github/tools/pnpm", text)

    def test_service_images_are_pinned_by_digest(self):
        for path in WORKFLOWS.glob("*.yml"):
            for job_name, job in workflow(path.name)["jobs"].items():
                for service in job.get("services", {}).values():
                    with self.subTest(workflow=path.name, job=job_name):
                        self.assertRegex(service["image"], r"@sha256:[0-9a-f]{64}$")


class IgnoreRuleTests(unittest.TestCase):
    """Local settings, keys, exports and backups stay untracked."""

    def test_local_files_are_ignored(self):
        for path in (
            ".env.local", ".env.production", "cert.pfx", "cert.p12", "server.pem", "server.key", "key.p8",
            "upload.jks", "upload.keystore", "sailfold.dump", "sailfold.backup", "settings.bak", "export.sql",
            "statement.pdf", "gateway.log", "google-services.json", "GoogleService-Info.plist",
            "my-service-account.json", "client_secret_123.json", "Sailfold.Gateway/appsettings.Production.json",
            ".codex/config.toml",
        ):
            with self.subTest(path=path):
                self.assertTrue(ignored(path), f"Add a rule for {path} to .gitignore.")

    def test_files_the_repository_needs_are_not_ignored(self):
        for path in (".env.example", "mobile/.env.example", "scripts/sql/new-role.sql"):
            with self.subTest(path=path):
                self.assertFalse(ignored(path))
        out = subprocess.run(["git", "ls-files", "-ci", "--exclude-standard"], cwd=ROOT, check=True,
                             capture_output=True, text=True)
        self.assertEqual("", out.stdout)


class ToolSettingTests(unittest.TestCase):
    """The repository does not configure MCP servers for coding sessions."""

    def test_no_tracked_tool_settings_register_an_mcp_server(self):
        for path in tracked(".codex", ".mcp.json", ".claude/settings.json", ".cursor", ".vscode/mcp.json"):
            with self.subTest(path=path):
                self.assertNotRegex((ROOT / path).read_text(encoding="utf-8"), re.compile(r"mcp_?servers", re.I))


if __name__ == "__main__":
    unittest.main()
