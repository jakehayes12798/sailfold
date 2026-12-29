<#
.SYNOPSIS
  Records the home server's storage and service status for the gateway to report and alert on. Windows only.
.DESCRIPTION
  Writes host-status.json under -LogDir: free space per fixed drive, drive health as Windows reports it, usage by top-level
  folder and the last successful off-site backup. Low space, backup age, PostgreSQL and the Gateway are judged by
  check-host-health.ps1, so both agree.

  Two optional Gateway User Secrets add service checks:
    HostWatch:MediaServerUrl  The media server's health address. It is running when that answers HTTP 200.
    HostWatch:PingUrl         A Healthchecks.io ping URL. It is pinged when PostgreSQL and the Gateway answer, and its /fail
                              address when either does not. A stopped check or computer sends nothing, which Healthchecks
                              reports. The URL works like a password, so it is never written to the status file or a log.
  The Gateway is asked at the first Gateway:ListenUrl address, or port 5180 when that secret is not set.
  The watch runs as the owner, not as the gateway service, because the service cannot read most folders or drive health. The
  gateway only reads the file (docs/operations.md, "Watch storage and services").
  Folder sizes are slow to add up, so they are refreshed every -FolderScanHours and reused in between. Folders the account
  cannot read are marked incomplete. File names are never recorded.
.PARAMETER MinimumFreeGiB
  A drive with less free space than this is low.
.PARAMETER MaximumBackupAgeHours
  The off-site backup is stale when its last success is older than this.
.PARAMETER BackupLogPath
  The backup log. Defaults to sailfold-backup.log under -LogDir, or in the folder above it when -LogDir is the gateway's
  own 'gateway' log folder (the default). -NoBackup skips the backup.
.PARAMETER PostgresPort
  The port PostgreSQL listens on.
.PARAMETER PgIsReady
  pg_isready, when it is not in the usual PostgreSQL folder.
.PARAMETER Register
  Registers a task that runs this check every five minutes as the current user, whether or not they are signed in, and exit.
  Needs an elevated prompt.
.PARAMETER Unregister
  Removes that task and exits.
#>
[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()][string]$LogDir = 'C:\Dev\logs\gateway',
    [ValidateRange(1, 1048576)][int]$MinimumFreeGiB = 10,
    [ValidateRange(1, 8760)][int]$MaximumBackupAgeHours = 36,
    [string]$BackupLogPath,
    [switch]$NoBackup,
    [ValidateRange(1, 720)][int]$FolderScanHours = 24,
    [ValidateRange(1, 65535)][int]$PostgresPort = 5432,
    [string]$PgIsReady,
    [switch]$Register,
    [switch]$Unregister
)

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')
. (Join-Path $PSScriptRoot 'host-backup-log.ps1')
. (Join-Path $PSScriptRoot 'user-secrets.ps1')
$ErrorActionPreference = 'Stop'
$taskName = 'Sailfold host watch'
if (-not $BackupLogPath) {
    # The backup log stays above the gateway's own folder, which the service can write. Combine, unlike Join-Path, needs no C: drive.
    $backupFolder = $LogDir -replace '[\\/]gateway[\\/]?$', ''
    $BackupLogPath = [IO.Path]::Combine($backupFolder, 'sailfold-backup.log')
}

if ($Unregister) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    Write-SailfoldHost "Removed scheduled task '$taskName'."
    return
}

