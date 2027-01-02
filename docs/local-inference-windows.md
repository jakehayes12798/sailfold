# Operate local inference on Windows

The Gateway uses Ollama at `http://127.0.0.1:11434`. Install and evaluate a candidate with synthetic data before putting its tag into the Gateway. Keep the model API out of Tailscale Serve, Funnel, router forwarding and other proxies. Only the Gateway's existing application routes belong in the household's public endpoint.

## Provision Ollama

1. Check the [Ollama Windows requirements](https://docs.ollama.com/windows) and [GPU compatibility](https://docs.ollama.com/gpu) for the chosen release and hardware. Install the GPU vendor's supported driver and reboot. For NVIDIA, run `nvidia-smi` to confirm the driver sees the intended GPU. Allow space for the binaries, the new model and the previous model used for rollback.
2. Use a stable release at or above 0.17.0, the provisioning baseline that supports `OLLAMA_NO_CLOUD`. Download the standalone `ollama-windows-amd64.zip` for the chosen version from [Ollama releases](https://github.com/ollama/ollama/releases). Follow the Windows requirements for additional archives for the selected GPU, and download `sha256sum.txt` from the same release. Record the release and archive checksums. Quit any Ollama tray app before installing and turn off its startup entry so it cannot take port 11434 after reboot.
3. Open an elevated PowerShell session in the repository. Use the actual release number without the leading `v`. In the commands below, set `$archive` to the downloaded ZIP and `$version` to the chosen release. Add any required GPU add-on ZIP for that release to `-Archive`, separated by a comma. `Install` checks every archive against `sha256sum.txt` and extracts into a fresh version directory only when all of them match. It refuses a directory it did not extract, and refuses `-Archive` for a version that is already extracted: run `Stop` if the task exists, remove that version's folder and install again to add an archive. The account running `Install` and Local Service can read and run the binaries but not change them. If startup fails, `Install` restores the prior boot task on an upgrade or removes the failed registration on a first install. The error gives the path to a local startup diagnostic under `%ProgramData%\SailfoldOllama`. The checksum file comes from the same release, so it catches a damaged or altered download, not a compromised release.

   ```powershell
   $version = '0.17.0'
   $downloads = Join-Path $env:USERPROFILE 'Downloads'
   $archive = Join-Path $downloads 'ollama-windows-amd64.zip'
   $checksums = Join-Path $downloads 'sha256sum.txt'
   .\scripts\manage-local-inference.ps1 Install -RuntimeVersion $version -Archive $archive -ChecksumFile $checksums
   ```

The task is called `Sailfold local inference`. It starts at boot under the Windows Local Service account and its launcher restarts an exited runtime up to three times at one-minute intervals. A run of ten minutes or more restores all three. `Stop`, `Restart` and `Install` also end any process still running from `%ProgramFiles%\SailfoldOllama`. It binds IPv4 loopback, disables cloud features and runs one inference request at a time. It uses `%ProgramData%\SailfoldOllama\models` for downloaded weights. Every successful inference keeps the model resident for up to five minutes of inactivity by default. Pass `-KeepAliveSeconds` to `Install` to set a measured value from 10 to 600 seconds. The task loads the model on the first request and starts without a loaded model after a restart.

The task discards Ollama's console output and disables debug logging. The commands below expose task result codes, HTTP status, model identity, timings and memory counters without printing questions, answers or lookup results. Use synthetic-only inference while collecting deeper runtime diagnostics.

## Download and verify a candidate

Use the candidate tag from the [evaluation plan](../scripts/chat-eval/README.md). These commands use an example tag and context. Set `-ContextLength`, `-TimeoutSeconds` and `-Think:$false` on `Warmup` to match the evaluated settings when they differ from the defaults. The download contacts the Ollama model registry to obtain weights. The subsequent checks call only the loopback runtime.

```powershell
$candidate = 'qwen3.5:4b'
.\scripts\manage-local-inference.ps1 Pull -Model $candidate
.\scripts\manage-local-inference.ps1 Check -Model $candidate
.\scripts\manage-local-inference.ps1 Warmup -Model $candidate -ContextLength 16384 -TimeoutSeconds 120 |
    ConvertTo-Json
```

`Check` distinguishes an unavailable runtime, a missing model, an installed but unloaded model, and a resident model. It requires Ollama to confirm cloud features are disabled, and refuses a hosted model, a digest mismatch and a model without tool support. `Warmup` sends a fixed synthetic prompt and checks that inference finishes and the model remains resident at the requested context. It reports the model digest, version, quantization, model bytes, loaded bytes, VRAM bytes and synthetic duration. A large cold load can take longer than a resident request. Zero VRAM indicates CPU placement. Compare placement and peak usage against the final host budget before approving a model.

Keep each approved digest under a new local tag, separate from the mutable registry tag. After approval, fill in the full digest from the decision report. Give each approval a distinct tag, such as `sailfold-approved:release-1`.

```powershell
$approvedTag = 'sailfold-approved:release-1'
$digest = Read-Host 'Full approved digest from the evaluation'
.\scripts\manage-local-inference.ps1 Copy -Model $candidate -DestinationModel $approvedTag -ExpectedDigest $digest
.\scripts\manage-local-inference.ps1 Warmup -Model $approvedTag -ExpectedDigest $digest -ContextLength 16384
```

Configure the Gateway with that tag, the evaluated context and timeout, and the evaluated thinking setting. Run these from the account that maintains Gateway User Secrets, then use the existing installer to deploy the settings. Record the approved tag, full digest and prior values in the operator evidence.

```powershell
dotnet user-secrets set --project Sailfold.Gateway 'Sailfold:LocalChat:Endpoint' 'http://127.0.0.1:11434'
dotnet user-secrets set --project Sailfold.Gateway 'Sailfold:LocalChat:Model' $approvedTag
dotnet user-secrets set --project Sailfold.Gateway 'Sailfold:LocalChat:ContextLength' '16384'
dotnet user-secrets set --project Sailfold.Gateway 'Sailfold:LocalChat:TimeoutSeconds' '120'
dotnet user-secrets set --project Sailfold.Gateway 'Sailfold:LocalChat:Think' 'true'
.\scripts\install-gateway-service.ps1 -SkipPublish
```

The Gateway checks that the address is loopback and that Ollama reports a local model before a chat question or lookup result is sent. The digest is verified by the operational checks and approval record. Keep the versioned tag intact and repeat the digest check after changes to the model store.

## Verify the installed host

1. Run `Check` and `Warmup` against the approved tag and digest. Confirm the expected runtime version, context, quantization and placement. Record the metadata, cooling state and service results for [the host verification](https://github.com/jakehayes12798/sailfold/issues/328).
2. Check `Get-NetTCPConnection -State Listen -LocalPort 11434` on the host. The address should be `127.0.0.1`. Review the effective Tailscale Serve and Funnel routes and the router configuration for any inference route. From another test device, verify the host's port 11434 is unreachable and the Sailfold app still works.
3. During a maintenance window with synthetic data, run `Unload -Model $approvedTag`, then `Check` and `Warmup`. Expect `Installed` after unloading and `Loaded` after the synthetic inference. Wait the configured keep-alive interval without chat, then check that the state returns to `Installed`.
4. End the `ollama.exe` process in Task Manager and confirm it returns after about a minute. Run `Stop`, then confirm no `ollama.exe` remains. On the Gateway host, check `http://127.0.0.1:5180/healthz` and exercise a guided question and a synthetic app read. The Gateway and guided features should work. A free-text question should report that the runtime is unavailable. Run `Start`, then repeat the synthetic chat. Repeat using `Restart` and check that it restores the loopback listener.
5. Reboot in the maintenance window. Check the task's Last Run Time in Task Scheduler to confirm it started at boot before the first interactive sign-in. Verify `Check`, `Warmup`, the Gateway health check and a synthetic member chat. Record the results and any failure in the roadmap issue.

## Recover, update or roll back

- If the port is occupied, close the other Ollama instance before retrying. If the task fails to start, inspect its Last Run Result and history in Task Scheduler, confirm Windows sees the GPU, and check the standalone archive contents and disk space. Run `Restart` after fixing the cause. After an exhausted retry budget, start it manually with `Start`.
- Under memory pressure, wait for active inferences to finish and run `Unload -Model $approvedTag`. If needed, run `Stop` and leave chat temporarily unavailable. Start again and run `Warmup` against the last healthy settings. Approve a changed context size or model with the evaluation on the actual host.
- For a runtime upgrade, keep the previous version directory and extracted package. Repeat the provisioning steps with the new version, then check the existing approved digest and synthetic workload. For a model upgrade, use a new approval tag. Keep the old local tag and digest for rollback.
- To roll back the runtime, run `Install -RuntimeVersion <previous-version>` with the previous keep-alive, then verify the previous approved model, context and digest with `Warmup`. Restore the previous Gateway settings if they also changed and reinstall with `-SkipPublish`.
- To leave inference off across reboot, run `Stop`, then `Disable-ScheduledTask -TaskName 'Sailfold local inference'`. Remove the Gateway's `Sailfold:LocalChat:Endpoint` and `Sailfold:LocalChat:Model` User Secrets and reinstall with `-SkipPublish`. With local chat off, selected-pet questions go to a hosted provider if `Sailfold:HostedPetAsk:Enabled` is `true`. To keep them on this computer, set it to `false` or confirm it is not set before reinstalling. The installed runtimes and downloaded weights remain in place. To turn inference back on, run `Enable-ScheduledTask -TaskName 'Sailfold local inference'`, then `Start`, and restore the Gateway settings. `Start` does not enable a disabled task. A planned `Stop` by itself lasts until the task next starts.
