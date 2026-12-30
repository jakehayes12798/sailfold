# Synthetic PowerShell checks for the Windows local inference commands. Needs no elevation, runtime or GPU.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../scripts/local-inference.ps1')

function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw "Assertion failed. $Message" }
}

function Assert-Failure([scriptblock]$Action, [string]$Cause, [string]$Next) {
    $message = $null
    try { $null = & $Action } catch { $message = $_.Exception.Message }
    Assert-True ($message -like "*$Cause*" -and $message -like "*$Next*") "Expected '$Cause' and '$Next', got '$message'."
}

$scriptFile = Join-Path $PSScriptRoot '../scripts/manage-local-inference.ps1'
$tokens = $null
$errors = $null
$null = [Management.Automation.Language.Parser]::ParseFile($scriptFile, [ref]$tokens, [ref]$errors)
Assert-True ($errors.Count -eq 0) "The Windows management command parses. $errors"
Assert-True ((Get-SailfoldOllamaVersion '0.17.0') -eq '0.17.0') 'A supported stable runtime version is accepted.'
Assert-Failure { Get-SailfoldOllamaVersion '0.13.0' } 'local-only' 'standalone package'
Assert-Failure { Get-SailfoldOllamaVersion '..\outside' } 'stable version' 'standalone package'
Assert-Failure { Get-SailfoldOllamaModel 'example' } 'malformed' 'explicit tag'
Assert-Failure { Get-SailfoldOllamaModel 'example:4b-cloud' } 'cloud models' 'local tag'
Assert-Failure { Get-SailfoldOllamaModel 'https://example.invalid/model:tag' } 'malformed' 'explicit tag'
Assert-True ((Get-SailfoldOllamaModel 'synthetic/model:8b') -ceq 'synthetic/model:8b') 'A namespaced model with an explicit tag is accepted.'
Assert-SailfoldOllamaLoopback $null
Assert-SailfoldOllamaLoopback @('127.0.0.1', '::1')
Assert-Failure { Assert-SailfoldOllamaLoopback @('127.0.0.1', '0.0.0.0') } 'non-loopback' 'Stop'
Assert-Failure { Assert-SailfoldOllamaLoopback @('::') } 'non-loopback' 'Stop'

$encoded = New-SailfoldOllamaCommand -Executable "C:\Synthetic App's\ollama.exe" -ModelDirectory 'C:\Synthetic Models' -KeepAliveSeconds 120
$command = [Text.Encoding]::Unicode.GetString([Convert]::FromBase64String($encoded))
$null = [Management.Automation.ScriptBlock]::Create($command)
Assert-True ($command.Contains('$env:OLLAMA_HOST = ''127.0.0.1:11434''')) 'The task launch explicitly binds the loopback address.'
Assert-True ($command.Contains('$env:OLLAMA_NO_CLOUD = ''1''')) 'The task launch explicitly disables cloud inference.'
Assert-True ($command.Contains('$env:OLLAMA_DEBUG = ''false''')) 'The task launch disables debug output.'
Assert-True ($command.Contains('$env:OLLAMA_KEEP_ALIVE = ''120s''')) 'The boot task uses the requested keep-alive.'
Assert-True ($command.Contains("Synthetic App''s")) 'The launcher quotes the executable path safely.'

$script:modelTag = 'synthetic/model:8b'
$script:digest = 'a' * 64
$script:missing = $false
$script:hosted = $false
$script:tools = @('tools')
$script:loaded = $false
$script:ready = $true
$script:cloudDisabled = $true

function Invoke-SailfoldOllamaRequest {
    param([string]$Path, [hashtable]$Body, [int]$TimeoutSeconds, [string]$NextStep)

    switch ($Path) {
        'api/version' { @{ version = '0.17.0' } }
        'api/status' { @{ cloud = @{ disabled = $script:cloudDisabled } } }
        'api/tags' {
            $entries = if (-not $script:missing) {
                @{ name = $script:modelTag; digest = $script:digest; size = 100; details = @{ quantization_level = 'Q4_K_M' } }
            }
            @{ models = @($entries) }
        }
        'api/show' {
            @{ remote_model = $(if ($script:hosted) { 'synthetic:cloud' }); capabilities = $script:tools }
        }
        'api/ps' {
            $entries = if ($script:loaded) {
                @{ name = $script:modelTag; digest = $script:digest; size = 150; size_vram = 120; context_length = 16384 }
            }
            @{ models = @($entries) }
        }
        'api/chat' {
            Assert-True ($Body.messages[0].content -ceq 'Reply with OK.') 'Warmup only sends the fixed synthetic question.'
            Assert-True ($Body.think -eq $false -and $Body.options.num_ctx -eq 16384) 'Warmup passes the intended production settings.'
            Assert-True ($TimeoutSeconds -eq 10) 'Warmup uses the requested deadline.'
            @{ done = $script:ready; eval_count = 1; total_duration = 123456000; message = @{ content = 'Synthetic response' } }
        }
        default { throw "Unexpected test route '$Path'." }
    }
}

Assert-True ((Get-SailfoldOllamaRuntimeVersion) -ceq '0.17.0') 'Runtime readiness requires a supported version and disabled cloud.'
$script:cloudDisabled = $false
Assert-Failure { Get-SailfoldOllamaRuntimeVersion } 'cloud features are disabled' 'OLLAMA_NO_CLOUD=1'
$script:cloudDisabled = 'true'
Assert-Failure { Get-SailfoldOllamaRuntimeVersion } 'cloud features are disabled' 'OLLAMA_NO_CLOUD=1'

$verify = @{ Model = $script:modelTag; ExpectedDigest = $script:digest; RuntimeVersion = '0.17.0' }
$state = Get-SailfoldOllamaModelState @verify
Assert-True ($state.State -eq 'Installed' -and $state.Digest -ceq $script:digest -and $state.Quantization -ceq 'Q4_K_M') 'A downloaded, unloaded model reports its identity.'
$script:loaded = $true
$state = Get-SailfoldOllamaModelState @verify
Assert-True ($state.State -eq 'Loaded' -and $state.VramBytes -eq 120 -and $state.LoadedContextLength -eq 16384) 'A resident model reports context size and VRAM.'
Assert-Failure { Get-SailfoldOllamaModelState -Model $script:modelTag -ExpectedDigest ('b' * 64) } 'differs' 'restore'
$script:hosted = $true
Assert-Failure { Get-SailfoldOllamaModelState @verify } 'hosted inference' 'downloaded model'
$script:hosted = $false
$script:tools = @('completion')
Assert-Failure { Get-SailfoldOllamaModelState @verify } 'tool calling' 'evaluated local model'
$script:missing = $true
Assert-Failure { Get-SailfoldOllamaModelState @verify } 'is missing' 'Pull'

$warmup = @{ Model = $script:modelTag; ContextLength = 16384; Think = $false; TimeoutSeconds = 10 }
$duration = Invoke-SailfoldOllamaWarmup @warmup
Assert-True ($duration -eq 123.5) 'Warmup emits timing without the reply content.'
$script:ready = $false
Assert-Failure { Invoke-SailfoldOllamaWarmup @warmup } 'completed synthetic inference' 'available RAM, VRAM'

Write-Host 'Local inference configuration and readiness checks passed.'
