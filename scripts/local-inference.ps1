# Shared Windows host checks, dot-sourced by manage-local-inference.ps1 and its tests.

$script:SailfoldOllamaAddress = '127.0.0.1:11434'

function Get-SailfoldOllamaVersion {
    param([string]$Version)

    # The supported baseline implements OLLAMA_NO_CLOUD. Stable versions also make install paths unambiguous.
    $parsed = [version]'0.0.0'
    if ($Version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or
        -not [version]::TryParse($Version, [ref]$parsed) -or $parsed -lt [version]'0.17.0') {
        throw "Ollama version '$Version' is not supported. Ollama requires a stable version of 0.17.0 or newer with local-only mode. Download the standalone package for that release and pass -RuntimeVersion as three numbers, for example 0.17.0."
    }
    return $parsed.ToString()
}

function Get-SailfoldOllamaModel {
    param([string]$Model)

    if ($Model.Length -gt 120 -or $Model -notmatch '^(?:[a-z0-9][a-z0-9._-]*/)?[a-z0-9][a-z0-9._-]*:[a-z0-9][a-z0-9._-]*$') {
        throw "The model name '$Model' is missing or malformed. Pass -Model with a local Ollama model and an explicit tag, for example qwen3.5:4b."
    }
    if ($Model -match ':(?:.*-)?cloud$') {
        throw "Ollama cloud models are disabled for Sailfold, and '$Model' is one. Pass -Model with a downloadable local tag."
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
# Retry here: Task Scheduler's restart setting is not relied on to notice a nonzero exit code.
# Three retries in a row. A run of ten minutes or more counts as healthy and restores all three.
$retries = 0
while ($true) {{
    $started = Get-Date
    & '{3}' serve *> $null
    if (((Get-Date) - $started).TotalMinutes -ge 10) {{ $retries = 0 }}
    if (++$retries -gt 3) {{ break }}
    Start-Sleep -Seconds 60
}}
exit $LASTEXITCODE
'@ -f $script:SailfoldOllamaAddress, $models, $KeepAliveSeconds, $program
    return [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
}

function Expand-SailfoldOllamaRuntime {
    param([string[]]$Archive, [string]$ChecksumFile, [string]$Destination)

    $next = "Download the standalone archives and sha256sum.txt from the same Ollama release, then run Install with -Archive and -ChecksumFile."
    if (-not $Archive -or -not $ChecksumFile) { throw "Ollama is not yet extracted in '$Destination'. $next" }
    if (Test-Path -LiteralPath $Destination) {
        throw "'$Destination' exists but holds no ollama.exe. Remove that folder and run Install again."
    }
    if (-not (Test-Path -LiteralPath $ChecksumFile -PathType Leaf)) { throw "The checksum file '$ChecksumFile' does not exist. $next" }
    $expected = @{}
    foreach ($line in Get-Content -LiteralPath $ChecksumFile) {
        if ($line -match '^([0-9a-fA-F]{64})\s+\*?(?:\./)?(.+?)\s*$') { $expected[$Matches[2]] = $Matches[1] }
    }
    $streams = @()
    $partial = "$Destination.partial"
    try {
        $verified = foreach ($file in $Archive) {
            if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "The archive '$file' does not exist. $next" }
            $name = Split-Path -Leaf $file
            if (-not $expected[$name]) { throw "'$ChecksumFile' has no SHA256 entry for '$name'. $next" }
            # Held open without write or delete sharing, so the file cannot change between the check and the extraction.
            $stream = [IO.File]::Open((Convert-Path -LiteralPath $file), 'Open', 'Read', 'Read')
            $streams += $stream
            $sha = [Security.Cryptography.SHA256]::Create()
            try { $actual = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') } finally { $sha.Dispose() }
            if ($actual -ine $expected[$name]) {
                throw "'$name' does not match its SHA256 in '$ChecksumFile', so nothing was extracted. Delete the download, fetch both files again from the official release and retry."
            }
            "$($actual.ToLowerInvariant())  $name"
        }
        if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -Recurse -Force }
        foreach ($file in $Archive) { Expand-Archive -LiteralPath $file -DestinationPath $partial -Force }
        if (-not (Test-Path -LiteralPath (Join-Path $partial 'ollama.exe') -PathType Leaf)) {
            throw "The verified archives contain no ollama.exe. Include the standalone ollama-windows-amd64.zip in -Archive and run Install again."
        }
        Set-Content -LiteralPath (Join-Path $partial 'sailfold-verified.sha256') -Value $verified
        Move-Item -LiteralPath $partial -Destination $Destination
    } finally {
        foreach ($stream in $streams) { $stream.Dispose() }
        if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -Recurse -Force }
    }
}

