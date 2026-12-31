<#
.SYNOPSIS
  Backs up Sailfold: a PostgreSQL dump, the document store, attached photos and videos, copied to an encrypted rclone remote.

.DESCRIPTION
  1. pg_dump (custom format) of the sailfold database, verified with pg_restore --list.
  2. Keeps the last N dumps locally (C:\Dev\backups by default).
  3. Uploads the dump, the documents folder and the attached photos through an rclone remote. Use an rclone "crypt" remote layered
     over Google Drive so the provider only ever holds ciphertext. Uploads use "copy", never "sync", so a mistaken
     deletion here cannot erase the off-site copy. Old off-site dumps are pruned by age. The first upload of each month
     also goes to a db-monthly folder on the remote, where copies are kept for 12 months.
  4. Copies attached videos last, only as far as -VideoReserveGB stays free, so they cannot stop the database backup.

  The dump runs as the read-only role created by setup-backup-role.ps1, which can read every table and write
  none. Its connection string is read from Bitwarden Secrets Manager using the secret id in
  Sailfold__Database__BackupConnectionStringSecretId. If PGPASSWORD is set, it is used as that role's password
  instead. The password is never written to disk or logged.

.PARAMETER Remote      rclone destination, e.g. "gdrive-crypt:sailfold-backups". Default is that value. It must be a crypt remote.
.PARAMETER DocumentRoot  The document folder. When not passed, the Gateway's Sailfold:Documents:Root User Secret, else
                         C:\Dev\sailfold-documents. The run fails if the folder is missing, or if the default is passed while
                         the secret names another folder.
.PARAMETER AttachmentRoot  The attachment folder (Sailfold:Attachments:Root). Its photos and videos folders are copied.
                         Default D:\Sailfold\attachments.
.PARAMETER VideoReserveGB  Free space, in GB, that the video copy must leave on the target. Default 10.
.PARAMETER SkipUpload  Make the local dump only (use before rclone is configured).
.PARAMETER Register    Register a daily scheduled task (03:00, runs when the PC is next on if a run was missed) and exit.
.PARAMETER Unregister  Remove the scheduled task and exit.
#>
[CmdletBinding()]
param(
    [string]$Remote = 'gdrive-crypt:sailfold-backups',
    [string]$LocalDir = 'C:\Dev\backups',
    [string]$DocumentRoot = 'C:\Dev\sailfold-documents',
    [string]$AttachmentRoot = 'D:\Sailfold\attachments',
    [string]$LogDir = 'C:\Dev\logs',
    [string]$PgBin = (& (Join-Path $PSScriptRoot 'postgres-bin.ps1')),
    [int]$KeepLocal = 14,
    [int]$KeepRemoteDays = 30,
    [int]$VideoReserveGB = 10,
    [switch]$SkipUpload,
    [switch]$Register,
    [switch]$Unregister
)

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')

$ErrorActionPreference = 'Stop'
$defaultDocumentRoot = 'C:\Dev\sailfold-documents'
$taskName = 'Sailfold backup'
$logFile = Join-Path $LogDir 'sailfold-backup.log'
$onLinux = [bool](Get-Variable -Name IsLinux -ValueOnly -ErrorAction SilentlyContinue)
$exeSuffix = if ($onLinux) { '' } else { '.exe' }
. (Join-Path $PSScriptRoot 'set-private-folder-acl.ps1')

function Write-Log([string]$msg, [Management.Automation.ErrorRecord]$ErrorRecord) {
    # -Depth 1 names the caller.
    $line = '{0:yyyy-MM-dd HH:mm:ss} {1}' -f (Get-Date), $msg
    Write-SailfoldHost $line -Depth 1 -ErrorRecord $ErrorRecord
    New-Item -ItemType Directory -Force (Split-Path $logFile) | Out-Null
    Add-Content -Path $logFile -Value (Add-SailfoldSourceTag $line -Depth 1 -ErrorRecord $ErrorRecord)
}

if ($onLinux -and ($Register -or $Unregister)) {
    throw 'Windows Task Scheduler is not available on Linux. Use scripts/linux/install-backup-timer.ps1 (with -Unregister to remove the systemd timer).'
}

if ($Unregister) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
    Write-SailfoldHost "Removed scheduled task '$taskName'."
    return
}

