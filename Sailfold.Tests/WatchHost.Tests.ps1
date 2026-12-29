# Checks scripts/watch-host.ps1 with a synthetic drive and synthetic services. Registers no task and needs no elevation.
$ErrorActionPreference = 'Stop'
$watch = Join-Path $PSScriptRoot '../scripts/watch-host.ps1'
$dir = Join-Path ([IO.Path]::GetTempPath()) ('ge-watch-' + [guid]::NewGuid().ToString('N'))
$drive = Join-Path $dir 'drive'
$logs = Join-Path $dir 'logs'
$statusPath = Join-Path $logs 'host-status.json'
$backupLog = Join-Path $logs 'sailfold-backup.log'
$watchScenario = 'healthy'
$registered = [Collections.Generic.List[object]]::new()

function Assert-True($Condition, [string]$Message) { if (-not $Condition) { throw "Assertion failed: $Message" } }

function Get-CimInstance { param($ClassName, $Filter) [pscustomobject]@{ DeviceID = $drive; Size = 100GB; FreeSpace = 40GB } }
function Get-PhysicalDisk {
    if ($watchScenario -eq 'unreadable') { throw [UnauthorizedAccessException]::new('synthetic private detail') }
    [pscustomobject]@{ FriendlyName = 'Synthetic disk'; MediaType = 'SSD'; HealthStatus = 'Healthy' }
}
function Invoke-WebRequest {
    param([uri]$Uri, [switch]$UseBasicParsing, [int]$TimeoutSec, [int]$MaximumRedirection)
    if ($Uri.Port -eq 8096 -and $watchScenario -eq 'failures') { throw 'Synthetic connection refused.' }
    [pscustomobject]@{ StatusCode = 200; Content = '{"status":"ok"}' }
}
function New-ScheduledTaskAction { param($Execute, $Argument) $Argument }
function New-ScheduledTaskTrigger { param([switch]$Once, $At, $RepetitionInterval) $RepetitionInterval }
function New-ScheduledTaskSettingsSet { param([switch]$StartWhenAvailable, [switch]$AllowStartIfOnBatteries, [switch]$DontStopIfGoingOnBatteries, $MultipleInstances, $ExecutionTimeLimit) 'settings' }
function New-ScheduledTaskPrincipal { param($UserId, $LogonType, $RunLevel) "$LogonType $RunLevel" }
function Register-ScheduledTask {
    param($TaskName, $Action, $Trigger, $Settings, $Principal, $Description, [switch]$Force)
    $registered.Add(@{ Name = $TaskName; Arguments = $Action; Every = $Trigger; Principal = $Principal })
}

function Read-Status { Get-Content -LiteralPath $statusPath -Raw | ConvertFrom-Json }

[IO.Directory]::CreateDirectory((Join-Path $drive 'Folder A/nested')) | Out-Null
[IO.Directory]::CreateDirectory($logs) | Out-Null
try {
    [IO.File]::WriteAllBytes((Join-Path $drive 'Folder A/synthetic-private-name.bin'), [byte[]]::new(100))
    [IO.File]::WriteAllBytes((Join-Path $drive 'Folder A/nested/other.bin'), [byte[]]::new(50))
    [IO.File]::WriteAllLines($backupLog, [string[]]@(('{0:u} Off-site OK: synthetic' -f (Get-Date))))

    & $watch -LogDir $logs -MinimumFreeGiB 1 | Out-Null
    Assert-True ($LASTEXITCODE -eq 0) 'a healthy run exits 0'
    $status = Read-Status
    Assert-True ($status.drives.Count -eq 1 -and $status.drives[0].freeBytes -eq 40GB -and -not $status.drives[0].low) 'the drive is reported and not low'
    Assert-True ($status.backup.stale -eq $false -and $status.backup.lastSuccess) 'the backup is current and dated'
    Assert-True ($status.driveHealth[0].status -eq 'Healthy') 'drive health is reported'
    Assert-True ($status.folders.Count -eq 1 -and $status.folders[0].name -eq 'Folder A' -and $status.folders[0].bytes -eq 150 -and $status.folders[0].complete) 'the top-level folder is added up'
    Assert-True ((Get-Content -LiteralPath $statusPath -Raw) -notlike '*synthetic-private-name*') 'no file name is recorded'

    # Folder sizes are reused until the next scan is due.
    [IO.File]::WriteAllBytes((Join-Path $drive 'Folder A/more.bin'), [byte[]]::new(10))
    $watchScenario = 'failures'
    [IO.File]::WriteAllLines($backupLog, [string[]]@(('{0:u} Off-site OK: synthetic' -f (Get-Date).AddDays(-3))))
    & $watch -LogDir $logs -MinimumFreeGiB 1048576 | Out-Null
    Assert-True ($LASTEXITCODE -eq 0) 'recording problems is not a failed run'
    $status = Read-Status
    Assert-True ($status.drives[0].low -eq $true) 'the drive is low under a high threshold'
    Assert-True ($status.backup.stale -eq $true) 'the backup is stale'
    Assert-True ($status.folders[0].bytes -eq 150) 'folder sizes are reused'

    $watchScenario = 'unreadable'
    [IO.File]::Delete($backupLog)
    & $watch -LogDir $logs -MinimumFreeGiB 1 -FolderScanHours 1 3>$null | Out-Null
    $status = Read-Status
    Assert-True ($status.backup.stale -eq $true -and -not $status.backup.lastSuccess) 'a missing backup log is stale'
    Assert-True ($status.problems.Count -eq 1 -and $status.problems[0] -like '*Drive health could not be read (UnauthorizedAccessException)*') 'unreadable drive health names the cause'
    Assert-True ($status.problems[0] -notlike '*private detail*') 'the exception text is not repeated'

    & $watch -Register -LogDir $logs | Out-Null
    Assert-True ($registered.Count -eq 1 -and $registered[0].Name -eq 'Sailfold host watch') 'the task is registered once'
    Assert-True ($registered[0].Every.TotalMinutes -eq 5 -and $registered[0].Principal -eq 'S4U Limited') 'every five minutes, unelevated'
    Assert-True ($registered[0].Arguments -like '*watch-host.ps1*' -and $registered[0].Arguments -like "*-LogDir `"$logs`"*") 'the task runs this script with the log folder'

    # The documented command names no folders: the status must go where the gateway reads it, the backup log stays above it.
    & $watch -Register | Out-Null
    Assert-True ($registered[1].Arguments -like '*-LogDir "C:\Dev\logs\gateway"*') 'the default status folder is the gateway log folder'
    Assert-True ($registered[1].Arguments -like '*-BackupLogPath "C:\Dev\logs?sailfold-backup.log"*') 'the default backup log is above the gateway log folder'

    Write-Output 'Host watch checks passed.'
} finally {
    Remove-Item -LiteralPath $dir -Recurse -Force
}
exit 0
