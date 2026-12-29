<#
.SYNOPSIS
  Installs (or updates) the Sailfold gateway as a systemd service on Ubuntu Server LTS. DRAFT: not yet verified on a real Linux host.

.DESCRIPTION
  Run with PowerShell 7 (pwsh) as your own user, the one whose User Secrets hold the gateway settings; the script calls sudo itself.
  It does what scripts/install-gateway-service.ps1 does on Windows, using the same settings and database role code:
    1. Reads the gateway's User Secrets and the database connection string (with the HOST's token, BWS_ACCESS_TOKEN).
    2. Checks that the database has every migration in this checkout (it stops there, naming the missing ones, if not), creates the
       'sailfold' system user and builds the gateway in a temporary folder while the old one keeps running. It then stops the
       service, refreshes the least-privilege sailfold_gateway PostgreSQL role in one transaction and only then copies the build to
       -InstallDir. If the role step fails, the previous service is started again.
    3. Writes gateway.settings.json in -ConfigDir, readable only by root and the service.
    4. Gives the service and you access to the log, document and attachment folders, installs sailfold-gateway.service (starts at boot,
       restarts after a failure), starts it and checks /healthz.
  Re-run it after changing gateway code or User Secrets, or after a migration; use -SkipPublish if only settings or grants changed.

.PARAMETER GatewayBwsAccessToken
  The gateway's own Secrets Manager token, as a SecureString. Alternative: SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN.
.PARAMETER UseHostBwsToken
  Transitional escape hatch that runs the gateway on the host's broad token. Warns on every run. Not recommended.
.PARAMETER DryRun
  Reads the secrets and shows which settings it would write (values hidden), changing nothing.
.PARAMETER SkipPublish
  Reuse the already-published files.
.PARAMETER Uninstall
  Stops and removes the service. Leaves the settings file, the database role and the published files in place.
.PARAMETER AttachmentRoot
  The folder for attached photos and videos. Default: Sailfold:Attachments:Root from User Secrets, else
  /srv/sailfold/attachments. Pass the same folder to install-backup-timer.ps1.
.PARAMETER DotnetPath
  The system-wide dotnet executable the service runs. Default: the one on PATH.
#>
[CmdletBinding()]
param(
    [switch]$DryRun, [switch]$SkipPublish, [switch]$Uninstall,
    [securestring]$GatewayBwsAccessToken,
    [switch]$UseHostBwsToken,
    [string]$InstallDir = '/opt/sailfold/gateway',
    [string]$ConfigDir = '/etc/sailfold',
    [string]$LogDir = '/var/log/sailfold',
    [string]$DocumentRoot = '/srv/sailfold/documents',
    [string]$AttachmentRoot = '/srv/sailfold/attachments',
    [string]$DotnetPath,
    [string]$BwsPath
)

. (Join-Path (Split-Path -Parent $PSScriptRoot) 'sailfold-console.ps1')

$ErrorActionPreference = 'Stop'

$ServiceName = 'sailfold-gateway'
$ServiceUser = 'sailfold'
$DbRole      = 'sailfold_gateway'
$UnitFile    = "/etc/systemd/system/$ServiceName.service"
$ScriptsDir  = Split-Path -Parent $PSScriptRoot
$RepoRoot    = Split-Path -Parent $ScriptsDir
$Project     = Join-Path $RepoRoot 'Sailfold.Gateway'
$HealthUrl   = 'http://127.0.0.1:5180/healthz'
. (Join-Path $PSScriptRoot 'linux-host.ps1')
. (Join-Path $ScriptsDir 'gateway-bws-token.ps1')
. (Join-Path $ScriptsDir 'host-bws-token.ps1')
. (Join-Path $ScriptsDir 'gateway-settings.ps1')
. (Join-Path $ScriptsDir 'gateway-install-steps.ps1')

function Write-Step($text) { Write-SailfoldHost "==> $text" -ForegroundColor Cyan -Depth 1 }

Assert-SailfoldLinux
Assert-RetiredGatewayUnitRemoved -Uninstall:$Uninstall

