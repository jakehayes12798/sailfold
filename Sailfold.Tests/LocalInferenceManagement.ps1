# Runs manage-local-inference.ps1 against stand-ins for elevation, Task Scheduler, processes, ports and Ollama.
# Called by LocalInferenceWindows.Tests.ps1. Changes nothing outside a temporary folder.
$ErrorActionPreference = 'Stop'

$work = Join-Path ([IO.Path]::GetTempPath()) "sailfold-manage-$([guid]::NewGuid().ToString('N'))"
$scripts = Join-Path $work 'scripts'
$null = New-Item -ItemType Directory -Path $scripts, "$work/files", "$work/data", "$work/content"
$source = Join-Path $PSScriptRoot '../scripts'
Copy-Item (Join-Path $source 'manage-local-inference.ps1') $scripts
Set-Content "$scripts/elevation.ps1" 'function Test-SailfoldAdmin { $true }'
Set-Content "$scripts/set-private-folder-acl.ps1" @'
function Get-SailfoldTreeItem { param($Path) }
function Assert-SailfoldTrustedTreeOwner { param($Path, $InteractiveAccount) }
function Assert-SailfoldTrustedOwner { param($Path, $InteractiveAccount) }
function Protect-SailfoldFolderPath { param($Path, $InteractiveAccount) }
function Set-SailfoldPrivateFolderAcl {
    param($Path, $InteractiveAccount, $InteractiveAccess = 'M', $ServiceAccount, $ServiceAccess = 'R')
    $stub.acl += @{ Leaf = Split-Path -Leaf $Path; Owner = $InteractiveAccess; Service = $ServiceAccess }
}
'@
$real = (Resolve-Path (Join-Path $source 'local-inference.ps1')).Path.Replace("'", "''")
Set-Content "$scripts/local-inference.ps1" @"
. '$real'
function Invoke-SailfoldOllamaRequest {
    param([string]`$Path, [hashtable]`$Body, [int]`$TimeoutSeconds, [string]`$NextStep, [switch]`$NoContent, [switch]`$ReportError)
    Invoke-StubOllama `$Path `$Body
}
"@

$runtimeRoot = Join-Path "$work/files" 'SailfoldOllama'
$stub = @{}
function Reset-Stub {
    $stub.task = $null; $stub.orphan = $false; $stub.foreign = $false; $stub.stubborn = $false
    $stub.stopped = @(); $stub.tags = @('synthetic/model:8b'); $stub.resident = $false; $stub.unloads = $true; $stub.acl = @(); $stub.cloudDisabled = $true; $stub.principal = $null
}
function Invoke-StubOllama($Path, $Body) {
    switch ($Path) {
        'api/version' { @{ version = '0.17.0' } }
        'api/status' { @{ cloud = @{ disabled = $stub.cloudDisabled } } }
        'api/tags' { @{ models = @($stub.tags | ForEach-Object { @{ name = $_; digest = 'a' * 64 } }) } }
        'api/show' { @{ capabilities = @('tools') } }
        'api/ps' { @{ models = @(if ($stub.resident) { @{ name = 'synthetic/model:8b'; digest = 'a' * 64 } }) } }
        'api/copy' { $stub.tags += $Body.destination }
        'api/generate' { if ($stub.unloads) { $stub.resident = $false } }
        default { throw "Unexpected test route '$Path'." }
    }
}
function Get-ScheduledTask { param($TaskPath, $TaskName) if ($stub.task) { [pscustomobject]@{ State = $stub.task } } }
function Stop-ScheduledTask { param($TaskPath, $TaskName) $stub.task = 'Ready' }
# Like the real task, which ignores a second start while its launcher is running.
function Start-ScheduledTask { param($TaskPath, $TaskName) if ($stub.task -ne 'Running') { $stub.task = 'Running'; $stub.orphan = $true } }
function Get-ScheduledTaskInfo { param($TaskPath, $TaskName) [pscustomobject]@{ LastTaskResult = 1 } }
function New-ScheduledTaskAction { param($Execute, $Argument, $WorkingDirectory) 'action' }
function New-ScheduledTaskPrincipal {
    param($UserId, $LogonType, $RunLevel)
    $stub.principal = @{ UserId = $UserId; LogonType = $LogonType; RunLevel = $RunLevel }
    'principal'
}
function New-ScheduledTaskTrigger { param([switch]$AtStartup) 'trigger' }
function New-ScheduledTaskSettingsSet {
    param([switch]$StartWhenAvailable, [switch]$AllowStartIfOnBatteries, [switch]$DontStopIfGoingOnBatteries, $MultipleInstances, $ExecutionTimeLimit)
    'settings'
}
function Export-ScheduledTask { param($TaskPath, $TaskName) '<Task>synthetic previous task</Task>' }
function Register-ScheduledTask {
    param($TaskPath, $TaskName, $Action, $Principal, $Trigger, $Settings, $Xml, [switch]$Force)
    $stub.restored = $Xml
    $stub.task = 'Ready'
}
function Unregister-ScheduledTask { [CmdletBinding(SupportsShouldProcess)] param($TaskPath, $TaskName) $stub.task = $null }
function Get-Process {
    param($Id, $ErrorAction)
    if ($stub.orphan) { [pscustomobject]@{ Id = 4242; Path = (Join-Path $runtimeRoot '0.17.0\ollama.exe') } }
}
function Stop-Process {
    param($Id, [switch]$Force, $ErrorAction)
    $stub.stopped += $Id
    if ($stub.stubborn) { throw 'Synthetic access denial.' }
    $stub.orphan = $false
}
function Get-NetTCPConnection {
    param($State)
    if ($stub.orphan -or $stub.foreign) { [pscustomobject]@{ LocalPort = 11434; LocalAddress = '127.0.0.1'; OwningProcess = 4242 } }
}

function Invoke-Manage([hashtable]$Arguments) { & "$scripts/manage-local-inference.ps1" @Arguments }
function Assert-ManageFailure([hashtable]$Arguments, [string]$Cause, [string]$Next) {
    $message = $null
    try { $null = Invoke-Manage $Arguments } catch { $message = $_.Exception.Message }
    if ($message -notlike "*$Cause*" -or $message -notlike "*$Next*") { throw "Expected '$Cause' and '$Next', got '$message'." }
}
function Assert-That([bool]$Condition, [string]$Message) { if (-not $Condition) { throw "Assertion failed. $Message" } }

$previousFiles = $env:ProgramFiles
$previousData = $env:ProgramData
try {
    $env:ProgramFiles = "$work/files"
    $env:ProgramData = "$work/data"
    Reset-Stub
    Assert-ManageFailure @{ Action = 'Stop' } 'task is missing' 'Install first'
    Assert-ManageFailure @{ Action = 'Install'; RuntimeVersion = '0.17.0' } 'not yet extracted' '-ChecksumFile'

    Set-Content "$work/content/ollama.exe" 'synthetic'
    $zip = "$work/ollama-windows-amd64.zip"
    Compress-Archive -Path "$work/content/ollama.exe" -DestinationPath $zip
    Set-Content "$work/sha256sum.txt" "$((Get-FileHash -LiteralPath $zip).Hash)  ./ollama-windows-amd64.zip"
    $install = @{ Action = 'Install'; RuntimeVersion = '0.17.0'; Archive = $zip; ChecksumFile = "$work/sha256sum.txt" }
    Assert-That ((Invoke-Manage $install).State -eq 'Started') 'A verified archive is installed and started.'
    $programs = $stub.acl | Where-Object { $_.Leaf -eq '0.17.0' }
    Assert-That ($programs.Owner -eq 'RX' -and $programs.Service -eq 'RX') 'Neither the owner nor Local Service can change the runtime binaries.'
    $data = $stub.acl | Where-Object { $_.Leaf -eq 'SailfoldOllama' }
    Assert-That ($data.Owner -eq 'M' -and $data.Service -eq 'M') 'The owner and Local Service can write the model folder.'
    Assert-That ($stub.principal.UserId -ceq 'S-1-5-19' -and $stub.principal.LogonType -eq 'ServiceAccount' -and $stub.principal.RunLevel -eq 'Limited') 'The boot task runs as Local Service without elevation.'
    Assert-ManageFailure $install 'would be ignored' 'remove the folder'

    Assert-That ((Invoke-Manage @{ Action = 'Stop' }).State -eq 'Stopped') 'Stop succeeds.'
    Assert-That ($stub.stopped -contains 4242 -and -not $stub.orphan) 'Stop ends an ollama.exe left behind by the launcher.'
    Assert-That ((Invoke-Manage @{ Action = 'Start' }).State -eq 'Started') 'Start succeeds.'
    Assert-That ((Invoke-Manage @{ Action = 'Restart' }).State -eq 'Started') 'Restart succeeds with a left-behind process.'
    $stub.task = 'Running'; $stub.orphan = $false
    Assert-That ((Invoke-Manage @{ Action = 'Start' }).State -eq 'Started') 'Start recovers a launcher that is waiting to retry.'

    $stub.stubborn = $true
    Assert-ManageFailure @{ Action = 'Stop' } 'Synthetic access denial' 'Task Manager'
    Reset-Stub; $stub.task = 'Running'; $stub.foreign = $true
    Assert-ManageFailure @{ Action = 'Stop' } 'still in use' 'tray app'

    Reset-Stub
    $mislabeled = @{ Action = 'Install'; RuntimeVersion = '0.18.0'; Archive = $zip; ChecksumFile = "$work/sha256sum.txt" }
    Assert-ManageFailure $mislabeled "reported '0.17.0'" 'Startup diagnostics'
    Assert-That ($null -eq $stub.task) 'A mislabeled first install leaves no boot task behind.'
    $log = Get-ChildItem -LiteralPath "$work/data/SailfoldOllama" -Filter 'install-failure-*.log' | Select-Object -First 1
    Assert-That ((Get-Content -LiteralPath $log.FullName -Raw) -like "*reported '0.17.0'*") 'Startup diagnostics retain the specific failure.'

    Reset-Stub; $stub.task = 'Running'; $stub.orphan = $true
    Assert-ManageFailure @{ Action = 'Install'; RuntimeVersion = '0.18.0' } "reported '0.17.0'" 'previous boot task was restored'
    Assert-That ($stub.restored -eq '<Task>synthetic previous task</Task>' -and $stub.task -eq 'Running') 'A failed upgrade restores and starts the previously running task.'

    Reset-Stub; $stub.cloudDisabled = $false
    Assert-ManageFailure @{ Action = 'Install'; RuntimeVersion = '0.17.0' } 'cloud features are disabled' 'failed boot task was removed'
    Assert-That ($null -eq $stub.task -and -not $stub.orphan) 'A runtime that fails startup checks is stopped and leaves no boot task.'

    Reset-Stub; $stub.task = 'Running'; $stub.foreign = $true
    Assert-ManageFailure @{ Action = 'Check'; Model = 'synthetic/model:8b' } 'process 4242' 'run Start'

    Remove-Item (Join-Path $runtimeRoot '0.17.0/sailfold-verified.sha256')
    Reset-Stub
    Assert-ManageFailure @{ Action = 'Install'; RuntimeVersion = '0.17.0' } 'never verified' 'Remove that folder'

    Reset-Stub; $stub.task = 'Running'; $stub.orphan = $true; $stub.resident = $true
    $copy = @{ Action = 'Copy'; Model = 'synthetic/model:8b'; DestinationModel = 'sailfold-approved:release-1'; ExpectedDigest = 'a' * 64 }
    Assert-That ((Invoke-Manage $copy).State -eq 'Loaded') 'A copy of a resident model reports as resident.'
    Assert-ManageFailure $copy 'already exists' 'new versioned tag'
    $stub.unloads = $false
    Assert-ManageFailure @{ Action = 'Unload'; Model = 'sailfold-approved:release-1' } 'still loaded' 'retry Unload'
    $stub.unloads = $true
    Assert-That ((Invoke-Manage @{ Action = 'Unload'; Model = 'sailfold-approved:release-1' }).State -eq 'Installed') 'Unload releases the model.'
} finally {
    $env:ProgramFiles = $previousFiles
    $env:ProgramData = $previousData
    Remove-Item -LiteralPath $work -Recurse -Force
}
Write-Host 'Local inference management checks passed.'
