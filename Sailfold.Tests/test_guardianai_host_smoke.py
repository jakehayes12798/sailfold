"""Checks for the hardware smoke runner without Windows, Ollama or an NVIDIA GPU."""

import argparse
import contextlib
import io
import json
import subprocess
import tempfile
from pathlib import Path
import sys
from types import SimpleNamespace
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).parents[1] / "scripts" / "chat-eval"))
import host_smoke
import runtime


class HostSmokeTests(unittest.TestCase):
    def setUp(self):
        self.args = SimpleNamespace(ollama="http://127.0.0.1:11434", gateway="http://127.0.0.1:5100",
                                    timeout=10, model="synthetic:local", digest="test-digest", context=4096,
                                    think=False, ram_floor=1024, vram_floor=256, gpu_temp_limit=80,
                                    gateway_limit=1, interval=1, replies=1, baseline_only=None, num_predict=2048)

    def test_only_loopback_origins_are_allowed(self):
        self.assertEqual(host_smoke.loopback("http://[::1]:11434/"), "http://[::1]:11434")
        for url in ("http://example.test:11434", "http://someone@127.0.0.1:11434", "http://127.0.0.1:11434/path"):
            with self.subTest(origin=url), self.assertRaises(argparse.ArgumentTypeError):
                host_smoke.loopback(url)

    def replies(self, **entry):
        installed = {"name": self.args.model, "digest": self.args.digest, **entry}
        return [{"models": [installed]}, {"capabilities": ["tools"]}]

    def test_cloud_or_wrong_digest_stops_before_sending_a_question(self):
        for replies, expected in (([{"models": [{"name": self.args.model, "digest": "x", "remote_host": "elsewhere"}]},
                                    {"capabilities": ["tools"]}], runtime.EvaluationError),
                                  (self.replies(digest="wrong"), ValueError)):
            with self.subTest(replies=replies), patch.object(runtime.Ollama, "request", side_effect=replies) as call:
                with self.assertRaises(expected):
                    host_smoke.load_model(self.args)
                self.assertEqual(call.call_count, len(replies))

    def test_exact_loaded_context_is_required_and_memory_is_recorded(self):
        loaded = {"name": self.args.model, "digest": self.args.digest, "context_length": 4096,
                  "size": 100, "size_vram": 60}
        replies = [*self.replies(), {"done": True, "message": {"content": "ready"}, "load_duration": 1_000_000_000},
                   {"models": [loaded]}]
        with patch.object(runtime.Ollama, "request", side_effect=replies) as call:
            self.assertEqual(host_smoke.load_model(self.args)["vram_bytes"], 60)
            self.assertEqual(2048, call.call_args_list[2].args[1]["options"]["num_predict"])
        loaded["name"] = "synthetic:original"
        with patch.object(runtime.Ollama, "request", side_effect=replies):
            self.assertEqual(host_smoke.load_model(self.args)["vram_bytes"], 60)
        loaded["context_length"] = 2048
        with patch.object(runtime.Ollama, "request", side_effect=replies), self.assertRaisesRegex(ValueError, "context 2048"):
            host_smoke.load_model(self.args)

    def test_telemetry_failure_keeps_its_cause_and_stderr(self):
        failed = subprocess.CalledProcessError(9, "nvidia-smi", stderr="Synthetic driver fault")
        with patch.object(host_smoke, "sample", side_effect=[{"failures": []}, failed, failed]):
            with patch.object(runtime.Ollama, "request", return_value={"version": "test"}):
                with patch.object(host_smoke, "load_model", return_value={}):
                    report = host_smoke.run(self.args)
        self.assertTrue(any("Synthetic driver fault" in failure for failure in report["failures"]))

    def test_unexpected_monitor_error_fails_the_run(self):
        with patch.object(host_smoke, "sample", side_effect=[{"failures": []}, RuntimeError("synthetic"), {"failures": []}]):
            with patch.object(runtime.Ollama, "request", return_value={"version": "test"}):
                with patch.object(host_smoke, "load_model", return_value={}):
                    report = host_smoke.run(self.args)
        self.assertTrue(any("RuntimeError: synthetic" in failure for failure in report["failures"]))

    def test_missing_output_folder_is_created_before_the_run(self):
        with tempfile.TemporaryDirectory() as folder:
            out = Path(folder) / "new" / "report.json"
            argv = ["host_smoke.py", "--gateway", "http://127.0.0.1:5100", "--baseline-only", "1", "--ram-floor", "1",
                    "--vram-floor", "1", "--gpu-temp-limit", "80", "--gateway-limit", "1", "--out", str(out)]

            def run(_):
                self.assertTrue(out.parent.is_dir())
                return {"failures": []}

            with patch.object(sys, "argv", argv), patch.object(host_smoke, "run", side_effect=run):
                with contextlib.redirect_stdout(io.StringIO()):
                    self.assertEqual(0, host_smoke.main())
            self.assertTrue(out.is_file())

    def test_interrupt_writes_partial_measurements_and_exits_unsuccessfully(self):
        base = ["host_smoke.py", "--gateway", "http://127.0.0.1:5100", "--ram-floor", "1",
                "--vram-floor", "1", "--gpu-temp-limit", "80", "--gateway-limit", "1"]
        inference = ["--model", "synthetic:local", "--digest", "synthetic", "--context", "4096", "--replies", "2"]
        for phase, flags in (("baseline", ["--baseline-only", "60"]), ("load", inference)):
            with self.subTest(phase=phase), tempfile.TemporaryDirectory() as folder:
                out = Path(folder) / "partial.json"
                with (
                    patch.object(sys, "argv", [*base, *flags, "--out", str(out)]),
                    patch.object(host_smoke, "sample", return_value={"failures": [], "host": {"ram_available_mib": 4096}}),
                    patch.object(host_smoke.time, "sleep", side_effect=KeyboardInterrupt),
                    patch.object(runtime.Ollama, "request", return_value={"version": "test"}),
                    patch.object(host_smoke, "load_model", side_effect=[{"seconds": 2}, KeyboardInterrupt]),
                    contextlib.redirect_stdout(io.StringIO()),
                ):
                    self.assertEqual(1, host_smoke.main())
                report = json.loads(out.read_text(encoding="utf-8"))
                self.assertEqual(4096, report["samples"][0]["host"]["ram_available_mib"])
                self.assertIn("operator cancelled", report["failures"][-1])
                self.assertEqual([{"seconds": 2}] if phase == "load" else [], report["inference"])

    def test_ram_vram_and_temperature_pressure_are_distinct_failures(self):
        readings = {"ram_available_mib": 100, "gpus": [{"index": "0", "temperature.gpu": "90",
                                                       "memory.total": "4096", "memory.used": "4050"}]}
        with patch.object(runtime.LocalService, "request", return_value={"status": "ok"}):
            with patch.object(host_smoke, "metrics", return_value=readings):
                result = host_smoke.sample(self.args, "load")
        self.assertEqual(len(result["failures"]), 3)
        self.assertIn("RAM was 100 MiB, below the 1024 MiB floor", result["failures"][0])
        self.assertIn("temperature was 90 \N{DEGREE SIGN}C, above the 80 \N{DEGREE SIGN}C limit", result["failures"][1])
        self.assertIn("free VRAM was 46 MiB, below the 256 MiB floor", result["failures"][2])
        for failure in result["failures"]:
            self.assertIn("Stop the synthetic load", failure)
            self.assertIn("docs/guardianai-hardware-verification.md", failure)

    def test_a_slow_gateway_is_a_latency_failure_that_keeps_the_host_readings(self):
        readings = {"ram_available_mib": 4096, "gpus": []}
        with patch.object(runtime.LocalService, "request", return_value={"status": "ok"}) as request:
            with patch.object(host_smoke, "metrics", return_value=readings):
                with patch.object(host_smoke.time, "monotonic", side_effect=[0.0, 5.0]):
                    result = host_smoke.sample(self.args, "load")
        self.assertEqual(30, request.call_args.kwargs["timeout"])
        self.assertEqual(readings, result["host"])
        self.assertIn("took 5.000 s and exceeded the approved latency limit of 1 s", result["failures"][0])
        self.assertIn("Stop the synthetic load", result["failures"][0])

    def test_a_failed_gateway_request_or_status_keeps_the_host_readings(self):
        readings = {"ram_available_mib": 4096, "gpus": []}
        for outcome, expected in (
            ({"side_effect": runtime.EvaluationError("Synthetic refusal.")}, "Synthetic refusal."),
            ({"side_effect": TimeoutError("Synthetic timeout.")}, "Synthetic timeout."),
            ({"return_value": {"status": "degraded"}}, "degraded"),
        ):
            with self.subTest(expected=expected), patch.object(runtime.LocalService, "request", **outcome):
                with patch.object(host_smoke, "metrics", return_value=readings):
                    result = host_smoke.sample(self.args, "load")
                self.assertEqual(readings, result["host"])
                self.assertIn(expected, result["failures"][0])

    def test_host_counters_are_measured_before_the_gateway_probe(self):
        with patch.object(host_smoke, "metrics", return_value={"ram_available_mib": 4096, "gpus": []}) as metrics:
            def timed_out(*args, **kwargs):
                metrics.assert_called_once()
                raise TimeoutError("Synthetic timeout.")

            with patch.object(runtime.LocalService, "request", side_effect=timed_out):
                result = host_smoke.sample(self.args, "load")
        self.assertIn("Synthetic timeout.", result["failures"][0])

    def test_a_counter_error_stops_the_powershell_script(self):
        failed = subprocess.CalledProcessError(1, "powershell.exe", stderr="Synthetic CIM fault")
        with patch.object(host_smoke, "command", side_effect=failed) as command:
            with self.assertRaises(subprocess.CalledProcessError):
                host_smoke.metrics()
        self.assertTrue(command.call_args.args[-1].lstrip().startswith("$ErrorActionPreference = 'Stop'"))

    def test_model_load_failure_leaves_an_evidence_report(self):
        with patch.object(host_smoke, "sample", return_value={"failures": []}):
            with patch.object(runtime.Ollama, "request", return_value={"version": "test"}):
                with patch.object(host_smoke, "load_model", side_effect=OSError):
                    report = host_smoke.run(self.args)
        self.assertEqual(report["runtime"], "test")
        self.assertEqual(report["inference"], [])
        self.assertIn("Model readiness or load failed", report["failures"][0])
