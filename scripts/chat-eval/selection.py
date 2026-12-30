"""Measure which tools the gateway's chat tool selection offers.

Runs the real C# selector through `dotnet test`. Reports missing required tools and
forbidden offers for synthetic member profiles and questions. No model, gateway or database.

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
from collections import defaultdict

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parent.parent


def choose(questions, limit=None):
    """Return {id: [tool names]} chosen by the gateway for questions, each a dict with `id` and `question`."""
    with tempfile.TemporaryDirectory() as folder:
        source = pathlib.Path(folder) / "questions.json"
        target = pathlib.Path(folder) / "choices.json"
        source.write_text(json.dumps(questions), encoding="utf-8")
        env = {**os.environ, "SAILFOLD_SELECT_QUESTIONS": str(source), "SAILFOLD_SELECT_OUT": str(target)}
        if limit is not None:
            env["SAILFOLD_SELECT_LIMIT"] = str(limit)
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
    """Report overall and category results and name the unmet requirements."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--questions", default=str(HERE / "heldout.json"))
    parser.add_argument("--limit", type=int, help="most tools to offer (default: the gateway's own default)")
    args = parser.parse_args()

    questions = json.loads(pathlib.Path(args.questions).read_text(encoding="utf-8"))
    if not questions:
        parser.error("the question set is empty. Add at least one synthetic question and run again.")
    choices = choose(questions, args.limit)
    missing_by_id = {}
    forbidden_by_id = {}
    categories = defaultdict(list)
    for question in questions:
        case_id = question["id"]
        offered = set(choices[case_id])
        missing_by_id[case_id] = [group for group in question.get("needed", []) if offered.isdisjoint(group)]
        forbidden_by_id[case_id] = sorted(offered.intersection(question.get("forbidden", [])))
        categories[question.get("category", "uncategorized")].append(case_id)

    positive = [question["id"] for question in questions if question.get("needed")]
    hit = sum(not missing_by_id[case_id] for case_id in positive)
    if positive:
        print(f"{hit}/{len(positive)} ({100 * hit / len(positive):.1f}%) positive cases received all required tools.")
    sizes = [len(c) for c in choices.values()]
    print(f"Tools offered: median {statistics.median(sizes):.0f}, most {max(sizes)}. "
          f"Cases with forbidden offers: {sum(bool(offers) for offers in forbidden_by_id.values())}.")
    for category, case_ids in sorted(categories.items()):
        passed = sum(not (missing_by_id[case_id] or forbidden_by_id[case_id]) for case_id in case_ids)
        print(f"  {category}: {passed}/{len(case_ids)} ({100 * passed / len(case_ids):.1f}%) passed")
        for case_id in case_ids:
            if missing_by_id[case_id]:
                print(f"    {case_id} missing required tool groups: {missing_by_id[case_id]}")
            if forbidden_by_id[case_id]:
                print(f"    {case_id} offered forbidden tools: {forbidden_by_id[case_id]}")


if __name__ == "__main__":
    main()
