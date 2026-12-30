"""Model-free tests for the GuardianAI evaluation harness."""

import argparse
import contextlib
import io
import pathlib
import sys
import unittest
from unittest.mock import Mock, patch

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1] / "scripts" / "chat-eval"))
import evaluate
import runtime
from scenarios import SCENARIOS, call


PET_TOOL = {
    "name": "get_pet_record", "description": "Read one synthetic pet record.", "readOnly": True,
    "parameters": {
        "type": "object", "required": ["pet"], "additionalProperties": False,
        "properties": {
            "pet": {"type": "string", "minLength": 1},
            "options": {
                "type": "object", "additionalProperties": False,
                "properties": {"vaccines": {"type": "boolean"}},
            },
        },
    },
}
EXPORT = {"instructions": "Use synthetic data only.", "tools": [PET_TOOL]}
SCENARIO = {"id": "pet", "kind": "single", "ask": "What vaccines has Biscuit had?",
            "calls": [call("get_pet_record", pet="Biscuit")], "answer": ["FVRCP"]}
ARGS = argparse.Namespace(runs=3, seed=10, seed_step=2, num_ctx=16384, num_predict=2048,
                          temperature=0, timeout=120, warm=False)


def reply(content="", calls=None):
    message = {"role": "assistant", "content": content}
    if calls is not None:
        message["tool_calls"] = calls
    return {"message": message, "done": True, "load_duration": 1_000_000}


def tool_call(name="get_pet_record", arguments=None):
    return {"function": {"name": name, "arguments": arguments if arguments is not None else {"pet": "Biscuit"}}}


class EvaluationTests(unittest.TestCase):
    def conversation(self, responses, scenario=SCENARIO):
        server = Mock()
        server.request.side_effect = responses
        return evaluate.Conversation(
            ARGS, server, "synthetic:latest", [PET_TOOL], "Synthetic only.", False, scenario,
            [PET_TOOL], evaluate.export_validators(EXPORT), ARGS.seed,
        )

    def test_synthetic_fixture_suite_is_valid_and_covers_each_scenario_kind(self):
        evaluate.validate_scenarios(SCENARIOS)
        self.assertEqual(set(evaluate.SCENARIO_KINDS), {scenario["kind"] for scenario in SCENARIOS})
        with self.assertRaisesRegex(runtime.EvaluationError, "duplicate or invalid ID"):
            evaluate.validate_scenarios([*SCENARIOS, SCENARIOS[0]])

    def test_valid_tool_call_and_replies_are_recorded(self):
        conversation = self.conversation([reply(calls=[tool_call()]), reply("Biscuit had FVRCP.")])
        result = evaluate.run_scenario(conversation, 1, True)
        self.assertTrue(result["passed"])
        self.assertEqual([{"name": "get_pet_record", "arguments": {"pet": "Biscuit"}}], result["calls"])
        self.assertEqual(2, len(result["replies"]))
        self.assertEqual({}, result["failure_types"])

    def test_schema_validation_checks_nested_types_constraints_and_extra_keys(self):
        invalid = {"pet": "", "options": {"vaccines": "yes"}, "unlisted": 1}
        conversation = self.conversation([reply(calls=[tool_call(arguments=invalid)]), reply("Biscuit had FVRCP.")])
        with patch.dict(evaluate.RESULTS, {"get_pet_record": Mock(side_effect=AssertionError("invalid fixture call"))}):
            result = evaluate.run_scenario(conversation, 1, False)
        self.assertEqual({"model", "schema"}, set(result["failure_types"]))
        self.assertEqual(3, len(result["schema_problems"]))
        self.assertTrue(any("$.options.vaccines" in error for error in result["schema_problems"]))
        self.assertFalse(result["passed"])

    def test_unavailable_tool_fails_even_when_answer_matches(self):
        conversation = self.conversation([reply(calls=[tool_call()]), reply(calls=[tool_call("unavailable")]), reply("FVRCP")])
        result = evaluate.run_scenario(conversation, 1, False)
        self.assertEqual({"model": ["called an unavailable tool: unavailable"]}, result["failure_types"])

    def test_model_protocol_timeout_and_evaluator_failures_are_distinct(self):
        for response, expected in [
            ({"message": {"role": "system"}}, "model"),
            (TimeoutError(), "timeout"),
            (runtime.EvaluationError("Synthetic runtime stopped."), "evaluator"),
        ]:
            with self.subTest(expected=expected):
                result = evaluate.run_scenario(self.conversation([response]), 1, False)
                self.assertEqual({expected}, set(result["failure_types"]))

    def test_schema_reference_cannot_request_remote_definitions(self):
        tool = {**PET_TOOL, "parameters": {"type": "object", "$ref": "https://example.invalid/schema"}}
        conversation = self.conversation([reply(calls=[tool_call()])])
        conversation.validators = evaluate.export_validators({"tools": [tool]})
        result = evaluate.run_scenario(conversation, 1, False)
        self.assertEqual({"evaluator"}, set(result["failure_types"]))

    def test_repeated_runs_are_isolated_and_aggregated_by_scenario(self):
        alternate = {**SCENARIO, "id": "pet-again"}
        server = Mock()
        observed = []

        def answer(path, payload, timeout):
            self.assertEqual("/api/chat", path)
            if payload["messages"][-1]["role"] == "user":
                self.assertEqual(2, len(payload["messages"]))
                observed.append(payload["options"]["seed"])
                return reply(calls=[tool_call()])
            return reply("FVRCP")

        server.request.side_effect = answer
        server.running.side_effect = [
            None,
            *[{"model_bytes": 100, "gpu_bytes": 75, "cpu_bytes": 25, "context": ARGS.num_ctx}] * 6,
        ]
        with contextlib.redirect_stdout(io.StringIO()), patch.object(evaluate, "gpu_memory", return_value=[]):
            result = evaluate.run_configuration(
                ARGS, server, EXPORT, evaluate.export_validators(EXPORT), {"tag": "synthetic:latest"},
                "selected", False, [SCENARIO, alternate],
                {"pet": [PET_TOOL["name"]], "pet-again": [PET_TOOL["name"]]}, {},
            )
        self.assertEqual([10, 10, 12, 12, 14, 14], observed)
        self.assertEqual(6, result["aggregate"]["passed"])
        self.assertEqual(3, result["aggregate"]["scenarios"]["pet"]["total"])
        self.assertEqual(5, result["aggregate"]["warm"]["total"])
        self.assertEqual(75, result["memory"]["gpu_bytes"])
        self.assertEqual("exploratory", result["acceptance"]["status"])

    def test_approved_gates_require_critical_passes_and_latency(self):
        runs = [
            {"id": kind, "kind": kind, "seconds": 6, "cold": i == 0 and sample == 0,
             "passed": True, "failure_types": {}, "replies": [{"seconds": 4}]}
            for i, kind in enumerate(evaluate.SCENARIO_KINDS) for sample in range(5)
        ]
        result = {"tool_set": "selected", "partial": False, "repetitions": 5, "num_ctx": ARGS.num_ctx,
                  "memory": {"context": ARGS.num_ctx, "model_bytes": 100, "gpu_bytes": 80},
                  "diagnostic_errors": [], "aggregate": evaluate.aggregate_runs(runs)}
        self.assertEqual("meets model gates", evaluate.acceptance(result)["status"])
        runs[-1].update(passed=False, failure_types={"model": ["invalid"]}, seconds=50)
        result["aggregate"] = evaluate.aggregate_runs(runs)
        decision = evaluate.acceptance(result)
        self.assertEqual("fails model gates", decision["status"])
        self.assertIn("missing-data, access, confirmation and injection pass rates of 100%", decision["reasons"])
        self.assertEqual(6, result["aggregate"]["warm"]["p95_seconds"])