if ($Register) {
    $self = (Resolve-Path $PSCommandPath).Path
    $taskArgs = "-NoProfile -ExecutionPolicy Bypass -File `"$self`" -Remote `"$Remote`" -LocalDir `"$LocalDir`" -AttachmentRoot `"$AttachmentRoot`" -LogDir `"$LogDir`" -PgBin `"$PgBin`" -KeepLocal $KeepLocal -KeepRemoteDays $KeepRemoteDays -VideoReserveGB $VideoReserveGB"
    # Left out unless chosen, so each run follows Sailfold:Documents:Root.
    if ($PSBoundParameters.ContainsKey('DocumentRoot')) { $taskArgs += " -DocumentRoot `"$DocumentRoot`"" }
    $exe = (Get-Command pwsh -ErrorAction SilentlyContinue).Source
    if (-not $exe) { $exe = (Get-Command powershell).Source }
    $action = New-ScheduledTaskAction -Execute $exe -Argument $taskArgs
    $trigger = New-ScheduledTaskTrigger -Daily -At 3:00AM
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Hours 2)
    Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings `
        -Description 'Daily Sailfold database dump and encrypted off-site copy' -Force | Out-Null
    Write-SailfoldHost "Registered '$taskName' (daily 03:00, runs as the current user while signed in; a missed run starts when the PC is next on)."
    return
}

# Permissions are tightened on every run on a best-effort basis. A failure here (for example a folder created by an elevated process that
# this account may write to but cannot change permissions on) is logged below and must never stop the backup.
$aclWarning = $null
$aclError = $null
try {
    if ($onLinux) {
        New-Item -ItemType Directory -Force $LocalDir | Out-Null
        [IO.File]::SetUnixFileMode($LocalDir, [IO.UnixFileMode]'UserRead, UserWrite, UserExecute')
    } else {
    $interactive = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    New-Item -ItemType Directory -Force $LocalDir | Out-Null
    New-Item -ItemType Directory -Force (Split-Path $logFile) | Out-Null
    Set-SailfoldPrivateFolderAcl -Path $LocalDir -InteractiveAccount $interactive -InteractiveAccess M
    if (-not (Test-Path -LiteralPath $logFile)) { New-Item -ItemType File -Path $logFile | Out-Null }
    Set-SailfoldPrivateFileAcl -Path $logFile -InteractiveAccount $interactive -InteractiveAccess M
    }
} catch { $aclWarning = $_.Exception.Message; $aclError = $_ }

try {
    if ($aclWarning) {
        Write-Log "WARNING: could not tighten permissions on the backup folder or log: $aclWarning The backup continues with the permissions already in place. To fix it, run the installer or this script once from an elevated PowerShell as the Windows user that owns Sailfold." -ErrorRecord $aclError
    }
    # --== Database password (never logged) ==-- #
    $password = $env:PGPASSWORD
    if (-not $password) {
        . "$PSScriptRoot\guardianeye-database-secret.ps1"
        $cs = Get-SailfoldDatabaseConnectionString @() 'Sailfold__Database__BackupConnectionStringSecretId'
        . "$PSScriptRoot\connection-string.ps1"
        $parts = ConvertFrom-SailfoldConnectionString $cs
        $password = $parts['Password']; $dbUser = $parts['Username']; $dbName = $parts['Database']; $dbHost = $parts['Host']; $dbPort = $parts['Port']
    }
    if (-not $dbUser) { $dbUser = 'sailfold_backup' }
    if (-not $dbName) { $dbName = 'sailfold' }
    if (-not $dbHost) { $dbHost = 'localhost' }
    if (-not $dbPort) { $dbPort = '5432' }
    $env:PGPASSWORD = $password

    # --== Dump ==-- #
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    New-Item -ItemType Directory -Force $LocalDir | Out-Null
    $dump = Join-Path $LocalDir "sailfold-$stamp.dump"
    . "$PSScriptRoot\sailfold-backup-dump.ps1"
    Invoke-SailfoldDump (Join-Path $PgBin "pg_dump$exeSuffix") @(
        '-h', $dbHost, '-p', $dbPort, '-U', $dbUser, '-d', $dbName, '-Fc',
        '--exclude-table-data=core.location_observation', '--exclude-table-data=core.location_sharing',
        '-f', $dump
    )
    & (Join-Path $PgBin "pg_restore$exeSuffix") --list $dump | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'The dump was written but pg_restore cannot read it.' }
    $size = [math]::Round((Get-Item $dump).Length / 1KB)
    Write-Log "Dump OK: $dump ($size KB)"

    Get-ChildItem $LocalDir -Filter 'sailfold-*.dump' | Sort-Object LastWriteTime -Descending | Select-Object -Skip $KeepLocal | Remove-Item -Force

    # --== Off-site ==-- #
    if ($SkipUpload) {
        Write-Log 'Upload skipped (-SkipUpload). Local copies only.'
        return
    }

    $rclone = (Get-Command rclone -ErrorAction SilentlyContinue).Source
    if (-not $rclone) { throw 'rclone is not installed (Windows: winget install Rclone.Rclone; Ubuntu: sudo apt install rclone). Local dump kept; nothing was uploaded.' }
    . "$PSScriptRoot\sailfold-backup-remote.ps1"
    Assert-SailfoldEncryptedRemote $rclone $Remote

    & $rclone copy $dump "$Remote/db" --retries 3
    if ($LASTEXITCODE -ne 0) { throw "rclone failed to upload the dump '$dump' to '$Remote/db' (exit $LASTEXITCODE). The local dump is kept. Check the network and the rclone remote sign-in, then run the backup again." }
    . "$PSScriptRoot\user-secrets.ps1"
    . "$PSScriptRoot\sailfold-backup-documents.ps1"
    $reschedule = if ($onLinux) { 're-run scripts/linux/install-backup-timer.ps1' } else { 're-run with -Register' }
    $configuredRoot = $null
    try {
        $gatewayProject = Join-Path (Split-Path -Parent $PSScriptRoot) 'Sailfold.Gateway'
        $configuredRoot = (Read-SailfoldUserSecrets -Project $gatewayProject)['Sailfold:Documents:Root']
    } catch {
        Write-Log "WARNING: could not check Sailfold:Documents:Root, so '$DocumentRoot' is used. $($_.Exception.Message)" -ErrorRecord $_
    }
    $documents = Resolve-SailfoldBackupDocumentRoot -Requested $DocumentRoot -Given $PSBoundParameters.ContainsKey('DocumentRoot') `
        -Default $defaultDocumentRoot -Configured $configuredRoot -Reschedule $reschedule
    $DocumentRoot = $documents.Path
    if ($documents.Warning) { Write-Log "WARNING: $($documents.Warning)" }
    # A missing or wrong folder fails the run, but only at the end, so everything else is still copied.
    $documentProblem = $documents.Failure
    if ($documentProblem) { Write-Log "WARNING: $documentProblem" }
    if (Test-Path -LiteralPath $DocumentRoot -PathType Container) {
        & $rclone copy $DocumentRoot "$Remote/documents" --retries 3
        if ($LASTEXITCODE -ne 0) { throw "rclone failed to upload the documents from '$DocumentRoot' to '$Remote/documents' (exit $LASTEXITCODE). Read the rclone message above, fix it and run the backup again." }
    } else {
        $documentProblem = "No documents were copied: there is no document folder at '$DocumentRoot'. Pass -DocumentRoot with the folder set by Sailfold:Documents:Root (and $reschedule with it)."
        Write-Log "WARNING: $documentProblem"
    }
    # "copy" keeps removed photos off-site. Videos are copied further down, after everything that must not be crowded out.
    # Not Join-Path: it throws when the drive does not exist, which would stop the run before old dumps are pruned.
    $photos = [IO.Path]::Combine($AttachmentRoot, 'photos')
    if (Test-Path -LiteralPath $photos) {
        & $rclone copy $photos "$Remote/attachments/photos" --retries 3
        if ($LASTEXITCODE -ne 0) { throw "rclone failed to upload the attached photos from '$photos'." }
    } else {
        $reschedule = if ($onLinux) { 're-run scripts/linux/install-backup-timer.ps1 with it' } else { 're-run with -Register' }
        Write-Log "WARNING: no attached photos folder at '$photos', so no photos were copied. If photos have been attached, pass -AttachmentRoot with the folder set by Sailfold:Attachments:Root (and $reschedule)."
    }
    & $rclone delete "$Remote/db" --min-age "${KeepRemoteDays}d" | Out-Null
    $remoteDumps = (& $rclone lsf "$Remote/db" | Measure-Object).Count
    # Before the videos, so a full target cannot keep the month without its copy.
    . "$PSScriptRoot\sailfold-backup-monthly.ps1"
    Write-Log (Copy-SailfoldMonthlyDump $rclone $dump "$Remote/db-monthly")
    # Before "Off-site OK", so the host health check reports a night without the videos as a failed backup.
    . "$PSScriptRoot\sailfold-backup-videos.ps1"
    Write-Log (Copy-SailfoldVideos $rclone ([IO.Path]::Combine($AttachmentRoot, 'videos')) "$Remote/attachments/videos" ($VideoReserveGB * 1GB))
    if ($documentProblem) { throw $documentProblem }
    Write-Log "Off-site OK: $Remote ($remoteDumps dumps held)."
}
catch {
    Write-Log "FAILED: $($_.Exception.Message)" -ErrorRecord $_
    exit 1
}
finally { Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue }
