"""Measure a synthetic model load alongside Sailfold and Jellyfin on the Windows host."""

import argparse
import datetime
import json
import math
from pathlib import Path
import subprocess
import threading
import time

from runtime import EvaluationError, LocalService, Ollama, local_endpoint, nvidia_smi


def loopback(value):
    """Check a loopback origin while the arguments are parsed."""
    try:
        return local_endpoint(value)
    except ValueError as error:
        raise argparse.ArgumentTypeError(str(error)) from error


def load_model(args):
    """Ask the approved local model one synthetic question and record its allocation."""
    server = Ollama(args.ollama)
    model = server.model_info(args.model)
    if model["digest"] != args.digest:
        raise ValueError("The installed tag does not match the approved digest. Check /api/tags and restore the approved model.")
    started = time.monotonic()
    reply = server.request("/api/chat", {
        "model": model["tag"], "stream": False, "think": args.think,
        "messages": [{"role": "user", "content": "Reply with the word ready."}],
        "options": {"num_ctx": args.context, "num_predict": args.num_predict},
    }, args.timeout)
    if not reply.get("done") or not reply.get("message", {}).get("content", "").strip():
        raise ValueError(
            f"Ollama did not finish the synthetic question with an answer (done_reason {reply.get('done_reason')!r}, "
            f"num_predict {args.num_predict}). Raise --num-predict if the reply ran out of tokens, else check the model."
        )
    seconds = round(time.monotonic() - started, 3)
    placement = server.running(model)
    if placement is None or placement["context"] != args.context:
        found = "no loaded model" if placement is None else f"context {placement['context']}"
        raise ValueError(
            f"Expected the approved model at context {args.context}, but Ollama reports {found}. "
            "Check the runtime context and memory."
        )
    return {"seconds": seconds, "load_seconds": reply.get("load_duration", 0) / 1e9,
            "allocated_bytes": placement["model_bytes"], "vram_bytes": placement["gpu_bytes"]}


def command(*args):
    return subprocess.run(args, capture_output=True, text=True, check=True, timeout=15).stdout


def metrics():
    counters = """
    $ErrorActionPreference = 'Stop'
    $cpu = Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'"
    $ram = Get-CimInstance Win32_PerfFormattedData_PerfOS_Memory
    $disk = Get-CimInstance Win32_PerfFormattedData_PerfDisk_PhysicalDisk -Filter "Name='_Total'"
    [ordered]@{cpu_percent=$cpu.PercentProcessorTime; ram_available_mib=$ram.AvailableMBytes;
      disk_bytes_per_sec=$disk.DiskBytesPersec; disk_queue_length=$disk.CurrentDiskQueueLength} |
      ConvertTo-Json -Compress
    """
    host = json.loads(command("powershell.exe", "-NoProfile", "-NonInteractive", "-Command", counters))
    if any(value is None for value in host.values()):
        raise ValueError("Windows performance counters are missing. Check CIM access before running this smoke test.")
    host["gpus"] = nvidia_smi(("index", "memory.used", "memory.total", "temperature.gpu", "power.draw", "utilization.gpu"))
    if not host["gpus"]:
        raise ValueError("nvidia-smi did not report a GPU. Check the driver before recording hardware evidence.")
    return host


def cause(error):
    """Describe a failure for the local report, including what a failed command wrote to stderr."""
    detail = f"{type(error).__name__}: {error}"
    stderr = getattr(error, "stderr", None)
    if isinstance(stderr, str) and stderr.strip():
        detail += f" stderr: {stderr.strip()[-500:]}"
    return detail


def sample(args, phase):
    # Sample host pressure before the Gateway probe can block on a slow or unavailable process.
    sampled_at = datetime.datetime.now(datetime.timezone.utc).isoformat()
    host = metrics()
    # Allow a slow Gateway reply to finish so its latency can be measured.
    wait = max(30, args.gateway_limit * 2)
    failures = []
    start = time.monotonic()
    # A Gateway failure is recorded, not raised, so the host readings taken while it fails are kept.
    try:
        health = LocalService(args.gateway, "Sailfold Gateway").request("/healthz", timeout=wait)
        if health != {"status": "ok"}:
            failures.append(f"Sailfold /healthz reported {health} instead of OK. Check the Gateway before continuing.")
    except (EvaluationError, OSError) as error:
        failures.append(f"Sailfold /healthz failed ({cause(error)}). Check the Gateway before continuing.")
    delay = time.monotonic() - start
    recovery = "Stop the synthetic load and follow Recover and sign off in docs/guardianai-hardware-verification.md."
    if delay > args.gateway_limit:
        failures.append(
            f"Sailfold /healthz took {delay:.3f} s and exceeded the approved latency limit of "
            f"{args.gateway_limit:g} s. {recovery}"
        )
    available_ram = host["ram_available_mib"]
    if available_ram < args.ram_floor:
        failures.append(f"Available host RAM was {available_ram} MiB, below the {args.ram_floor} MiB floor. {recovery}")
    for gpu in host["gpus"]:
        index = gpu["index"]
        temperature = float(gpu["temperature.gpu"])
        if temperature > args.gpu_temp_limit:
            failures.append(
                f"GPU {index} temperature was {temperature:g} °C, above the {args.gpu_temp_limit:g} °C limit. {recovery}"
            )
        free_vram = float(gpu["memory.total"]) - float(gpu["memory.used"])
        if free_vram < args.vram_floor:
            failures.append(f"GPU {index} free VRAM was {free_vram:g} MiB, below the {args.vram_floor} MiB floor. {recovery}")
    return {"phase": phase, "utc": sampled_at,
            "gateway_seconds": round(delay, 3), "host": host, "failures": failures}


