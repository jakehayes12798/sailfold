"""Loopback-only Ollama requests and measurement metadata for the chat evaluator."""

import csv
import http.client
import ipaddress
import json
import os
import platform
import subprocess
import urllib.error
import urllib.parse
import urllib.request


class EvaluationError(Exception):
    """The evaluator, export or runtime could not complete a measurement."""


class NoRedirect(urllib.request.HTTPRedirectHandler):
    """Reject redirections so a local endpoint cannot relay a request elsewhere."""

    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def local_endpoint(value):
    """Accept one origin on the current machine, with an explicit loopback address."""
    try:
        address = urllib.parse.urlsplit(value)
        host = "127.0.0.1" if address.hostname == "localhost" else address.hostname
        ip = ipaddress.ip_address(host)
        if (
            address.scheme in ("http", "https") and ip.is_loopback and "%" not in host
            and address.username is None and address.path in ("", "/")
            and "?" not in value and "#" not in value
        ):
            authority = f"[{ip}]" if ip.version == 6 else str(ip)
            if address.port is not None:
                authority += f":{address.port}"
            return f"{address.scheme}://{authority}"
    except ValueError:
        pass
    raise ValueError("Use a loopback origin such as http://127.0.0.1:11434 with no path, credentials or query.")


class LocalService:
    """Read JSON from a service on this machine without using proxy settings or HTTP redirects."""

    def __init__(self, endpoint, name):
        self.base = local_endpoint(endpoint)
        self.name = name
        self.opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())

    def request(self, path, body=None, timeout=30):
        """Read a JSON object from a local endpoint, classifying request timeouts separately."""
        data = json.dumps(body).encode() if body is not None else None
        request = urllib.request.Request(self.base + path, data, {"Content-Type": "application/json"})
        where = f"{self.name} {path}"
        try:
            with self.opener.open(request, timeout=timeout) as response:
                result = json.load(response)
        except urllib.error.HTTPError as error:
            # Ollama receives only synthetic inputs here. Keep a bounded, single-line diagnostic.
            detail = ""
            if self.name == "Ollama":
                try:
                    with error:
                        payload = json.loads(error.read(4096))
                    if isinstance(payload, dict) and isinstance(payload.get("error"), str):
                        clean = "".join(char if char.isprintable() else " " for char in payload["error"])
                        detail = " ".join(clean.split())[:300]
                except (ValueError, OSError, http.client.HTTPException):
                    pass
            report = f" Runtime reported: {detail}." if detail else ""
            raise EvaluationError(
                f"{where} returned HTTP {error.code}.{report} Check the named model or runtime setting and rerun."
            ) from error
        except urllib.error.URLError as error:
            if isinstance(error.reason, TimeoutError):
                raise TimeoutError(f"{where} exceeded its request time budget.") from error
            raise EvaluationError(f"{where} is unavailable ({error.reason}). Start the local service and retry.") from error
        except (ValueError, OSError, http.client.HTTPException) as error:
            if isinstance(error, TimeoutError):
                raise
            raise EvaluationError(
                f"{where} did not return a readable JSON response ({type(error).__name__}: {error}). "
                "Check the service and retry."
            ) from error
        if not isinstance(result, dict):
            raise EvaluationError(f"{where} returned a JSON value that was not an object. Check the service and retry.")
        return result


