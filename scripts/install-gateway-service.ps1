<#
.SYNOPSIS
  Installs (or updates) the Sailfold gateway as a Windows service that starts at boot, restarts itself after a
  crash, and runs as a limited virtual account instead of as you. DRAFT: review before running.

.DESCRIPTION
  Run from an ELEVATED PowerShell prompt (Windows PowerShell 5.1 or PowerShell 7), as the same Windows user whose User Secrets hold the gateway settings.
  What it does:
    1. Checks that the database has every migration in this checkout (it stops here, naming the missing ones, if not), then builds
       the gateway in a temporary folder while the old one keeps running. It then stops any hand-started gateway and the service,
       refreshes the database role (step 3) and only then copies the build to -InstallDir (default C:\Dev\sailfold\gateway).
       The role script runs in one transaction; if it fails, the previous service is started again.
    2. Reads the gateway's User Secrets and the shared database connection string from Bitwarden Secrets Manager (with the HOST's token, BWS_ACCESS_TOKEN, only to read that
       one secret), then writes the Gateway:* settings (never the dev signing key) to gateway.settings.json in -ConfigDir (default C:\ProgramData\Sailfold), readable only
       by SYSTEM, Administrators and the service. When an integration that reads Secrets Manager is configured (document encryption, Plaid, a health portal, Google, smart home, web sign-in, web push or hosted pet Ask), the file also carries the GATEWAY'S OWN Secrets Manager
       token (a separate machine account limited to the gateway project): -GatewayBwsAccessToken or SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN. The host's broad token is never
       written there, and the installer refuses to run without a gateway token instead of falling back to it (see -UseHostBwsToken).
    3. Creates a least-privilege Postgres role (sailfold_gateway) with the grants in scripts/sql/gateway-role.sql: it cannot
       change the schema, can only append to the audit and change logs, can only read the household,
       sign-in links and guardianships, and can delete from the tables the script names. A new random password goes
       into the settings file and nowhere else. The Pets Lens you run locally keeps its own connection.
    4. Creates the service 'SailfoldGateway' (delayed auto-start, depends on PostgreSQL, restarts on failure)
       running as NT SERVICE\SailfoldGateway, and grants that account only the folder access it needs.
    5. Starts it and checks /healthz.
  6. Registers the 'Sailfold host watch' task (scripts/watch-host.ps1) as you, for storage and service status and alerts.
  The gateway logs to the 'gateway' folder under -LogDir, the only part of it the service can reach. Folders above the program
  and log folders are changed so that other local accounts cannot write to them (see Protect-SailfoldFolderPath). On the folders
  Sailfold uses, the permissions of every account but SYSTEM, Administrators, you and the service are removed.
  Folder options: -InstallDir, -ConfigDir, -LogDir (default C:\Dev\logs) and -DocumentRoot (default C:\Dev\sailfold-documents; a
  passed value overrides the Sailfold:Documents:Root User Secret), and -AttachmentRoot (default D:\Sailfold\attachments, for attached photos). Re-run it after changing gateway code or User Secrets (for example to add a user); use -SkipPublish if only the
  settings changed. Nothing in it opens the gateway to the network: it stays on 127.0.0.1, reached through Funnel.

.PARAMETER PostgresAdmin
  A Postgres superuser (default 'postgres') used only to create the gateway role. The script asks for its password
  once, first thing, so the rest runs unattended, and does not store it. The application's own login cannot create roles, by design.
.PARAMETER PostgresAdminPassword
  Optional. Supplied by republish-all.ps1 so it can ask once at the start of a release; when omitted the script asks.
.PARAMETER GatewayBwsAccessToken
  The access token of the gateway's own Secrets Manager machine account, as a SecureString (for example: Read-Host 'Gateway token' -AsSecureString).
  Alternative: set SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN in the elevated session. Needed whenever document encryption, Plaid, a health portal, Google, smart home, web sign-in, web push or hosted pet Ask is configured.
  It must not be the same as BWS_ACCESS_TOKEN. To rotate it, run again with -SkipPublish and the new token.
