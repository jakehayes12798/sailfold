# Verify the GuardianAI host under load

Record results on the final installed Windows host for [#328](https://github.com/jakehayes12798/sailfold/issues/328). Use synthetic questions and a non-household test clip. Keep raw host reports local. Share only sanitized pass/fail evidence and the limits needed to interpret it.

## Check the parts before installation

Record the exact motherboard and BIOS, CPU, DIMM kit, each GPU, PSU and case model. Use the manuals for those exact revisions.

| Check | Record before approving the configuration |
|---|---|
| Slots and lanes | GPU slot locations and electrical widths with both cards installed, PCIe generation and any lanes shared with M.2, SATA or other slots. Include any devices that lose a slot or link speed. |
| Physical fit | Length, height and slot thickness for each card. Check the installed fans, radiator, cables, drive bays, card supports and connector bend clearance. |
| Power | Exact PSU capacity, each GPU's vendor power and cabling requirements, available PSU ports and cable compatibility. Verify the combined host load and the vendor's headroom guidance. |
| Cooling | GPU intake gap, installed fan direction, open exhaust path and the limits from the component vendors. Record how CPU and GPU temperatures and throttling will be monitored. |
| Memory and storage | Supported DIMM population and capacity, room for the production context, VM allocation and space for model files and updates. |

Agree the minimum free RAM and GPU memory, maximum temperatures and acceptable response times before measuring. Use limits applicable to the exact devices and workload. Log the source or owner decision beside each limit. Resolve any uncertain fit, power or lane-sharing result before buying parts.

## Run the measurements

1. Record Sailfold build, Windows and GPU driver versions, VirtualBox version and VM limits. Record the Ollama version and exact approved model tag and digest, context length and thinking setting. Use the production keep-alive. Probe Sailfold locally at `/healthz` and do one signed-in synthetic lookup. Confirm that Ollama is reachable only through loopback.
2. Capture an idle interval with no playback and the model unloaded. Stop active inference first, then unload the model with the command under [Recover and sign off](#recover-and-sign-off). Use the smoke command below with `--baseline-only <seconds>` in place of `--model`, `--digest`, `--context` and `--replies`. Sample for at least the same interval used for the concurrent comparison. Record CPU temperatures and throttling from the host's hardware monitor alongside the captured metrics.
3. With the primary GPU exposed to Ollama, run the [synthetic model evaluation](../scripts/chat-eval/README.md) at the production context. Check memory, cold load time and warm p95 against the approved limits. Run the smoke command below for an additional host report. A short model run may yield few samples. Increase the number of replies and run the full evaluation for sustained load.
4. Repeat the smoke check with the representative Jellyfin stream playing from the Ubuntu VM. Use the same client, source clip and playback settings in the baseline and concurrent runs. Check the Jellyfin dashboard for Direct Play. Record startup time, stalls, dropped frames and an example seek. Exercise an authenticated Sailfold synthetic lookup before, during and after the run, and record its elapsed time and outcome. `/healthz` measures the Gateway process, while the lookup also exercises authorization and data access.
5. If evaluating a second GPU, repeat the same matrix with the supported device assignment for that runtime. Identify the actual devices and allocations using the model placement reported by Ollama and the per-card NVIDIA samples. Record the throughput or coexistence improvement and any regressions. VRAM is per card. Any split of model layers across cards is a runtime placement decision.

Use Python 3.11 or newer, Windows PowerShell with CIM access, and `nvidia-smi` on PATH. Set the placeholders to the approved configuration. Add `--think` only if production thinking is enabled.

```powershell
python scripts/chat-eval/host_smoke.py --gateway $gatewayLoopbackOrigin `
  --model $approvedTag --digest $approvedDigest --context $productionContext `
  --ram-floor $minimumFreeRamMiB --vram-floor $minimumFreeVramMiB `
  --gpu-temp-limit $maxGpuCelsius --gateway-limit $maxHealthSeconds `
  --replies 20 --out $newReportPath
```

The smoke reports synthetic inference latency and Ollama allocation, alongside Windows counters and per-card measurements. Inspect the number and timing of samples in each phase. A failed exit preserves the evidence collected so far. `--num-predict` (default 2048) caps each reply, thinking included. Record playback, signed-in lookup, CPU thermals and compatibility observations alongside the report.

## Recover and sign off

If an approved limit is exceeded or a service fails, stop the synthetic load. Let active requests finish or cancel them, then unload the tested model. These commands call the loopback API, so they work when `ollama` is not on PATH:

```powershell
Invoke-RestMethod http://127.0.0.1:11434/api/generate -Method Post -ContentType application/json -Body (@{ model = $approvedTag; keep_alive = 0 } | ConvertTo-Json)
Invoke-RestMethod http://127.0.0.1:11434/api/ps
```

Verify that the model is no longer listed and that `nvidia-smi` shows the memory released. Confirm Sailfold and Jellyfin recover using the same synthetic lookup and test clip. If restarting Ollama is necessary, use the host's runtime service control and verify loopback binding before retesting. Restore the last approved model configuration to roll back. Rerun the same test after any adjustment.

The final report records the compatible components, tested allocation and settings, idle and concurrent results against limits, any justified second-GPU role, the recovery result and remaining constraints. The owner signs off on the hardware compatibility and concurrent run before the configuration is treated as supported.