function Stop-SailfoldOllamaProcess {
    param([Parameter(Mandatory)][string]$RuntimeRoot)

    # Ending the task's launcher can leave ollama.exe and its model runners alive, so end those under our own folder.
    $prefix = $RuntimeRoot.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    $owned = @(Get-Process | Where-Object { $_.Path -and $_.Path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) })
    foreach ($process in $owned) {
        try { Stop-Process -Id $process.Id -Force -ErrorAction Stop }
        catch {
            if (Get-Process -Id $process.Id -ErrorAction SilentlyContinue) {
                throw "Could not stop Sailfold Ollama process $($process.Id): $($_.Exception.Message) End it in Task Manager from an elevated session, then retry."
            }
        }
    }
}

function Assert-SailfoldOllamaLoopback {
    param([string[]]$ListenAddresses)

    if (-not $ListenAddresses) { return }
    $outside = @($ListenAddresses | Where-Object {
        $ip = [ipaddress]::None
        -not [ipaddress]::TryParse($_, [ref]$ip) -or -not [ipaddress]::IsLoopback($ip)
    })
    if ($outside.Count) {
        throw "Port 11434 has a listener on a non-loopback interface ($($outside -join ', ')). Stop that server, remove any proxy or Funnel route for port 11434, and start the Sailfold local inference task."
    }
}

function Invoke-SailfoldOllamaRequest {
    param(
        [Parameter(Mandatory)][string]$Path,
        [hashtable]$Body,
        [int]$TimeoutSeconds = 10,
        [switch]$NoContent,
        # Only for requests that carry no household text, such as Pull.
        [switch]$ReportError,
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
                $detail = ''
                if ($ReportError) {
                    try {
                        $reason = [string]($response.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json -ErrorAction Stop).error
                        $reason = ($reason -replace '[\x00-\x1f]+', ' ').Trim()
                        if ($reason.Length -gt 300) { $reason = $reason.Substring(0, 300) }
                        if ($reason) { $detail = " Ollama reported: $reason." }
                    } catch { $detail = ' Ollama gave no readable reason.' }
                }
                throw "Ollama at $script:SailfoldOllamaAddress returned HTTP $([int]$response.StatusCode) for $Path.$detail $NextStep"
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
        $wanted = if ($ExpectedDigest) { "'$ExpectedDigest'" } else { 'none given' }
        throw "Model '$Model' has digest '$digest', which is unusable or differs from the expected digest ($wanted). Compare it to the evaluation record and restore the approved versioned tag before enabling chat."
    }
    $details = Invoke-SailfoldOllamaRequest -Path 'api/show' -Body @{ model = $Model }
    if ($entry.remote_host -or $entry.remote_model -or $details.remote_host -or $details.remote_model) {
        throw "Model '$Model' points to hosted inference. Use a downloaded model with local weights."
    }
    if ($details.capabilities -notcontains 'tools') {
        throw "Model '$Model' does not advertise tool calling. Use an evaluated local model with tool support before enabling chat."
    }
    $running = Invoke-SailfoldOllamaRequest -Path 'api/ps'
    $named = $running.models | Where-Object name -CEQ $Model | Select-Object -First 1
    if ($named -and ($named.digest -replace '^sha256:', '') -ine $digest) {
        throw "The loaded copy of '$Model' has a different digest from the installed tag. Run Unload or Restart before using it."
    }
    # /api/ps keeps the tag that first loaded a model, so a copied tag is recognized by its digest.
    $loaded = $running.models | Where-Object { ($_.digest -replace '^sha256:', '') -ieq $digest } | Select-Object -First 1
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
