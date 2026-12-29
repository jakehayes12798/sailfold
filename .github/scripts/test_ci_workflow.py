"""Keeps CI running what it should: every script test, each once, and every job behind the required check."""

import unittest
from pathlib import Path

import yaml

ROOT = Path(__file__).resolve().parents[2]
JOBS = {p.name: yaml.safe_load(p.read_text(encoding="utf-8"))["jobs"]
        for p in (ROOT / ".github" / "workflows").glob("*.yml")}
CI = JOBS["ci.yml"]


class CiWorkflowTests(unittest.TestCase):
    def test_every_script_test_is_run(self):
        runners = "\n".join(step.get("run", "") for job in CI.values() for step in job["steps"])
        runners += "".join(p.read_text(encoding="utf-8-sig") for p in (ROOT / "Sailfold.Tests").glob("*.cs"))
        for path in [*ROOT.glob("scripts/test-*.ps1"), *ROOT.glob("Sailfold.Tests/*.Tests.ps1")]:
            with self.subTest(script=path.name):
                self.assertIn(path.name, runners, "Add a step to ci.yml that runs it.")

    def test_sharded_script_tests_run_once(self):
        for step in CI["test-shard"]["steps"]:
            if ".Tests.ps1" in step.get("run", ""):
                with self.subTest(step=step["name"]):
                    self.assertEqual("matrix.shard == 1", step.get("if"))

    def test_the_required_check_waits_for_and_reads_every_job(self):
        gate = CI["build-and-test"]
        others = set(CI) - {"build-and-test"}
        self.assertEqual(others, set(gate["needs"]))
        env = str(gate["steps"][0]["env"])
        for job in others:
            with self.subTest(job=job):
                self.assertIn(f"needs.{job}.result", env)
                self.assertIn(f"require {job} ", gate["steps"][0]["run"])

    def test_every_job_has_a_time_limit_and_a_pinned_runner(self):
        for name, jobs in JOBS.items():
            for job_name, job in jobs.items():
                with self.subTest(workflow=name, job=job_name):
                    self.assertIn("timeout-minutes", job)
                    self.assertNotIn("-latest", job["runs-on"])


if __name__ == "__main__":
    unittest.main()