.PARAMETER UseHostBwsToken
  Transitional escape hatch: copy the host's broad BWS_ACCESS_TOKEN into the gateway settings instead of a gateway token. Warns on every run. Not recommended: a
  compromised gateway could then read every secret in the Secrets Manager project the host token reaches.
.PARAMETER DryRun
  Reads the secrets and shows which settings it would write (values hidden), changing nothing. Needs no elevation.
.PARAMETER SkipPublish
  Reuse the already-published files.
.PARAMETER Uninstall
  Stops and removes the service and the host watch task. Leaves the settings file, the Postgres role and the published files in place.
#>
[CmdletBinding()]
param(
    [switch]$DryRun, [switch]$SkipPublish, [switch]$Uninstall,
    [string]$PostgresAdmin = 'postgres',
    [securestring]$PostgresAdminPassword,
    [securestring]$GatewayBwsAccessToken,
    [switch]$UseHostBwsToken,
    [string]$InstallDir = 'C:\Dev\sailfold\gateway',
    [string]$ConfigDir = 'C:\ProgramData\Sailfold',
    [string]$LogDir = 'C:\Dev\logs',
    [string]$DocumentRoot = 'C:\Dev\sailfold-documents',
    [string]$AttachmentRoot = 'D:\Sailfold\attachments'
)

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')

$ErrorActionPreference = 'Stop'

$ServiceName   = 'SailfoldGateway'
$ServiceAcct   = "NT SERVICE\$ServiceName"
$InteractiveAcct = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$ConfigFile    = Join-Path $ConfigDir 'gateway.settings.json'
$DbRole        = 'sailfold_gateway'
$RepoRoot      = Split-Path -Parent $PSScriptRoot
$Project       = Join-Path $RepoRoot 'Sailfold.Gateway'
$HealthUrl     = 'http://127.0.0.1:5180/healthz'

. (Join-Path $PSScriptRoot 'retired-gateway.ps1')
Assert-RetiredGatewayServiceRemoved -Uninstall:$Uninstall
. (Join-Path $PSScriptRoot 'set-private-folder-acl.ps1')
. (Join-Path $PSScriptRoot 'gateway-bws-token.ps1')
. (Join-Path $PSScriptRoot 'host-bws-token.ps1')
. (Join-Path $PSScriptRoot 'gateway-settings.ps1')
. (Join-Path $PSScriptRoot 'gateway-document-acl.ps1')
. (Join-Path $PSScriptRoot 'postgres-service.ps1')
. (Join-Path $PSScriptRoot 'elevation.ps1')
. (Join-Path $PSScriptRoot 'gateway-install-steps.ps1')
$GatewayLogDir = Get-GatewayLogFolder -LogDir $LogDir

function Write-Step($text) { Write-SailfoldHost "==> $text" -ForegroundColor Cyan -Depth 1 }

if (-not $DryRun -and -not (Test-SailfoldAdmin)) { throw 'Run this from an elevated (Run as administrator) PowerShell prompt, or use -DryRun.' }

$dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
if ($dotnetCmd) { $dotnet = $dotnetCmd.Source } else { $dotnet = $null }
if (-not $dotnet -and (Test-Path 'C:\Program Files\dotnet\dotnet.exe')) { $dotnet = 'C:\Program Files\dotnet\dotnet.exe' }
if (-not $dotnet) { throw 'dotnet was not found on PATH.' }

# --== Uninstall ==-- #
if ($Uninstall) {
    if (Get-Service $ServiceName -ErrorAction SilentlyContinue) {
        Stop-Service $ServiceName -ErrorAction SilentlyContinue
        sc.exe delete $ServiceName | Out-Null
        & (Join-Path $PSScriptRoot 'watch-host.ps1') -Unregister
        Write-SailfoldHost "Service removed. Left in place: $ConfigFile, the '$DbRole' Postgres role, and $InstallDir."
    } else { Write-SailfoldHost 'Service is not installed.' }
    return
}

# --== Ask for the Postgres admin password up front, so the rest runs unattended ==-- #
if (-not $DryRun) {
    $adminSecure = $PostgresAdminPassword
    if (-not $adminSecure) { $adminSecure = Read-Host (Add-SailfoldSourceTag "Password for the Postgres superuser '$PostgresAdmin' (used only to create the role; not stored)") -AsSecureString }
}

