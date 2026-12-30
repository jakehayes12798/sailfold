"""Measure a synthetic model load alongside Sailfold and Jellyfin on the Windows host."""

import argparse
import csv
import datetime
import ipaddress
import json
import math
from pathlib import Path
import subprocess
import threading
import time
import urllib.request
from urllib.parse import urlsplit


def loopback(value):
    url = urlsplit(value)
    try:
        valid = ipaddress.ip_address(url.hostname or "").is_loopback
        port = url.port
    except ValueError:
        valid = False
    if (not valid or url.scheme != "http" or not port or url.username is not None
            or url.path not in ("", "/") or url.query or url.fragment):
        raise argparse.ArgumentTypeError("Use a loopback HTTP origin with an explicit port, such as http://127.0.0.1:11434.")
    return value.rstrip("/")


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def request(origin, path, timeout, body=None):
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())
    data = json.dumps(body).encode() if body is not None else None
    query = urllib.request.Request(origin + path, data, {"Content-Type": "application/json"})
    with opener.open(query, timeout=timeout) as response:
        return json.loads(response.read(1024 * 1024))


def load_model(args):
    description = request(args.ollama, "/api/show", args.timeout, {"model": args.model})
    if description.get("remote_host") or description.get("remote_model"):
        raise ValueError("Ollama reports a hosted model. Pull a local model and rerun.")
    catalog = request(args.ollama, "/api/tags", args.timeout)["models"]
    entry = next((model for model in catalog if model["name"] == args.model), None)
    if entry is None or entry.get("digest") != args.digest:
        raise ValueError("The installed tag does not match the approved digest. Check /api/tags and restore the approved model.")
    started = time.monotonic()
    reply = request(args.ollama, "/api/chat", args.timeout, {
        "model": args.model, "stream": False, "think": args.think,
        "messages": [{"role": "user", "content": "Reply with the word ready."}],
        "options": {"num_ctx": args.context, "num_predict": 64},
    })
    if not reply.get("done") or not reply.get("message", {}).get("content", "").strip():
        raise ValueError("Ollama did not finish the synthetic question with an answer. Check the model and runtime.")
    seconds = round(time.monotonic() - started, 3)
    loaded = request(args.ollama, "/api/ps", args.timeout)["models"]
    model = next((item for item in loaded if item.get("digest") == args.digest), None)
    if model is None or model.get("context_length") != args.context:
        raise ValueError("The approved digest and requested context are not loaded. Check the runtime context and memory.")
    return {"seconds": seconds, "load_seconds": reply.get("load_duration", 0) / 1e9,
            "allocated_bytes": model["size"], "vram_bytes": model["size_vram"]}


def command(*args):
    return subprocess.run(args, capture_output=True, text=True, check=True, timeout=15).stdout


def metrics():
    counters = """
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
    fields = ("index", "memory.used", "memory.total", "temperature.gpu", "power.draw", "utilization.gpu")
    rows = command("nvidia-smi", "--query-gpu=" + ",".join(fields), "--format=csv,noheader,nounits")
    host["gpus"] = [dict(zip(fields, (value.strip() for value in row), strict=True))
                    for row in csv.reader(rows.splitlines()) if row]
    if not host["gpus"]:
        raise ValueError("nvidia-smi did not report a GPU. Check the driver before recording hardware evidence.")
    return host


def sample(args, phase):
    start = time.monotonic()
    if request(args.gateway, "/healthz", args.gateway_limit) != {"status": "ok"}:
        raise ValueError("Sailfold /healthz did not report OK. Check the Gateway before continuing.")
    delay = time.monotonic() - start
    host = metrics()
    failures = []
    if delay > args.gateway_limit:
        failures.append("Sailfold /healthz exceeded the approved latency limit.")
    if host["ram_available_mib"] < args.ram_floor:
        failures.append("Available host RAM fell below the approved floor.")
    for gpu in host["gpus"]:
        index = gpu["index"]
        if float(gpu["temperature.gpu"]) > args.gpu_temp_limit:
            failures.append(f"GPU {index} exceeded the approved temperature limit.")
        if float(gpu["memory.total"]) - float(gpu["memory.used"]) < args.vram_floor:
            failures.append(f"GPU {index} free VRAM fell below the approved floor.")
    return {"phase": phase, "utc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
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
        except (OSError, ValueError, subprocess.SubprocessError) as error:
            report["failures"].append(f"{phase} telemetry failed ({type(error).__name__}). Check Gateway, CIM and nvidia-smi.")

    def during_load():
        while not stop.is_set():
            collect("load")
            stop.wait(args.interval)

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
        report["runtime"] = request(args.ollama, "/api/version", args.timeout)["version"]
        for _ in range(args.replies):
            if report["failures"]:
                break
            report["inference"].append(load_model(args))
    except (OSError, ValueError, KeyError, TypeError) as error:
        detail = str(error) if type(error) is ValueError else type(error).__name__
        report["failures"].append(f"Model readiness or load failed ({detail}). Check local Ollama, context and GPU memory.")
    finally:
        stop.set()
        monitor.join()
    collect("after")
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
    parser.add_argument("--baseline-only", type=int, metavar="SECONDS", help="collect idle samples without starting inference")
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args()
    if args.baseline_only is None and not all((args.model, args.digest, args.context)):
        parser.error("Set --model, --digest and --context for an inference run.")
    numeric = (args.context, args.baseline_only, args.timeout, args.interval, args.replies, args.ram_floor,
               args.vram_floor, args.gpu_temp_limit, args.gateway_limit)
    if any(not math.isfinite(value) or value <= 0 for value in numeric if value is not None):
        parser.error("Requested counts, timeouts and resource limits must be finite and positive.")
    if args.out.exists():
        parser.error("The output file already exists. Choose a fresh path to retain the earlier evidence.")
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