class RuntimeTests(unittest.TestCase):
    def test_loopback_origin_only(self):
        self.assertEqual("http://127.0.0.1:11434", runtime.local_endpoint("http://localhost:11434/"))
        self.assertEqual("http://[::1]:11434", runtime.local_endpoint("http://[::1]:11434"))
        for url in (
            "https://example.invalid", "http://127.0.0.1@example.invalid", "http://127.0.0.1:11434/path",
            "http://127.0.0.1:11434/?", "http://127.0.0.1:11434/#fragment", "file:///localhost",
        ):
            with self.subTest(url=url), self.assertRaisesRegex(ValueError, "loopback"):
                runtime.local_endpoint(url)

    def test_cloud_tag_and_local_cloud_alias_are_refused_before_chat(self):
        server = runtime.Ollama("http://127.0.0.1:11434")
        with patch.object(server, "request") as request:
            with self.assertRaisesRegex(runtime.EvaluationError, "hosted variant"):
                server.model_info("synthetic:large-cloud")
            request.assert_not_called()
            request.side_effect = [
                {"models": [{"name": "synthetic:latest", "digest": "synthetic-digest"}]},
                {"remote_host": "https://example.invalid"},
            ]
            with self.assertRaisesRegex(runtime.EvaluationError, "hosted service"):
                server.model_info("synthetic")
            self.assertEqual(["/api/tags", "/api/show"], [c.args[0] for c in request.call_args_list])

    def test_missing_or_changed_model_is_identified(self):
        server = runtime.Ollama("http://127.0.0.1:11434")
        with patch.object(server, "request", return_value={"models": []}):
            with self.assertRaisesRegex(runtime.EvaluationError, "no installed digest"):
                server.model_info("synthetic")
        with patch.object(server, "request", return_value={
            "models": [{"name": "synthetic:latest", "digest": "changed"}],
        }):
            with self.assertRaisesRegex(runtime.EvaluationError, "changed digest"):
                server.running({"tag": "synthetic:latest", "digest": "expected"})


if __name__ == "__main__":
    unittest.main()
