<#
.SYNOPSIS
  Registers and checks the Windows host's loopback-only Sailfold Ollama task.
.DESCRIPTION
  Run from an elevated PowerShell prompt. See docs/local-inference-windows.md for the
  versioned standalone package layout, model approval, update and rollback steps.
  Install and task controls affect only Ollama. Pull downloads a model from its registry.
  Check reports metadata. Warmup runs one synthetic inference. Neither prints model output.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet('Install', 'Start', 'Stop', 'Restart', 'Pull', 'Copy', 'Check', 'Warmup', 'Unload')][string]$Action,
    [string]$RuntimeVersion,
    [string]$Model,
    [string]$DestinationModel,
    [string]$ExpectedDigest,
    [string[]]$Archive,
    [string]$ChecksumFile,
    [ValidateRange(10, 600)][int]$KeepAliveSeconds = 300,
    [ValidateRange(12288, 262144)][int]$ContextLength = 16384,
    [ValidateRange(5, 600)][int]$TimeoutSeconds = 120,
    [bool]$Think = $true
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'local-inference.ps1')
. (Join-Path $PSScriptRoot 'elevation.ps1')
. (Join-Path $PSScriptRoot 'set-private-folder-acl.ps1')

if ($env:OS -ne 'Windows_NT' -or -not (Test-SailfoldAdmin)) {
    throw 'The local inference task and listener checks require an elevated Windows PowerShell session. Open PowerShell with Run as administrator and retry.'
}

$taskName = 'Sailfold local inference'
$runtimeRoot = Join-Path $env:ProgramFiles 'SailfoldOllama'
$dataRoot = Join-Path $env:ProgramData 'SailfoldOllama'
$modelDirectory = Join-Path $dataRoot 'models'
$task = Get-ScheduledTask -TaskPath '\' -TaskName $taskName -ErrorAction SilentlyContinue

function Get-OllamaListener {
    Get-NetTCPConnection -State Listen | Where-Object LocalPort -EQ 11434
}

function Wait-OllamaStopped {
    $ended = [diagnostics.stopwatch]::StartNew()
    do {
        if (-not (Get-OllamaListener)) { return }
        Start-Sleep -Milliseconds 500
    } while ($ended.Elapsed.TotalSeconds -lt 10)
    throw 'Port 11434 is still in use. Close the Ollama tray app or stop the other server listening on that port, then retry.'
}