def run(args):
    report = {"model": args.model, "digest": args.digest, "context": args.context, "think": args.think,
              "limits": {key: getattr(args, key) for key in
                         ("ram_floor", "vram_floor", "gpu_temp_limit", "gateway_limit")},
              "runtime": None, "samples": [], "inference": [], "failures": []}
    stop = threading.Event()

    def collect(phase):
        try:
            result = sample(args, phase)
            report["samples"].append(result)
            report["failures"].extend(result["failures"])
        # Anything escaping here would end the monitor thread silently and let the run pass.
        except Exception as error:
            report["failures"].append(f"{phase} telemetry failed ({cause(error)}). Check Gateway, CIM and nvidia-smi.")

    def during_load():
        while not stop.is_set():
            collect("load")
            stop.wait(args.interval)

    try:
        baseline_seconds = args.baseline_only
        baseline_end = time.monotonic() + (baseline_seconds or 0)
        collect("baseline")
        if baseline_seconds is not None:
            while not report["failures"] and (remaining := baseline_end - time.monotonic()) > 0:
                time.sleep(min(remaining, args.interval))
                collect("baseline")
            return report
        if report["failures"]:
            return report
        monitor = threading.Thread(target=during_load)
        monitor.start()
        try:
            report["runtime"] = Ollama(args.ollama).request("/api/version", timeout=args.timeout)["version"]
            for _ in range(args.replies):
                if report["failures"]:
                    break
                report["inference"].append(load_model(args))
        except Exception as error:
            report["failures"].append(f"Model readiness or load failed ({cause(error)}). Check local Ollama, context and GPU memory.")
        finally:
            stop.set()
            monitor.join()
        collect("after")
    except KeyboardInterrupt:
        report["failures"].append(
            "The operator cancelled the smoke test. Follow Recover and sign off in "
            "docs/guardianai-hardware-verification.md before restarting the synthetic load."
        )
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--ollama", default="http://127.0.0.1:11434", type=loopback)
    parser.add_argument("--gateway", required=True, type=loopback)
    parser.add_argument("--model", help="exact model tag from /api/tags")
    parser.add_argument("--digest", help="exact approved digest from /api/tags")
    parser.add_argument("--context", type=int)
    parser.add_argument("--think", action="store_true")
    parser.add_argument("--ram-floor", required=True, type=int, help="minimum free host RAM in MiB")
    parser.add_argument("--vram-floor", required=True, type=int, help="minimum free VRAM per GPU in MiB")
    parser.add_argument("--gpu-temp-limit", required=True, type=float, help="maximum GPU temperature in Celsius")
    parser.add_argument("--gateway-limit", required=True, type=float, help="maximum /healthz latency in seconds")
    parser.add_argument("--timeout", type=int, default=120)
    parser.add_argument("--interval", type=float, default=2)
    parser.add_argument("--replies", type=int, default=5)
    parser.add_argument("--num-predict", type=int, default=2048, help="cap on tokens per reply, thinking included")
    parser.add_argument("--baseline-only", type=int, metavar="SECONDS", help="collect idle samples without starting inference")
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args()
    if args.baseline_only is None and not all((args.model, args.digest, args.context)):
        parser.error("Set --model, --digest and --context for an inference run.")
    numeric = (args.context, args.baseline_only, args.timeout, args.interval, args.replies, args.num_predict,
               args.ram_floor,
               args.vram_floor, args.gpu_temp_limit, args.gateway_limit)
    if any(not math.isfinite(value) or value <= 0 for value in numeric if value is not None):
        parser.error("Requested counts, timeouts and resource limits must be finite and positive.")
    if args.out.exists():
        parser.error("The output file already exists. Choose a fresh path to retain the earlier evidence.")
    try:
        args.out.parent.mkdir(parents=True, exist_ok=True)
    except OSError as error:
        parser.error(f"Cannot create the folder for --out ({error}). Choose a writable path.")
    report = run(args)
    with args.out.open("x", encoding="utf-8") as output:
        json.dump(report, output, indent=2)
        output.write("\n")
    for failure in dict.fromkeys(report["failures"]):
        print(failure)
    print(f"Wrote synthetic smoke measurements to {args.out}.")
    return int(bool(report["failures"]))


if __name__ == "__main__":
    raise SystemExit(main())