# --== Read the gateway's User Secrets and build the settings (shared with scripts/linux/install-gateway-service.ps1) ==-- #
Write-Step 'Reading the gateway settings from User Secrets'
$secrets = Read-GatewayServiceSecrets -Dotnet $dotnet -Project $Project
$connection = Get-GatewayAdminConnection -Secrets $secrets -Dotnet $dotnet -RepoRoot $RepoRoot
$dbHost = $connection.Host; $dbPort = $connection.Port; $dbName = $connection.Database
$built = New-GatewayServiceSettings -Secrets $secrets -Connection $connection -DbRole $DbRole -LogDir $GatewayLogDir -DocumentRoot $DocumentRoot `
    -DocumentRootGiven:($PSBoundParameters.ContainsKey('DocumentRoot')) -AttachmentRoot $AttachmentRoot -AttachmentRootGiven:($PSBoundParameters.ContainsKey('AttachmentRoot')) -GatewayBwsAccessToken $GatewayBwsAccessToken -UseHostBwsToken:$UseHostBwsToken
$settings = $built.Settings; $newPassword = $built.Password; $docRoot = $built.DocumentRoot; $healthSystemsOn = $built.HealthSystemsOn
$AttachmentRoot = $built.AttachmentRoot

if ($DryRun) {
    Write-GatewaySettingsPreview -Secrets $secrets -Built $built -Connection $connection -DbRole $DbRole
    return
}

# --== The database must be up to date before anything is touched ==-- #
Write-Step 'Checking the database migrations'
$psql = & (Join-Path $PSScriptRoot 'postgres-bin.ps1') -Psql
if (-not $psql) { throw 'psql.exe was not found on PATH or in PostgreSQL 18 or 17. Add PostgreSQL''s bin folder to PATH, then run this again.' }
$psqlCommand = @($psql, '-h', $dbHost, '-p', $dbPort, '-U', $PostgresAdmin, '-d', $dbName, '-v', 'ON_ERROR_STOP=1', '-b', '-q', '-tA', '-f', '-')
$env:PGPASSWORD = ConvertTo-SailfoldPlainText $adminSecure
try {
    Assert-SailfoldMigrationsApplied -RepoRoot $RepoRoot -Command $psqlCommand -Database $dbName `
        -HowToMigrate 'Next: run .\scripts\republish-all.ps1 (it stops the gateway, migrates and reinstalls), or run ''dotnet run --project Sailfold.Gateway -- --migrate'' and then this installer again.'
    # Which server the gateway connects to decides which Windows service it depends on.
    $serverVersion = "$(Invoke-SailfoldInstallSql -Sql 'SHOW server_version_num;' -Command $psqlCommand -Failure "Could not read the version of the PostgreSQL server on ${dbHost}:$dbPort. Nothing was changed" -NextStep 'Check that PostgreSQL is running, then run the installer again.')"
} finally { Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue }

# --== Build the web app first, so a failure leaves the running gateway alone ==-- #
if (-not $SkipPublish) {
    Write-Step 'Building the web app'
    . (Join-Path $PSScriptRoot 'build-web-app.ps1')
    Build-SailfoldWebApp -RepoRoot $RepoRoot
} elseif (-not (Test-Path (Join-Path $InstallDir 'Sailfold.Gateway.exe'))) { throw "Nothing published at $InstallDir. Run again without -SkipPublish. Nothing was changed." }

# --== Folders other accounts must not be able to replace (before stopping, so a refusal leaves the gateway running) ==-- #
Write-Step 'Protecting the program and log folders'
foreach ($folder in $InstallDir, $GatewayLogDir) {
    New-Item -ItemType Directory -Force $folder | Out-Null
    Protect-SailfoldFolderPath -Path $folder -InteractiveAccount $InteractiveAcct
}
# Files left from earlier installs: whoever owns one can give itself write access to it again.
Assert-SailfoldTrustedTreeOwner -Path $InstallDir -InteractiveAccount $InteractiveAcct

