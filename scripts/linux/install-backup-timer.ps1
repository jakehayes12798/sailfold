<#
.SYNOPSIS
  Installs the daily systemd timer that runs scripts/backup-guardianeye.ps1 on an Ubuntu host. DRAFT: not yet verified on a real Linux host.
.DESCRIPTION
  Run with pwsh as the user who owns the documents and the rclone configuration; the script calls sudo itself. First create
  -EnvFile (root only) with BWS_ACCESS_TOKEN and GuardianEye__Database__BackupConnectionStringSecretId.
.PARAMETER AttachmentRoot  The folder for attached photos and videos. Use the one the gateway was installed with.
.PARAMETER Time        Daily start time, HH:mm. A run missed while the host was off starts at the next boot.
.PARAMETER Unregister  Removes the timer and service. Keeps the dumps, logs and environment file.
#>
[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z0-9._-]+:[A-Za-z0-9._/-]+$')][string]$Remote = 'gdrive-crypt:guardianeye-backups',
    [string]$LocalDir = '/var/backups/guardianeye',
    [string]$DocumentRoot = '/srv/guardianeye/documents',
    [string]$AttachmentRoot = '/srv/guardianeye/attachments',
    [string]$LogDir = '/var/log/guardianeye-backup',
    [string]$PgBin = (& (Join-Path $PSScriptRoot '../postgres-bin.ps1') -Root '/usr/lib/postgresql'),
    [string]$EnvFile = '/etc/guardianeye/backup.env',
    [ValidatePattern('^([01]\d|2[0-3]):[0-5]\d$')][string]$Time = '03:00',
    [string]$PwshPath,
    [switch]$Unregister
)

. (Join-Path (Split-Path -Parent $PSScriptRoot) 'sailfold-console.ps1')

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'linux-host.ps1')
Assert-SailfoldLinux
$units = '/etc/systemd/system'

if ($Unregister) {
    Invoke-SailfoldRoot -Purpose 'stop and disable the backup timer' -Command 'systemctl', 'disable', '--now', 'guardianeye-backup.timer'
    Invoke-SailfoldRoot -Purpose 'remove the backup units' -Command 'rm', '-f', "$units/guardianeye-backup.timer", "$units/guardianeye-backup.service"
    Invoke-SailfoldRoot -Purpose 'reload systemd' -Command 'systemctl', 'daemon-reload'
    Write-SailfoldHost 'Removed the GuardianEye backup timer.'
    return
}

$script = (Join-Path (Split-Path -Parent $PSScriptRoot) 'backup-guardianeye.ps1')
if (-not $PwshPath) { $PwshPath = (Get-Command pwsh -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source }
if (-not $PwshPath) { throw 'pwsh was not found on PATH. Install PowerShell 7, or pass -PwshPath.' }
foreach ($folder in @{ LocalDir = $LocalDir; DocumentRoot = $DocumentRoot; AttachmentRoot = $AttachmentRoot; LogDir = $LogDir; PgBin = $PgBin; EnvFile = $EnvFile }.GetEnumerator()) {
    if ($folder.Value -cnotmatch '^(/[A-Za-z0-9._-]+){2,}/?$') { throw "-$($folder.Key) '$($folder.Value)' must be an absolute path without spaces, at least two folders deep. Choose another one." }
}
if (-not $global:GuardianEyeLinuxTestHost -and $script -match '\s') { throw "The repository path '$script' contains a space, which the backup unit does not support. Clone the repository into a folder without spaces." }
Invoke-SailfoldRoot -Purpose "find $EnvFile (create it first: docs/quickstart-linux.md, Backups)" -Command 'test', '-f', $EnvFile
Invoke-SailfoldRoot -Purpose "restrict $EnvFile to root" -Command 'chmod', '0600', $EnvFile

$owner = [Environment]::UserName
foreach ($folder in $LocalDir, $LogDir) {
    Invoke-SailfoldRoot -Purpose "create $folder" -Command 'install', '-d', '-o', $owner, '-m', '0700', $folder
}
$service = Expand-SailfoldUnit -Template 'guardianeye-backup.service' -Values @{
    USER = $owner; ENV_FILE = $EnvFile; PWSH = $PwshPath; SCRIPT = $script; REMOTE = $Remote
    LOCAL_DIR = $LocalDir; DOCUMENT_ROOT = $DocumentRoot; ATTACHMENT_ROOT = $AttachmentRoot; LOG_DIR = $LogDir; PG_BIN = $PgBin
}
Install-SailfoldRootFile -Content $service -Destination "$units/guardianeye-backup.service"
Install-SailfoldRootFile -Content (Expand-SailfoldUnit -Template 'guardianeye-backup.timer' -Values @{ TIME = $Time }) -Destination "$units/guardianeye-backup.timer"
Invoke-SailfoldRoot -Purpose 'reload systemd' -Command 'systemctl', 'daemon-reload'
Invoke-SailfoldRoot -Purpose 'enable the backup timer' -Command 'systemctl', 'enable', '--now', 'guardianeye-backup.timer'
Write-SailfoldHost "OK: the backup runs daily at $Time. Run one now with: sudo systemctl start guardianeye-backup" -ForegroundColor Green
