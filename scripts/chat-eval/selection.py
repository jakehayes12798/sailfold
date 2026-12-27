"""Measure which tools the gateway's chat tool selection offers (GitHub issue 556).

Runs the real C# selector through `dotnet test`, then checks that every needed tool was offered. No model, gateway or database.

    python scripts/chat-eval/selection.py
"""

import argparse
import json
import os
import pathlib
import statistics
import subprocess
import sys
import tempfile

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parent.parent


def choose(questions, limit=None):
    """Return {id: [tool names]} chosen by the gateway for questions, each a dict with `id` and `question`."""
    with tempfile.TemporaryDirectory() as folder:
        source = pathlib.Path(folder) / "questions.json"
        target = pathlib.Path(folder) / "choices.json"
        source.write_text(json.dumps(questions), encoding="utf-8")
        env = {**os.environ, "GUARDIANEYE_SELECT_QUESTIONS": str(source), "GUARDIANEYE_SELECT_OUT": str(target)}
        if limit is not None:
            env["GUARDIANEYE_SELECT_LIMIT"] = str(limit)
        run = subprocess.run(
            ["dotnet", "test", str(ROOT / "Sailfold.Tests"), "--filter",
             "FullyQualifiedName~ChatToolSelectorTests.Exports_choices"],
            env=env, capture_output=True, text=True,
        )
        if run.returncode or not target.exists():
            sys.exit(f"dotnet test did not write the choices (exit {run.returncode}). Fix this and run again:\n"
                     + run.stdout[-4000:] + run.stderr[-4000:])
        return json.loads(target.read_text(encoding="utf-8"))


def main():
    """Print the share of questions whose needed tools were all offered, and each miss."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--questions", default=str(HERE / "heldout.json"))
    parser.add_argument("--limit", type=int, help="most tools to offer (default: the gateway's own default)")
    args = parser.parse_args()

    questions = json.loads(pathlib.Path(args.questions).read_text(encoding="utf-8"))
    choices = choose(questions, args.limit)
    missed = [
        q for q in questions
        if not all(set(group) & set(choices[q["id"]]) for group in q["needed"])
    ]
    sizes = [len(c) for c in choices.values()]
    hit = len(questions) - len(missed)
    print(f"{hit}/{len(questions)} ({100 * hit / len(questions):.1f}%) had every needed tool offered. "
          f"Tools offered: median {statistics.median(sizes):.0f}, most {max(sizes)}.")
    for q in missed:
        print(f"  missed {q['id']}: {q['question']} (needed {q['needed']})")


if __name__ == "__main__":
    main()
