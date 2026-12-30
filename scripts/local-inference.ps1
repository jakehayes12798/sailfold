# Shared Windows host checks, dot-sourced by manage-local-inference.ps1 and its tests.

$script:SailfoldOllamaAddress = '127.0.0.1:11434'

function Get-SailfoldOllamaVersion {
    param([string]$Version)

    # The supported baseline implements OLLAMA_NO_CLOUD. Stable versions also make install paths unambiguous.
    $parsed = [version]'0.0.0'
    if ($Version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or
        -not [version]::TryParse($Version, [ref]$parsed) -or $parsed -lt [version]'0.17.0') {
        throw 'Ollama requires a stable version of 0.17.0 or newer with local-only mode. Download the standalone package for that release and pass -RuntimeVersion as three numbers, for example 0.17.0.'
    }
    return $parsed.ToString()
}

function Get-SailfoldOllamaModel {
    param([string]$Model)

    if ($Model.Length -gt 120 -or $Model -notmatch '^(?:[a-z0-9][a-z0-9._-]*/)?[a-z0-9][a-z0-9._-]*:[a-z0-9][a-z0-9._-]*$') {
        throw 'The model name is missing or malformed. Pass -Model with a local Ollama model and an explicit tag, for example qwen3.5:4b.'
    }
    if ($Model -match ':(?:.*-)?cloud$') {
        throw 'Ollama cloud models are disabled for Sailfold. Pass -Model with a downloadable local tag.'
    }
    return $Model
}

