#!/usr/bin/env python3
"""Checks the Gateway's generated OpenAPI document (docs/standards/http-api-guidelines.md).

  check_openapi.py completeness openapi.json
      Fails when an operation lacks required documentation.
  check_openapi.py breaking baseline.json openapi.json --accepted FILE
      Fails on a breaking change from the baseline that FILE does not list, using oasdiff.
  check_openapi.py self-test openapi.json
      Breaks copies of the document on purpose and fails unless the breaking check refuses each one.

Validity against the OpenAPI schema is checked by openapi-spec-validator, not here.
"""

import argparse
import copy
import json
import subprocess
import sys
import tempfile
from pathlib import Path

METHODS = ("get", "put", "post", "delete", "options", "head", "patch", "trace")
PROBLEM_TYPE = "application/problem+json"


def operations(document):
    for path, item in document.get("paths", {}).items():
        for method in METHODS:
            if method in item:
                yield f"{method.upper()} {path}", item[method]


def missing_documentation(document):
    """Every gap, each naming the operation and what to add."""
    problems = []
    if not list(operations(document)):
        return ["The document has no operations. Check ApiDocs.ShouldInclude in Sailfold.Gateway/ApiDocs.cs."]
    seen = {}
    for name, operation in operations(document):
        for field in ("operationId", "summary", "description", "tags"):
            if not operation.get(field):
                problems.append(f"{name}: no {field}. Call .Documented(...) on the endpoint.")
        identifier = operation.get("operationId")
        if identifier in seen:
            problems.append(f"{name}: operationId '{identifier}' is also used by {seen[identifier]}.")
        seen[identifier] = name
        if "security" not in operation:
            problems.append(f"{name}: does not declare its sign-in. Give .Documented(...) an ApiAuth.")
        for parameter in operation.get("parameters", []):
            if not parameter.get("description") or not parameter.get("schema"):
                problems.append(f"{name}: parameter '{parameter.get('name')}' needs a description and a schema.")
        body = operation.get("requestBody")
        if body is not None:
            content = body.get("content", {})
            if not body.get("description") or not content or not all(c.get("schema") for c in content.values()):
                problems.append(f"{name}: the request body needs a description and a schema.")
        responses = operation.get("responses", {})
        successes = [code for code in responses if code.startswith("2")]
        if not successes:
            problems.append(f"{name}: no success response. Add .Produces<T>() to the endpoint.")
        for required in ("429", "500"):
            if required not in responses:
                problems.append(f"{name}: no {required} response.")
        for code, response in responses.items():
            if not response.get("description"):
                problems.append(f"{name}: response {code} has no description.")
            content = response.get("content", {})
            if code.startswith("2"):
                if code != "204" and not (content and all(c.get("schema") for c in content.values())):
                    problems.append(f"{name}: response {code} has no schema. Add .Produces<T>() or a ResponseContentType.")
            elif not content.get(PROBLEM_TYPE, {}).get("schema"):
                problems.append(f"{name}: response {code} is not Problem Details ({PROBLEM_TYPE}).")
    return problems


def resolve(document, schema):
    reference = schema.get("$ref", "")
    prefix = "#/components/schemas/"
    return document["components"]["schemas"][reference[len(prefix) :]] if reference.startswith(prefix) else schema


def json_schemas(document, pick):
    """The JSON schema of each request body or success response that pick selects."""
    for name, operation in operations(document):
        for holder in pick(operation):
            schema = holder.get("content", {}).get("application/json", {}).get("schema")
            if schema:
                yield name, resolve(document, schema)


def breaking_copies(document):
    """Copies of the document, each with one deliberate breaking change and a name for it."""
    removed = copy.deepcopy(document)
    path = next(iter(removed["paths"]), None)
    if path is None:
        raise SystemExit("The OpenAPI document has no paths, so no breaking change can be tried. Regenerate the document and run this check again.")
    del removed["paths"][path]
    yield f"the path {path} is removed", removed

    narrowed = copy.deepcopy(document)
    successes = lambda o: [r for code, r in o.get("responses", {}).items() if code.startswith("2")]
    name, schema = next(((n, s) for n, s in json_schemas(narrowed, successes) if s.get("required")), (None, None))
    if schema is None:
        raise SystemExit("No success response has a required member to remove. Check the response schemas in the OpenAPI document and run this check again.")
    member = schema["required"].pop(0)
    del schema["properties"][member]
    yield f"the response member '{member}' of {name} is removed", narrowed

    demanding = copy.deepcopy(document)
    bodies = lambda o: [o["requestBody"]] if "requestBody" in o else []
    name, schema = next(((n, s) for n, s in json_schemas(demanding, bodies) if "properties" in s), (None, None))
    if schema is None:
        raise SystemExit("No request body has properties to add a required member to. Check the request schemas in the OpenAPI document and run this check again.")
    schema["properties"]["deliberatelyBreaking"] = {"type": "string"}
    schema.setdefault("required", []).append("deliberatelyBreaking")
    yield f"a new required member is added to the request of {name}", demanding


def breaking_check(oasdiff, baseline, revision, accepted=None):
    """oasdiff's exit code: 0 compatible, 1 breaking, anything else a failure of the tool."""
    command = [oasdiff, "breaking", str(baseline), str(revision), "--fail-on", "ERR"]
    if accepted:
        command += ["--err-ignore", str(accepted)]
    return subprocess.run(command, check=False).returncode


def self_test(oasdiff, path):
    document = json.loads(Path(path).read_text(encoding="utf-8"))
    if breaking_check(oasdiff, path, path) != 0:
        return "The unchanged document did not pass the breaking check, so the check cannot be trusted."
    with tempfile.TemporaryDirectory() as folder:
        for change, broken in breaking_copies(document):
            print(f"Deliberately breaking: {change}.", flush=True)
            target = Path(folder, "broken.json")
            target.write_text(json.dumps(broken), encoding="utf-8")
            code = breaking_check(oasdiff, path, target)
            if code != 1:
                return f"The breaking check exited {code}, not 1, when {change}. Check the oasdiff version and options."
            print("Refused, as it should be.", flush=True)
    return None


def main(arguments=None):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("command", choices=["completeness", "breaking", "self-test"])
    parser.add_argument("files", nargs="+")
    parser.add_argument("--accepted", help="Breaking changes that were reviewed and approved.")
    parser.add_argument("--oasdiff", default="oasdiff")
    options = parser.parse_args(arguments)

    if options.command == "completeness":
        problems = missing_documentation(json.loads(Path(options.files[0]).read_text(encoding="utf-8")))
        for problem in problems:
            print(f"::error::{problem}")
        return 1 if problems else 0
    if options.command == "breaking":
        baseline, revision = options.files
        code = breaking_check(options.oasdiff, baseline, revision, options.accepted)
        if code == 1:
            print(
                "::error::The API has a breaking change. Make it compatible, or, if it is approved, list each line "
                f"oasdiff printed in {options.accepted} with the reason and migration plan."
            )
        elif code != 0:
            print(f"::error::oasdiff failed with exit code {code}; see its message above.")
        return code
    failure = self_test(options.oasdiff, options.files[0])
    if failure:
        print(f"::error::{failure}")
    return 1 if failure else 0


if __name__ == "__main__":
    sys.exit(main())