if ($Uninstall) {
    Invoke-SailfoldRoot -Purpose 'stop and disable the service' -Command 'systemctl', 'disable', '--now', $ServiceName
    Invoke-SailfoldRoot -Purpose 'remove the unit file' -Command 'rm', '-f', $UnitFile
    Invoke-SailfoldRoot -Purpose 'reload systemd' -Command 'systemctl', 'daemon-reload'
    Write-SailfoldHost "Service removed. Left in place: $ConfigDir/gateway.settings.json, the '$DbRole' database role, and $InstallDir."
    return
}

foreach ($folder in @{ InstallDir = $InstallDir; ConfigDir = $ConfigDir; LogDir = $LogDir; DocumentRoot = $DocumentRoot; AttachmentRoot = $AttachmentRoot }.GetEnumerator()) {
    Assert-SailfoldLinuxPath -Name $folder.Key -Path $folder.Value
}
if (-not $DotnetPath) { $DotnetPath = (Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source }
if (-not $BwsPath) { $BwsPath = (Get-Command bws -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source }
if (-not $DotnetPath) { throw 'dotnet was not found on PATH. Install the .NET SDK system-wide (docs/quickstart-linux.md), or pass -DotnetPath.' }
if (-not $BwsPath) { throw 'bws was not found on PATH. Install the Bitwarden Secrets Manager CLI in /usr/local/bin (docs/quickstart-linux.md), or pass -BwsPath.' }
Assert-SailfoldLinuxPath -Name DotnetPath -Path $DotnetPath
Assert-SailfoldLinuxPath -Name BwsPath -Path $BwsPath

Write-Step 'Reading the gateway settings from User Secrets'
$secrets = Read-GatewayServiceSecrets -Dotnet $DotnetPath -Project $Project
$connection = Get-GatewayAdminConnection -Secrets $secrets -Dotnet $DotnetPath -RepoRoot $RepoRoot
if ($connection.Host -notin 'localhost', '127.0.0.1', '::1') { throw "The database connection string names the host '$($connection.Host)'. This installer creates the gateway's role on the local PostgreSQL only. Use a connection string with Host=localhost." }
$built = New-GatewayServiceSettings -Secrets $secrets -Connection $connection -DbRole $DbRole -LogDir $LogDir -DocumentRoot $DocumentRoot `
    -DocumentRootGiven:($PSBoundParameters.ContainsKey('DocumentRoot')) -AttachmentRoot $AttachmentRoot -AttachmentRootGiven:($PSBoundParameters.ContainsKey('AttachmentRoot')) -GatewayBwsAccessToken $GatewayBwsAccessToken -UseHostBwsToken:$UseHostBwsToken
$docRoot = $built.DocumentRoot
Assert-SailfoldLinuxPath -Name 'DocumentRoot (from Sailfold:Documents:Root)' -Path $docRoot
$AttachmentRoot = $built.AttachmentRoot
Assert-SailfoldLinuxPath -Name 'AttachmentRoot (from Sailfold:Attachments:Root)' -Path $AttachmentRoot

if ($DryRun) {
    Write-GatewaySettingsPreview -Secrets $secrets -Built $built -Connection $connection -DbRole $DbRole
    return
}

if (-not (Get-Command setfacl -ErrorAction SilentlyContinue)) { throw "setfacl was not found. Install it with 'sudo apt install acl', then run this again." }
$owner = [Environment]::UserName

Write-Step 'Checking the database migrations'
$psqlCommand = @('sudo', '-u', 'postgres', 'psql', '-p', $connection.Port, '-d', $connection.Database, '-v', 'ON_ERROR_STOP=1', '-b', '-q', '-tA', '-f', '-')
Assert-SailfoldMigrationsApplied -RepoRoot $RepoRoot -Command $psqlCommand -Database $connection.Database `
    -HowToMigrate 'Next: run ./scripts/linux/setup-database.ps1 to apply them, then run this installer again.'

Write-Step "Creating the '$ServiceUser' system user if it is missing"
Invoke-SailfoldRoot -Purpose "create the $ServiceUser user" -Command 'sh', '-c', 'id -u "$1" >/dev/null 2>&1 || useradd --system --user-group --home-dir /var/lib/sailfold --shell /usr/sbin/nologin "$1"', 'sh', $ServiceUser
Invoke-SailfoldRoot -Purpose "create $ConfigDir" -Command 'install', '-d', '-o', 'root', '-g', $ServiceUser, '-m', '0750', $ConfigDir

# Publish before stopping the service, so a build failure leaves the running gateway alone.
$staging = $null
try {
    if (-not $SkipPublish) {
        Write-Step 'Building the web app'
        . (Join-Path $ScriptsDir 'build-web-app.ps1')
        Build-SailfoldWebApp -RepoRoot $RepoRoot
        Write-Step 'Publishing the gateway'
        $staging = [IO.Directory]::CreateTempSubdirectory('sailfold-publish-').FullName
        & $DotnetPath publish $Project -c Release -o $staging --nologo -v q
        if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed. Fix the build error above and run this again; the installed service was not changed.' }
        # A folder that holds something else is never emptied. Checked here, before the service or the database role changes.
        $check = 'if [ -d "$1" ] && [ -n "$(ls -A "$1")" ] && [ ! -f "$1/Sailfold.Gateway.dll" ]; then echo "$1 is not empty and holds no earlier gateway build. Choose an empty -InstallDir." >&2; exit 1; fi'
        Invoke-SailfoldRoot -Purpose "use $InstallDir for the build" -Command 'sh', '-c', $check, 'sh', $InstallDir
    } else {
        Invoke-SailfoldRoot -Purpose "find a published gateway in $InstallDir (run without -SkipPublish)" -Command 'test', '-f', "$InstallDir/Sailfold.Gateway.dll"
    }

    $sql = Get-GatewayRoleSql -Role $DbRole -Password $built.Password -Database $connection.Database
    & sudo systemctl is-active --quiet $ServiceName
    $wasRunning = $LASTEXITCODE -eq 0
    Invoke-SailfoldGuardedRoleStep -WasRunning $wasRunning -StartCommand "sudo systemctl start $ServiceName" -Step {
        Write-Step 'Stopping the gateway service'
        Invoke-SailfoldRoot -Purpose 'stop the gateway service' -Command 'sh', '-c', '[ ! -f "$1" ] || systemctl stop "$2"', 'sh', $UnitFile, $ServiceName
        Write-Step "Creating or refreshing the '$DbRole' PostgreSQL role"
        Invoke-SailfoldRoleSql -Sql $sql -Command $psqlCommand -Role $DbRole -Password $built.Password -Database $connection.Database
    } -Restart {
        Invoke-SailfoldRoot -Purpose 'start the previous gateway service' -Command 'systemctl', 'start', $ServiceName
        Start-Sleep -Seconds 5
        Invoke-SailfoldRoot -Purpose 'keep the previous gateway service running' -Command 'systemctl', 'is-active', '--quiet', $ServiceName
    }

    Write-Step "Writing $ConfigDir/gateway.settings.json"
    Install-SailfoldRootFile -Content ($built.Settings | ConvertTo-Json -Depth 10) -Destination "$ConfigDir/gateway.settings.json" -Group $ServiceUser -Mode '0640'

    if ($staging) {
        Write-Step "Copying the new build to $InstallDir"
        # The old files are removed so a stale dependency cannot survive.
        $copy = 'rm -rf -- "$1" && mkdir -p -- "$1" && cp -R -- "$2/." "$1" && chown -R root:root "$1" && chmod -R u=rwX,go=rX "$1"'
        Invoke-SailfoldRoot -Purpose "copy the build to $InstallDir" -Command 'sh', '-c', $copy, 'sh', $InstallDir, $staging
    }
} finally {
    if ($staging) { Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue }
}
Invoke-SailfoldRoot -Purpose "find a published gateway in $InstallDir (run without -SkipPublish)" -Command 'test', '-f', "$InstallDir/Sailfold.Gateway.dll"

Write-Step 'Granting folder access'
Invoke-SailfoldRoot -Purpose "create $LogDir" -Command 'install', '-d', '-o', $ServiceUser, '-g', $ServiceUser, '-m', '0750', $LogDir
Invoke-SailfoldRoot -Purpose "let you read the logs" -Command 'setfacl', '-R', '-m', "u:${owner}:rX,d:u:${owner}:rX", $LogDir
# You own the documents; the service reads them and writes only where it has to, as on Windows.
Invoke-SailfoldRoot -Purpose "create $docRoot" -Command 'install', '-d', '-o', $owner, '-g', $ServiceUser, '-m', '0750', $docRoot
$read = "u:${owner}:rwX,u:${ServiceUser}:rX,o::---"
Invoke-SailfoldRoot -Purpose "set permissions on $docRoot" -Command 'setfacl', '-R', '-m', $read, $docRoot
Invoke-SailfoldRoot -Purpose "set default permissions on $docRoot" -Command 'setfacl', '-R', '-d', '-m', $read, $docRoot
# The gateway deletes call recordings and health data, and a finished portal sign-in imports files. Health data deletion checks every stored file first, so these stay writable without a portal too.
$writable = 'recordings', 'Pending', 'Processed', 'health'
$write = "u:${owner}:rwX,u:${ServiceUser}:rwX,o::---"
foreach ($sub in $writable) {
    $folder = "$($docRoot.TrimEnd('/'))/$sub"
    Invoke-SailfoldRoot -Purpose "create $folder" -Command 'install', '-d', '-o', $owner, '-g', $ServiceUser, '-m', '0770', $folder
    Invoke-SailfoldRoot -Purpose "set permissions on $folder" -Command 'setfacl', '-R', '-m', $write, $folder
    Invoke-SailfoldRoot -Purpose "set default permissions on $folder" -Command 'setfacl', '-R', '-d', '-m', $write, $folder
}

# The gateway adds and removes attached photos and videos; you read them for the backup. Folders it creates inherit these rights.
foreach ($folder in $AttachmentRoot, "$AttachmentRoot/photos") {
    Invoke-SailfoldRoot -Purpose "create $folder" -Command 'install', '-d', '-o', $owner, '-g', $ServiceUser, '-m', '0770', $folder
}
Invoke-SailfoldRoot -Purpose "set permissions on $AttachmentRoot" -Command 'setfacl', '-R', '-m', $write, $AttachmentRoot
Invoke-SailfoldRoot -Purpose "set default permissions on $AttachmentRoot" -Command 'setfacl', '-R', '-d', '-m', $write, $AttachmentRoot

Write-Step "Installing and starting $ServiceName"
$unit = Expand-SailfoldUnit -Template 'sailfold-gateway.service' -Values @{
    USER = $ServiceUser; INSTALL_DIR = $InstallDir.TrimEnd('/'); DOTNET = $DotnetPath; BWS_DIR = ($BwsPath -replace '/[^/]+$', '')
    CONFIG_FILE = "$($ConfigDir.TrimEnd('/'))/gateway.settings.json"; LOG_DIR = $LogDir; DOCUMENT_ROOT = $docRoot; ATTACHMENT_ROOT = $AttachmentRoot
}
Install-SailfoldRootFile -Content $unit -Destination $UnitFile
Invoke-SailfoldRoot -Purpose 'reload systemd' -Command 'systemctl', 'daemon-reload'
Invoke-SailfoldRoot -Purpose 'enable the service at boot' -Command 'systemctl', 'enable', $ServiceName
Invoke-SailfoldRoot -Purpose 'start the service' -Command 'systemctl', 'restart', $ServiceName

$healthy = $false
for ($i = 0; $i -lt 30 -and -not $healthy; $i++) {
    Start-Sleep -Seconds 1
    try { $healthy = (Invoke-WebRequest $HealthUrl -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200 } catch { }
}
if (-not $healthy) { throw "$ServiceName was installed but $HealthUrl did not answer 200 within 30 seconds. Read 'sudo journalctl -u $ServiceName -n 100' and $LogDir/sailfold-gateway.log, fix the cause and run this again." }
Write-SailfoldHost "OK: $ServiceName is running and $HealthUrl answers 200. It starts at boot and restarts after a failure." -ForegroundColor Green