function Stop-OllamaTask {
    $current = Get-ScheduledTask -TaskPath '\' -TaskName $taskName -ErrorAction SilentlyContinue
    if ($current.State -eq 'Running') { Stop-ScheduledTask -TaskPath '\' -TaskName $taskName }
    Stop-SailfoldOllamaProcess -RuntimeRoot $runtimeRoot
}

function Get-OllamaRuntime {
    $listeners = @(Get-OllamaListener)
    Assert-SailfoldOllamaLoopback -ListenAddresses $listeners.LocalAddress
    if ($listeners.LocalAddress -notcontains '127.0.0.1') {
        throw 'Ollama is unavailable on 127.0.0.1:11434. Start the Sailfold local inference task and check its Task Scheduler result.'
    }
    $runningTask = Get-ScheduledTask -TaskPath '\' -TaskName $taskName -ErrorAction SilentlyContinue
    if ($runningTask.State -ne 'Running') {
        throw 'A server is listening on port 11434 outside the running Sailfold task. Close the Ollama tray app or other server and run Start.'
    }
    foreach ($listener in $listeners) {
        $program = (Get-Process -Id $listener.OwningProcess -ErrorAction SilentlyContinue).Path
        if ($program -notmatch ('^' + [regex]::Escape($runtimeRoot) + '\\[0-9]+\.[0-9]+\.[0-9]+\\ollama\.exe$')) {
            $shown = if ($program) { "'$program'" } else { 'an unreadable path' }
            throw "Port 11434 is owned by process $($listener.OwningProcess) at $shown, outside the versioned Sailfold Ollama directory '$runtimeRoot'. Stop that server and run Start."
        }
    }
    Get-SailfoldOllamaRuntimeVersion
}

function Start-OllamaTask {
    Start-ScheduledTask -TaskPath '\' -TaskName $taskName
    $startup = [diagnostics.stopwatch]::StartNew()
    do {
        try { return (Get-OllamaRuntime) } catch { $problem = $_.Exception.Message }
        Start-Sleep -Milliseconds 750
    } while ($startup.Elapsed.TotalSeconds -lt 30)
    $result = (Get-ScheduledTaskInfo -TaskPath '\' -TaskName $taskName).LastTaskResult
    Stop-OllamaTask
    throw "The Sailfold Ollama task did not pass startup checks in 30 seconds (last task result $result). $problem"
}

if ($Action -eq 'Install') {
    $version = Get-SailfoldOllamaVersion $RuntimeVersion
    $bin = Join-Path $runtimeRoot $version
    $program = Join-Path $bin 'ollama.exe'
    if (-not (Test-Path -LiteralPath $program -PathType Leaf)) {
        $null = New-Item -Path $runtimeRoot -ItemType Directory -Force
        if ((Get-Item -LiteralPath $runtimeRoot -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "'$runtimeRoot' is a link. Use the documented local folder for Sailfold Ollama and run Install again."
        }
        Expand-SailfoldOllamaRuntime -Archive $Archive -ChecksumFile $ChecksumFile -Destination $bin
    } elseif (-not (Test-Path -LiteralPath (Join-Path $bin 'sailfold-verified.sha256') -PathType Leaf)) {
        throw "'$bin' was not extracted by Install, so its download was never verified. Remove that folder and run Install with -Archive and -ChecksumFile."
    } elseif ($Archive -or $ChecksumFile) {
        throw "'$bin' already holds an extracted runtime, so -Archive and -ChecksumFile would be ignored. Leave both out to reinstall the task from that copy, or run Stop if the task exists, remove the folder and run Install again with every archive."
    }
    $owner = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $localService = ([Security.Principal.SecurityIdentifier]'S-1-5-19').Translate([Security.Principal.NTAccount]).Value
    $null = New-Item -Path $dataRoot -ItemType Directory -Force
    foreach ($folder in @($runtimeRoot, $bin, $dataRoot)) {
        if ((Get-Item -LiteralPath $folder -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "'$folder' is a link. Use the documented local folder for Sailfold Ollama and run Install again."
        }
    }
    if (Get-SailfoldTreeItem -Path $bin | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint } | Select-Object -First 1) {
        throw "The Ollama $version tree contains a link. Extract a fresh standalone archive into '$bin' and run Install again."
    }
    Assert-SailfoldTrustedTreeOwner -Path $bin -InteractiveAccount $owner
    Protect-SailfoldFolderPath -Path $bin -InteractiveAccount $owner
    Set-SailfoldPrivateFolderAcl -Path $bin -InteractiveAccount $owner -InteractiveAccess RX -ServiceAccount $localService -ServiceAccess RX
    Assert-SailfoldTrustedOwner -Path $dataRoot -InteractiveAccount $owner
    Set-SailfoldPrivateFolderAcl -Path $dataRoot -InteractiveAccount $owner -ServiceAccount $localService -ServiceAccess M

    $previousTask = if ($task) { Export-ScheduledTask -TaskPath '\' -TaskName $taskName }
    Stop-OllamaTask
    Wait-OllamaStopped
    $encoded = New-SailfoldOllamaCommand -Executable $program -ModelDirectory $modelDirectory -KeepAliveSeconds $KeepAliveSeconds
    $powershell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $taskAction = New-ScheduledTaskAction -Execute $powershell -Argument "-NoLogo -NoProfile -NonInteractive -EncodedCommand $encoded" -WorkingDirectory $bin
    $principal = New-ScheduledTaskPrincipal -UserId 'S-1-5-19' -LogonType ServiceAccount -RunLevel Limited
    $trigger = New-ScheduledTaskTrigger -AtStartup
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew `
        -ExecutionTimeLimit ([timespan]::Zero)
    try {
        $null = Register-ScheduledTask -TaskPath '\' -TaskName $taskName -Action $taskAction -Principal $principal -Trigger $trigger -Settings $settings -Force
        $reported = Start-OllamaTask
        if ($reported -ne $version) {
            throw "The standalone directory is named '$version', but Ollama reported '$reported'. Remove '$bin' and use the archive for release $version."
        }
    } catch {
        $cause = $_.Exception.Message
        try { Stop-OllamaTask } catch { $cause = "$cause Stopping the runtime also failed: $($_.Exception.Message)" }
        try {
            if ($previousTask) {
                $null = Register-ScheduledTask -TaskPath '\' -TaskName $taskName -Xml $previousTask -Force
                if ($task.State -eq 'Running') { $null = Start-OllamaTask }
                $recovery = 'The previous boot task was restored.'
            } else {
                if (Get-ScheduledTask -TaskPath '\' -TaskName $taskName -ErrorAction SilentlyContinue) {
                    Unregister-ScheduledTask -TaskPath '\' -TaskName $taskName -Confirm:$false
                }
                $recovery = 'The failed boot task was removed.'
            }
        } catch {
            $recovery = "Automatic recovery failed: $($_.Exception.Message) Check the boot task in Task Scheduler and reinstall the previous verified version if available."
        }
        $log = Join-Path $dataRoot "install-failure-$([guid]::NewGuid().ToString('N')).log"
        try {
            Set-Content -LiteralPath $log -Encoding UTF8 -Value @([datetime]::UtcNow.ToString('o'), "Ollama $version", $cause, $recovery)
            $diagnostics = "Startup diagnostics: '$log'."
        } catch {
            $diagnostics = "Could not save startup diagnostics to '$log': $($_.Exception.Message)"
        }
        throw "Install failed. $cause $recovery $diagnostics Fix the startup cause and run Install again."
    }
    [pscustomobject]@{ State = 'Started'; RuntimeVersion = $reported; Endpoint = "http://$script:SailfoldOllamaAddress"; CloudDisabled = $true; KeepAliveSeconds = $KeepAliveSeconds }
    return
}

if (-not $task) {
    throw 'The Sailfold local inference task is missing. Follow docs/local-inference-windows.md and run Install first.'
}
if ($Action -in 'Stop', 'Restart') {
    Stop-OllamaTask
    Wait-OllamaStopped
    if ($Action -eq 'Stop') { return [pscustomobject]@{ State = 'Stopped' } }
}
if ($Action -in 'Start', 'Restart') {
    # The launcher waits between retries with the task still Running, and Task Scheduler ignores a second start then.
    if ($Action -eq 'Start' -and $task.State -eq 'Running' -and -not (Get-OllamaListener)) { Stop-OllamaTask }
    return [pscustomobject]@{ State = 'Started'; RuntimeVersion = (Start-OllamaTask); Endpoint = "http://$script:SailfoldOllamaAddress"; CloudDisabled = $true }
}

$Model = Get-SailfoldOllamaModel $Model
$ExpectedDigest = $ExpectedDigest -replace '^sha256:', ''
if ($ExpectedDigest -and $ExpectedDigest -notmatch '^[a-f0-9]{64}$') {
    throw "The expected digest '$ExpectedDigest' must contain all 64 hexadecimal digits. Copy the digest recorded by Check or in the approved evaluation."
}
$version = Get-OllamaRuntime
if ($Action -eq 'Pull') {
    $result = Invoke-SailfoldOllamaRequest -Path 'api/pull' -TimeoutSeconds 7200 -ReportError -Body @{ model = $Model; stream = $false } `
        -NextStep "Check free disk space and access to the Ollama model registry, then retry Pull -Model '$Model'."
    if ($result.status -ne 'success') {
        throw "Ollama did not confirm the download of '$Model'. Check disk space and access to the model registry, then retry Pull."
    }
}
$state = Get-SailfoldOllamaModelState -Model $Model -ExpectedDigest $ExpectedDigest -RuntimeVersion $version
if ($Action -eq 'Copy') {
    $destination = Get-SailfoldOllamaModel $DestinationModel
    $inventory = Invoke-SailfoldOllamaRequest -Path 'api/tags'
    if ($inventory.models | Where-Object name -IEQ $destination) {
        throw "The destination tag '$destination' already exists. Keep it for rollback and choose a new versioned tag."
    }
    # Ollama's copy endpoint has no response body.
    Invoke-SailfoldOllamaRequest -Path 'api/copy' -NoContent -Body @{ source = $Model; destination = $destination }
    $state = Get-SailfoldOllamaModelState -Model $destination -ExpectedDigest $state.Digest -RuntimeVersion $version
}
if ($Action -eq 'Warmup') {
    $duration = Invoke-SailfoldOllamaWarmup -Model $Model -ContextLength $ContextLength -Think $Think -TimeoutSeconds $TimeoutSeconds
    $state = Get-SailfoldOllamaModelState -Model $Model -ExpectedDigest $state.Digest -RuntimeVersion $version
    if ($state.State -ne 'Loaded' -or $state.LoadedContextLength -lt $ContextLength) {
        throw "Synthetic inference completed, but Ollama did not report a resident model at context $ContextLength. Check keep-alive and available memory, then rerun Warmup."
    }
    $state | Add-Member -NotePropertyMembers @{ SyntheticDurationMs = $duration; RequestedContextLength = $ContextLength; Think = $Think }
}
if ($Action -eq 'Unload') {
    $null = Invoke-SailfoldOllamaRequest -Path 'api/generate' -Body @{ model = $Model; keep_alive = 0; stream = $false }
    $state = Get-SailfoldOllamaModelState -Model $Model -ExpectedDigest $state.Digest -RuntimeVersion $version
    if ($state.State -eq 'Loaded') {
        throw "Model '$Model' is still loaded. Wait for active chat requests to finish and retry Unload."
    }
}
return $state