New-Item -ItemType Directory -Force $ConfigDir | Out-Null
Assert-SailfoldTrustedOwner -Path $ConfigDir -InteractiveAccount $InteractiveAcct

$staging = $null
try {
    # --== Publish beside the install folder while the old gateway keeps running ==-- #
    if (-not $SkipPublish) {
        Write-Step 'Publishing the gateway'
        $staging = $InstallDir.TrimEnd('\') + '.staging-' + [guid]::NewGuid().ToString('N')
        New-Item -ItemType Directory $staging | Out-Null
        # Only administrators can change what will run as the service.
        Set-SailfoldPrivateFolderAcl -Path $staging
        & $dotnet publish $Project -c Release -o $staging --nologo -v q
        if ($LASTEXITCODE -ne 0) { throw "Publishing $Project failed (exit $LASTEXITCODE). The installed gateway was not touched. Read the dotnet output above, fix it and run the installer again." }
    }

    # --== Stop anything holding the files or the port, then refresh the least-privilege Postgres role ==-- #
    $sql = Get-GatewayRoleSql -Role $DbRole -Password $newPassword -Database $dbName
    $previousService = Get-Service $ServiceName -ErrorAction SilentlyContinue
    $wasRunning = [bool]($previousService -and $previousService.Status -ne 'Stopped')
    Invoke-SailfoldGuardedRoleStep -WasRunning $wasRunning -StartCommand "Start-Service $ServiceName" -Step {
        Write-Step 'Stopping the gateway (service and any hand-started copy)'
        if ($previousService) { Stop-Service $ServiceName -ErrorAction SilentlyContinue }
        Get-CimInstance Win32_Process | Where-Object { $_.CommandLine -match '(GuardianEye|Sailfold)\.Gateway' -and $_.ProcessId -ne $PID } |
            ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
        Start-Sleep -Seconds 2

        Write-Step "Creating or refreshing the '$DbRole' Postgres role"
        $env:PGPASSWORD = ConvertTo-SailfoldPlainText $adminSecure
        try { Invoke-SailfoldRoleSql -Sql $sql -Command $psqlCommand -Role $DbRole -Password $newPassword -Database $dbName }
        finally { Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue }
    } -Restart {
        Start-Service $ServiceName
        Start-Sleep -Seconds 5
        $now = (Get-Service $ServiceName).Status
        if ($now -ne 'Running') { throw "The service '$ServiceName' is $now five seconds after it was started." }
    }

    # --== Settings file (written before the ACLs are tightened; contains the new DB password) ==-- #
    Write-Step "Writing $ConfigFile"
    # The service does not exist yet on a first install, so its account cannot be named here; it is granted after the service is created. The unelevated account gets no access: the file holds the gateway's secrets.
    Set-SailfoldPrivateFolderAcl -Path $ConfigDir
    $settings | ConvertTo-Json -Depth 10 | Set-Content -Path $ConfigFile -Encoding utf8

    if ($staging) {
        Write-Step "Copying the new build to $InstallDir"
        # The old files are removed first, or a stale dependency (such as an older database provider) survives.
        if (Test-Path (Join-Path $InstallDir 'Sailfold.Gateway.exe')) { Get-ChildItem $InstallDir -Force | Remove-Item -Recurse -Force }
        Copy-Item -Path (Join-Path $staging '*') -Destination $InstallDir -Recurse -Force
    }
} finally {
    if ($staging) { Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue }
}
if (-not (Test-Path (Join-Path $InstallDir 'Sailfold.Gateway.exe'))) { throw "Nothing published at $InstallDir. Run again without -SkipPublish." }

# --== The service ==-- #
Write-Step "Creating or updating the '$ServiceName' service"
$pgServices = @(Get-Service 'postgresql*' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)
$pgService = Select-SailfoldPostgresService -ServiceName $pgServices -ServerVersionNum $serverVersion
$binPath = "`"$InstallDir\Sailfold.Gateway.exe`""
if (Get-Service $ServiceName -ErrorAction SilentlyContinue) {
    sc.exe config $ServiceName binPath= $binPath start= delayed-auto obj= $ServiceAcct | Out-Null
} else {
    sc.exe create $ServiceName binPath= $binPath start= delayed-auto obj= $ServiceAcct DisplayName= 'Sailfold Gateway' | Out-Null
}
if ($LASTEXITCODE -ne 0) { throw "Could not create or configure the service '$ServiceName' (sc.exe exit $LASTEXITCODE). Run from an elevated prompt, close the Services console if it is open, then run the installer again." }
if ($pgService) { sc.exe config $ServiceName depend= $pgService | Out-Null }
elseif ($pgServices) {
    Write-SailfoldWarning "No PostgreSQL service matches the server on ${dbHost}:$dbPort (version number '$serverVersion'; installed: $($pgServices -join ', ')), so the gateway's service dependency was left as it was. Set it from an elevated prompt: sc.exe config $ServiceName depend= <service name>"
}
sc.exe description $ServiceName 'Sailfold MCP gateway (loopback only; exposed through Tailscale Funnel).' | Out-Null
sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/5000/restart/60000 | Out-Null
New-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName" -Name Environment -PropertyType MultiString -Force `
    -Value @("SAILFOLD_GATEWAY_CONFIG=$ConfigFile", 'DOTNET_ENVIRONMENT=Production', 'ASPNETCORE_ENVIRONMENT=Production') | Out-Null

# --== Folder permissions for the service account only ==-- #
Write-Step 'Granting the service account its folder access'
Set-SailfoldPrivateFolderAcl -Path $ConfigDir -ServiceAccount $ServiceAcct -ServiceAccess R
Set-SailfoldPrivateFolderAcl -Path $InstallDir -InteractiveAccount $InteractiveAcct -InteractiveAccess R -ServiceAccount $ServiceAcct -ServiceAccess RX
Set-GatewayLogFolderAcl -LogDir $LogDir -InteractiveAccount $InteractiveAcct -ServiceAccount $ServiceAcct
Set-GatewayDocumentFolderAcl -DocumentRoot $docRoot -InteractiveAccount $InteractiveAcct -ServiceAccount $ServiceAcct
Set-GatewayAttachmentFolderAcl -AttachmentRoot $AttachmentRoot -InteractiveAccount $InteractiveAcct -ServiceAccount $ServiceAcct

# --== Host watch ==-- #
Write-Step 'Registering the storage and service watch'
# The status file goes beside the Gateway log, where the service can read it; the backup log stays in the log folder.
$backupLog = Join-Path $LogDir 'sailfold-backup.log'
try { & (Join-Path $PSScriptRoot 'watch-host.ps1') -Register -LogDir $GatewayLogDir -BackupLogPath $backupLog -PostgresPort $dbPort } catch {
    Write-SailfoldWarning "The host watch task was not registered ($($_.Exception.Message)), so storage status and alerts stay off. Fix the cause and run .\scripts\watch-host.ps1 -Register -LogDir '$GatewayLogDir' -BackupLogPath '$backupLog' -PostgresPort $dbPort from an elevated prompt." -ErrorRecord $_
}

# --== Start and check ==-- #
Write-Step 'Starting the service'
Start-Service $ServiceName
$healthy = $false
for ($i = 0; $i -lt 30 -and -not $healthy; $i++) {
    Start-Sleep -Seconds 1
    try { $healthy = (Invoke-WebRequest $HealthUrl -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200 } catch { }
}
$status = (Get-Service $ServiceName).Status
if ($healthy) {
    Write-SailfoldHost "OK: '$ServiceName' is $status and $HealthUrl answers 200. It will start at boot and restart itself after a crash." -ForegroundColor Green
    Write-SailfoldHost "Logs: $GatewayLogDir\sailfold-gateway.log. After changing User Secrets (for example adding a user), re-run: .\scripts\install-gateway-service.ps1 -SkipPublish"
} else {
    Write-SailfoldWarning "The service is $status but /healthz did not answer. Check $GatewayLogDir\sailfold-gateway.log and Windows Event Viewer (Application) for 'SailfoldGateway'."
    exit 1
}