function New-SailfoldOllamaCommand {
    param([string]$Executable, [string]$ModelDirectory, [int]$KeepAliveSeconds)

    # Task Scheduler has no per-task environment. Keep these values scoped to the launcher and its children.
    $program = $Executable.Replace("'", "''")
    $models = $ModelDirectory.Replace("'", "''")
    $command = @'
$env:OLLAMA_HOST = '{0}'
$env:OLLAMA_NO_CLOUD = '1'
$env:OLLAMA_MODELS = '{1}'
$env:OLLAMA_DEBUG = 'false'
$env:OLLAMA_KEEP_ALIVE = '{2}s'
$env:OLLAMA_NUM_PARALLEL = '1'
$env:OLLAMA_MAX_LOADED_MODELS = '1'
& '{3}' serve *> $null
exit $LASTEXITCODE
'@ -f $script:SailfoldOllamaAddress, $models, $KeepAliveSeconds, $program
    return [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
}

function Assert-SailfoldOllamaLoopback {
    param([string[]]$ListenAddresses)

    if (-not $ListenAddresses) { return }
    $outside = @($ListenAddresses | Where-Object {
        $ip = [ipaddress]::None
        -not [ipaddress]::TryParse($_, [ref]$ip) -or -not [ipaddress]::IsLoopback($ip)
    })
    if ($outside.Count) {
        throw 'Port 11434 has a listener on a non-loopback interface. Stop that server, remove any proxy or Funnel route for port 11434, and start the Sailfold local inference task.'
    }
}

function Invoke-SailfoldOllamaRequest {
    param(
        [Parameter(Mandatory)][string]$Path,
        [hashtable]$Body,
        [int]$TimeoutSeconds = 10,
        [switch]$NoContent,
        [string]$NextStep = 'Check the Sailfold local inference task in Task Scheduler, then run Check again.'
    )

    Add-Type -AssemblyName System.Net.Http
    $handler = [Net.Http.HttpClientHandler]::new()
    $handler.AllowAutoRedirect = $false
    $handler.UseProxy = $false
    $client = [Net.Http.HttpClient]::new($handler)
    try {
        $client.Timeout = [TimeSpan]::FromSeconds($TimeoutSeconds)
        $client.MaxResponseContentBufferSize = 4MB
        $url = "http://$script:SailfoldOllamaAddress/$Path"
        try {
            if ($null -eq $Body) {
                $response = $client.GetAsync($url).GetAwaiter().GetResult()
            } else {
                $json = $Body | ConvertTo-Json -Depth 8 -Compress
                $content = [Net.Http.StringContent]::new($json, [Text.Encoding]::UTF8, 'application/json')
                try { $response = $client.PostAsync($url, $content).GetAwaiter().GetResult() } finally { $content.Dispose() }
            }
        } catch {
            # Report only the transport cause. Bodies and exception text from the runtime are never printed.
            $cause = $_.Exception.GetBaseException().GetType().Name
            throw "Ollama at $script:SailfoldOllamaAddress did not complete $Path within the request budget of $TimeoutSeconds seconds ($cause). $NextStep"
        }
        try {
            if (-not $response.IsSuccessStatusCode) {
                throw "Ollama at $script:SailfoldOllamaAddress returned HTTP $([int]$response.StatusCode) for $Path. $NextStep"
            }
            if ($NoContent) { return }
            try {
                $json = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                ConvertFrom-Json -InputObject $json -ErrorAction Stop
            } catch {
                throw "Ollama at $script:SailfoldOllamaAddress returned unreadable JSON for $Path. $NextStep"
            }
        } finally { $response.Dispose() }
    } finally { $client.Dispose() }
}

function Get-SailfoldOllamaRuntimeVersion {
    $version = Invoke-SailfoldOllamaRequest -Path 'api/version' -TimeoutSeconds 3
    $parsed = Get-SailfoldOllamaVersion $version.version
    $status = Invoke-SailfoldOllamaRequest -Path 'api/status' -TimeoutSeconds 3
    if ($status.cloud.disabled -isnot [bool] -or -not $status.cloud.disabled) {
        throw 'Ollama did not confirm that cloud features are disabled. Stop it and reinstall the Sailfold task so it starts with OLLAMA_NO_CLOUD=1.'
    }
    return $parsed
}

function Get-SailfoldOllamaModelState {
    param([string]$Model, [string]$ExpectedDigest, [string]$RuntimeVersion)

    $installed = Invoke-SailfoldOllamaRequest -Path 'api/tags'
    $entry = $installed.models | Where-Object name -CEQ $Model | Select-Object -First 1
    if (-not $entry) {
        throw "Ollama is running, but model '$Model' is missing. Run manage-local-inference.ps1 Pull -Model '$Model', or use an installed local tag."
    }
    $digest = [string]$entry.digest -replace '^sha256:', ''
    if ($digest -notmatch '^[a-f0-9]{64}$' -or ($ExpectedDigest -and $digest -ine $ExpectedDigest)) {
        throw "Model '$Model' has no usable digest or differs from the expected digest. Compare it to the evaluation record and restore the approved versioned tag before enabling chat."
    }
    $details = Invoke-SailfoldOllamaRequest -Path 'api/show' -Body @{ model = $Model }
    if ($entry.remote_host -or $entry.remote_model -or $details.remote_host -or $details.remote_model) {
        throw "Model '$Model' points to hosted inference. Use a downloaded model with local weights."
    }
    if ($details.capabilities -notcontains 'tools') {
        throw "Model '$Model' does not advertise tool calling. Use an evaluated local model with tool support before enabling chat."
    }
    $running = Invoke-SailfoldOllamaRequest -Path 'api/ps'
    $loaded = $running.models | Where-Object name -CEQ $Model | Select-Object -First 1
    if ($loaded -and ($loaded.digest -replace '^sha256:', '') -ine $digest) {
        throw "The loaded copy of '$Model' has a different digest from the installed tag. Run Unload or Restart before using it."
    }
    [pscustomobject]@{
        State = $(if ($loaded) { 'Loaded' } else { 'Installed' })
        RuntimeVersion = $RuntimeVersion
        Endpoint = "http://$script:SailfoldOllamaAddress"
        CloudDisabled = $true
        Model = $Model
        Digest = $digest
        Quantization = $entry.details.quantization_level
        ModelBytes = $entry.size
        LoadedBytes = $loaded.size
        VramBytes = $loaded.size_vram
        LoadedContextLength = $loaded.context_length
    }
}

function Invoke-SailfoldOllamaWarmup {
    param([string]$Model, [int]$ContextLength, [int]$TimeoutSeconds, [bool]$Think)

    $hint = "The downloaded model is not ready at context $ContextLength. Check available RAM, VRAM and GPU drivers, unload idle models, then run Warmup again."
    $reply = Invoke-SailfoldOllamaRequest -Path 'api/chat' -TimeoutSeconds $TimeoutSeconds -NextStep $hint -Body @{
        model = $Model
        messages = @(@{ role = 'user'; content = 'Reply with OK.' })
        stream = $false
        think = $Think
        options = @{ num_ctx = $ContextLength; num_predict = 8; temperature = 0 }
    }
    if ($reply.done -ne $true -or $reply.eval_count -le 0) {
        throw "Ollama did not report a completed synthetic inference with any generated tokens. $hint"
    }
    return [math]::Round($reply.total_duration / 1000000, 1)
}
