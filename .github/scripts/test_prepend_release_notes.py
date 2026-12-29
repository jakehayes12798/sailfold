"""Tests of prepend-release-notes.py's argument refusal."""

import pathlib
import subprocess
import sys
import tempfile
import unittest

SCRIPT = pathlib.Path(__file__).with_name("prepend-release-notes.py")


class ArgumentTests(unittest.TestCase):
    def test_missing_arguments_name_the_cause_and_next_step(self):
        with tempfile.TemporaryDirectory() as folder:
            for given in ([], ["1.0.0", "2026-01-31"]):
                result = subprocess.run([sys.executable, str(SCRIPT), *given], cwd=folder, capture_output=True, text=True)

                self.assertEqual(1, result.returncode)
                self.assertIn(f"needs <version> <date> <notes-file> but got {len(given)} argument(s)", result.stderr)
                self.assertIn("Pass all three and run it again", result.stderr)


if __name__ == "__main__":
    unittest.main()