if ($Register) {
    $self = (Resolve-Path $PSCommandPath).Path
    $taskArgs = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$self`" -LogDir `"$LogDir`" -MinimumFreeGiB $MinimumFreeGiB -MaximumBackupAgeHours $MaximumBackupAgeHours -BackupLogPath `"$BackupLogPath`" -FolderScanHours $FolderScanHours -PostgresPort $PostgresPort"
    if ($PgIsReady) { $taskArgs += " -PgIsReady `"$PgIsReady`"" }
    if ($NoBackup) { $taskArgs += ' -NoBackup' }
    $exe = (Get-Command pwsh -ErrorAction SilentlyContinue).Source
    if (-not $exe) { $exe = (Get-Command powershell).Source }
    $action = New-ScheduledTaskAction -Execute $exe -Argument $taskArgs
    $trigger = New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 5)
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Hours 2)
    # S4U runs without a stored password and without a console window flashing every five minutes.
    $principal = New-ScheduledTaskPrincipal -UserId "$([Environment]::UserDomainName)\$([Environment]::UserName)" -LogonType S4U -RunLevel Limited
    Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings -Principal $principal `
        -Description 'Storage and service status for Sailfold alerts' -Force | Out-Null
    Write-SailfoldHost "Registered '$taskName' (every 5 minutes, runs as the current user)."
    return
}

$statusPath = Join-Path $LogDir 'host-status.json'

function Save-Status($Status) {
    # Written beside the target and then moved, so the gateway never reads half a file.
    $temporary = "$statusPath.tmp"
    [IO.File]::WriteAllText($temporary, ($Status | ConvertTo-Json -Depth 6))
    Move-Item -LiteralPath $temporary -Destination $statusPath -Force
}

function Get-TopFolderUsage([string]$Drive) {
    $root = New-Object IO.DirectoryInfo (Join-Path $Drive ([IO.Path]::DirectorySeparatorChar))
    foreach ($top in $root.GetDirectories()) {
        # A link or mount point belongs to whatever it points at, which may be another drive.
        if ($top.Attributes -band [IO.FileAttributes]::ReparsePoint) { continue }
        $bytes = [long]0
        $complete = $true
        $pending = New-Object 'System.Collections.Generic.Stack[System.IO.DirectoryInfo]'
        $pending.Push($top)
        while ($pending.Count) {
            try {
                foreach ($entry in $pending.Pop().EnumerateFileSystemInfos()) {
                    if ($entry -is [IO.FileInfo]) { $bytes += $entry.Length }
                    elseif (-not ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) { $pending.Push($entry) }
                }
            } catch [UnauthorizedAccessException], [IO.IOException], [Security.SecurityException] {
                # One unreadable folder must not hide the rest; the total is reported as a minimum.
                $complete = $false
            }
        }
        [pscustomobject]@{ drive = $Drive; name = $top.Name; bytes = $bytes; complete = $complete }
    }
}

function Write-WatchLog([string]$Text) {
    # The detail behind a short message in the status file. Never pass it the ping URL.
    try {
        Add-Content -LiteralPath (Join-Path $LogDir 'host-watch.log') -Value (Add-SailfoldSourceTag "[$([DateTimeOffset]::UtcNow.ToString('o'))] $Text")
    } catch {
        Write-SailfoldWarning "host-watch.log under $LogDir could not be written ($($_.Exception.Message)). Check the watch task account's permissions."
    }
}

New-Item -ItemType Directory -Force $LogDir | Out-Null
$problems = @()

$settings = @{}
try {
    $settings = Read-SailfoldUserSecrets -Project (Join-Path $PSScriptRoot '../Sailfold.Gateway') -NextStep 'run the watch as the user who set the secrets.'
} catch {
    Write-WatchLog $_.Exception.Message
    $problems += 'User Secrets could not be read, so the media server is not checked and Healthchecks is not pinged. See host-watch.log beside the Gateway log for the cause.'
}

$disks = @(Get-CimInstance -ClassName Win32_LogicalDisk -Filter 'DriveType=3' | Where-Object { $_.Size })
if (-not $disks.Count) { throw 'Windows reported no fixed drives (Win32_LogicalDisk, DriveType=3). Check the Windows Management Instrumentation service, then run watch-host.ps1 again.' }

$probe = @{
    StoragePath       = @($disks | ForEach-Object { Join-Path $_.DeviceID ([IO.Path]::DirectorySeparatorChar) })
    MinimumFreeGiB    = $MinimumFreeGiB
    DiagnosticLogPath = Join-Path $LogDir 'host-watch.log'
    PostgresPort      = $PostgresPort
}
if ($PgIsReady) { $probe.PgIsReady = $PgIsReady }
$probe.LocalHealthUrl = "$(Get-SailfoldListenUrl $settings)/healthz"
if (-not $NoBackup) { $probe.BackupLogPath = $BackupLogPath; $probe.MaximumBackupAgeHours = $MaximumBackupAgeHours }
$results = @(& (Join-Path $PSScriptRoot 'check-host-health.ps1') @probe)
function Test-Failed([string]$Name) { [bool]@($results | Where-Object { $_.Check -eq $Name -and $_.Status -eq 'Failed' }).Count }

$drives = for ($index = 0; $index -lt $disks.Count; $index++) {
    [pscustomobject]@{
        name       = $disks[$index].DeviceID
        totalBytes = [long]$disks[$index].Size
        freeBytes  = [long]$disks[$index].FreeSpace
        low        = Test-Failed "Storage path $($index + 1)"
    }
}

$health = $null
try {
    $health = @(Get-PhysicalDisk | ForEach-Object { [pscustomobject]@{ name = "$($_.FriendlyName)"; type = "$($_.MediaType)"; status = "$($_.HealthStatus)" } })
} catch {
    $problems += "Drive health could not be read ($($_.Exception.GetType().Name)). Run Get-PhysicalDisk as the watch task's account."
}

$backup = $null
if (-not $NoBackup) {
    $lastSuccess = $null
    try {
        if (Test-Path -LiteralPath $BackupLogPath -PathType Leaf) { $lastSuccess = Get-SailfoldLastOffsiteBackup $BackupLogPath }
    } catch {
        $problems += "The backup log could not be read ($($_.Exception.GetType().Name)). Check -BackupLogPath and the watch task account's permissions."
    }
    # Assigned this way because Windows PowerShell writes an empty "if" result to JSON as {}, not null.
    $at = $null
    if ($lastSuccess) { $at = ([DateTimeOffset]$lastSuccess).ToString('o') }
    $backup = [pscustomobject]@{ lastSuccess = $at; stale = Test-Failed 'Off-site backup' }
}

$mediaServerRunning = $null
$mediaServerUrl = "$($settings['HostWatch:MediaServerUrl'])".Trim()
if ($mediaServerUrl) {
    $target = $null
    if (-not [Uri]::TryCreate($mediaServerUrl, [UriKind]::Absolute, [ref]$target) -or $target.Scheme -notin 'http', 'https' -or $target.UserInfo) {
        $problems += 'HostWatch:MediaServerUrl is not an http or https address without a user name, so the media server is not checked. Set it to the health address, for example http://127.0.0.1:8096/health.'
    } else {
        try {
            $code = (Invoke-WebRequest -Uri $target -UseBasicParsing -TimeoutSec 8 -MaximumRedirection 0).StatusCode
            $mediaServerRunning = $code -eq 200
            if (-not $mediaServerRunning) { Write-WatchLog "The media server health address answered HTTP $code, not 200." }
        } catch {
            $mediaServerRunning = $false
            Write-WatchLog "The media server health address did not answer: $($_.Exception.Message)"
        }
    }
}

$previous = $null
if (Test-Path -LiteralPath $statusPath) {
    try { $previous = Get-Content -LiteralPath $statusPath -Raw | ConvertFrom-Json } catch {
        Write-SailfoldWarning "The previous $statusPath could not be read, so folder sizes are added up again."
    }
}

$foldersCheckedAt = $null
$folders = @()
if ($previous) { $foldersCheckedAt = $previous.foldersCheckedAt; $folders = @($previous.folders) }

$status = [ordered]@{
    checkedAt        = [DateTimeOffset]::Now.ToString('o')
    drives           = @($drives)
    driveHealth      = $health
    backup           = $backup
    mediaServerRunning = $mediaServerRunning
    foldersCheckedAt = $foldersCheckedAt
    folders          = $folders
    problems         = @($problems)
}
# Saved before the folder scan, which can take many minutes, so alerts are not held up by it.
Save-Status $status

# Tells the outside monitor. After the save, so a success is never reported for a status that could not be written.
$pingUrl = "$($settings['HostWatch:PingUrl'])".Trim().TrimEnd('/')
if ($pingUrl) {
    $pingProblem = $null
    if ($pingUrl -notmatch '^https://') {
        $pingProblem = 'HostWatch:PingUrl does not start with https://, so Healthchecks was not pinged. Copy the ping URL from the check on healthchecks.io and set it again.'
    } else {
        if ((Test-Failed 'PostgreSQL') -or (Test-Failed 'Local Gateway')) { $pingUrl += '/fail' }
        try { Invoke-WebRequest -Uri $pingUrl -UseBasicParsing -TimeoutSec 10 | Out-Null } catch {
            # Only the type: the exception text can repeat the URL.
            $pingProblem = "The Healthchecks ping was not delivered ($($_.Exception.GetType().Name)). Check the internet connection and HostWatch:PingUrl."
        }
    }
    if ($pingProblem) {
        $status.problems += $pingProblem
        Save-Status $status
    }
}

# PowerShell 7 reads the timestamp back as a date, Windows PowerShell as text; the cast accepts both.
if (-not $status.foldersCheckedAt -or ([DateTimeOffset]::Now - [DateTimeOffset]$status.foldersCheckedAt).TotalHours -ge $FolderScanHours) {
    $status.folders = @(foreach ($disk in $disks) {
            try { Get-TopFolderUsage $disk.DeviceID } catch {
                $status.problems += "Folder sizes on $($disk.DeviceID) could not be read ($($_.Exception.GetType().Name)). Check the drive and the watch task account's permissions."
            }
        })
    $status.foldersCheckedAt = [DateTimeOffset]::Now.ToString('o')
    $status.checkedAt = [DateTimeOffset]::Now.ToString('o')
    Save-Status $status
}

foreach ($problem in $status.problems) { Write-SailfoldWarning $problem }
Write-SailfoldHost "Wrote $statusPath."
# check-host-health.ps1 sets exit code 1 for a low drive; recording it is success here.
exit 0
