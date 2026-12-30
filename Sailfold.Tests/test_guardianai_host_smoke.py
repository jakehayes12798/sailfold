"""Checks for the hardware smoke runner without Windows, Ollama or an NVIDIA GPU."""

import argparse
from pathlib import Path
import sys
from types import SimpleNamespace
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).parents[1] / "scripts" / "chat-eval"))
import host_smoke


class HostSmokeTests(unittest.TestCase):
    def setUp(self):
        self.args = SimpleNamespace(ollama="http://127.0.0.1:11434", gateway="http://127.0.0.1:5100",
                                    timeout=10, model="synthetic:local", digest="test-digest", context=4096,
                                    think=False, ram_floor=1024, vram_floor=256, gpu_temp_limit=80,
                                    gateway_limit=1, interval=1, replies=1, baseline_only=None)

    def test_only_literal_loopback_origins_are_allowed(self):
        self.assertEqual(host_smoke.loopback("http://[::1]:11434/"), "http://[::1]:11434")
        for url in ("http://example.test:11434", "http://localhost:11434", "http://127.0.0.1",
                    "http://someone@127.0.0.1:11434", "http://127.0.0.1:11434/path"):
            with self.subTest(origin=url), self.assertRaises(argparse.ArgumentTypeError):
                host_smoke.loopback(url)

    def test_cloud_or_wrong_digest_stops_before_sending_a_question(self):
        for replies in ([{"remote_model": "elsewhere"}], [{}, {"models": [{"name": self.args.model,
                                                                           "digest": "wrong"}]}]):
            with self.subTest(replies=replies), patch.object(host_smoke, "request", side_effect=replies) as call:
                with self.assertRaises(ValueError):
                    host_smoke.load_model(self.args)
                self.assertEqual(call.call_count, len(replies))

    def test_exact_loaded_context_is_required_and_memory_is_recorded(self):
        loaded = {"digest": self.args.digest, "context_length": 4096, "size": 100, "size_vram": 60}
        replies = [{}, {"models": [{"name": self.args.model, "digest": self.args.digest}]},
                   {"done": True, "message": {"content": "ready"}, "load_duration": 1_000_000_000},
                   {"models": [loaded]}]
        with patch.object(host_smoke, "request", side_effect=replies):
            self.assertEqual(host_smoke.load_model(self.args)["vram_bytes"], 60)
        loaded["context_length"] = 2048
        with patch.object(host_smoke, "request", side_effect=replies), self.assertRaisesRegex(ValueError, "context"):
            host_smoke.load_model(self.args)

    def test_ram_vram_and_temperature_pressure_are_distinct_failures(self):
        readings = {"ram_available_mib": 100, "gpus": [{"index": "0", "temperature.gpu": "90",
                                                       "memory.total": "4096", "memory.used": "4050"}]}
        with patch.object(host_smoke, "request", return_value={"status": "ok"}):
            with patch.object(host_smoke, "metrics", return_value=readings):
                result = host_smoke.sample(self.args, "load")
        self.assertEqual(len(result["failures"]), 3)
        self.assertIn("RAM", result["failures"][0])
        self.assertIn("temperature", result["failures"][1])
        self.assertIn("VRAM", result["failures"][2])

    def test_model_load_failure_leaves_an_evidence_report(self):
        with patch.object(host_smoke, "sample", return_value={"failures": []}):
            with patch.object(host_smoke, "request", return_value={"version": "test"}):
                with patch.object(host_smoke, "load_model", side_effect=OSError):
                    report = host_smoke.run(self.args)
        self.assertEqual(report["runtime"], "test")
        self.assertEqual(report["inference"], [])
        self.assertIn("Model readiness or load failed", report["failures"][0])