class Ollama(LocalService):
    """Query a local Ollama runtime."""

    def __init__(self, endpoint):
        super().__init__(endpoint, "Ollama")

    def models(self, path):
        """Return the "models" list of a runtime reply, naming the reply that lacks it."""
        entries = self.request(path).get("models")
        if not isinstance(entries, list):
            raise EvaluationError(f"Ollama {path} reply has no \"models\" list. Check the Ollama version and retry.")
        return entries

    def version(self):
        """Return the runtime's version, naming the reply that lacks it."""
        version = self.request("/api/version").get("version")
        if not isinstance(version, str):
            raise EvaluationError("Ollama /api/version reply has no \"version\" text. Check the Ollama version and retry.")
        return version

    def model_info(self, model):
        """Identify a downloaded candidate by installed tag and full digest before sending any chat."""
        tag = model.rsplit("/", 1)[-1]
        if tag.casefold().endswith((":cloud", "-cloud")):
            raise EvaluationError(f"Model {model} is a hosted variant. Choose an installed local model.")
        installed_tag = model if ":" in tag else model + ":latest"
        installed = next(
            (entry for entry in self.models("/api/tags") if entry.get("name") == installed_tag), None
        )
        if not installed or not installed.get("digest"):
            raise EvaluationError(f"Model {installed_tag} has no installed digest. Check the local tags with ollama list.")
        detail = self.request("/api/show", {"model": installed_tag})
        if detail.get("remote_model") or detail.get("remote_host") or installed.get("remote_model") or installed.get("remote_host"):
            raise EvaluationError(f"Model {installed_tag} routes to a hosted service. Choose an installed local model.")
        if "tools" not in detail.get("capabilities", []):
            raise EvaluationError(f"Model {installed_tag} does not advertise tool calling. Choose a local model with tool support.")
        return {
            "tag": installed_tag, "digest": installed["digest"], "disk_bytes": installed.get("size"),
            "quantization": detail.get("details", {}).get("quantization_level"),
            "parameter_size": detail.get("details", {}).get("parameter_size"),
        }

    def running(self, model):
        """Find the resident model, including when Ollama reports its original tag."""
        entries = self.models("/api/ps")
        named = next((entry for entry in entries if entry.get("name") == model["tag"]), None)
        if named is not None and named.get("digest") != model["digest"]:
            raise EvaluationError(f"Model {model['tag']} changed digest during evaluation. Pin the tag and rerun.")
        loaded = named or next((entry for entry in entries if entry.get("digest") == model["digest"]), None)
        if loaded is None:
            return None
        size, gpu = loaded.get("size"), loaded.get("size_vram")
        return {
            "model_bytes": size, "gpu_bytes": gpu, "context": loaded.get("context_length"),
            "cpu_bytes": size - gpu if isinstance(size, int) and isinstance(gpu, int) else None,
        }


def nvidia_smi(fields):
    """Return one row of text per GPU for the requested nvidia-smi query fields."""
    output = subprocess.run(
        ["nvidia-smi", "--query-gpu=" + ",".join(fields), "--format=csv,noheader,nounits"],
        capture_output=True, text=True, check=True, timeout=10,
    ).stdout
    return [dict(zip(fields, row, strict=True)) for row in csv.reader(output.splitlines(), skipinitialspace=True) if row]


def gpu_memory():
    """Record NVIDIA driver, model and memory readings for each GPU without serial numbers."""
    try:
        rows = nvidia_smi(("index", "name", "driver_version", "memory.used", "memory.total"))
        return [
            {"index": int(row["index"]), "name": row["name"], "driver": row["driver_version"],
             "used_mib": int(row["memory.used"]) if row["memory.used"].isdecimal() else None,
             "total_mib": int(row["memory.total"]) if row["memory.total"].isdecimal() else None}
            for row in rows
        ]
    except (OSError, subprocess.SubprocessError, ValueError):
        return []


def host_info():
    """Record host configuration without machine or account names."""
    ram_bytes = None
    if platform.system() == "Windows":
        try:
            result = subprocess.run(
                ["powershell.exe", "-NoProfile", "-Command",
                 "(Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory"],
                capture_output=True, text=True, check=True, timeout=10,
            )
            ram_bytes = int(result.stdout.strip())
        except (OSError, subprocess.SubprocessError, ValueError):
            pass
    elif hasattr(os, "sysconf"):
        try:
            ram_bytes = os.sysconf("SC_PAGE_SIZE") * os.sysconf("SC_PHYS_PAGES")
        except (OSError, ValueError):
            pass
    return {
        "os": platform.system(), "os_version": platform.version(), "machine": platform.machine(),
        "cpu": platform.processor(), "logical_cpus": os.cpu_count(), "ram_bytes": ram_bytes,
        "python_version": platform.python_version(),
    }
