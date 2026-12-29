# Checks the Linux host scripts against stand-ins for sudo, dotnet, npm, bws and the web request, so nothing on this machine changes.
# Where systemd-analyze exists (the CI runner), the filled unit files are also checked by systemd itself.
$ErrorActionPreference = 'Stop'
$scripts = Join-Path $PSScriptRoot '../scripts'
. (Join-Path $scripts 'linux/linux-host.ps1')
. (Join-Path $scripts 'gateway-install-steps.ps1')

function Assert-True($Condition, [string]$Message) { if (-not $Condition) { throw "Assertion failed: $Message" } }
function Assert-Throws([scriptblock]$Body, [string]$Pattern, [string]$Message) {
    try { & $Body } catch { Assert-True ($_.Exception.Message -like $Pattern) "$Message (got: $($_.Exception.Message))"; return }
    throw "Assertion failed: $Message (nothing was thrown)"
}

$global:geCalls = [Collections.Generic.List[string]]::new()
$global:geFiles = @{}
$global:geSql = [Collections.Generic.List[string]]::new()
function global:sudo {
    $global:geCalls.Add($args -join ' ')
    if ($args[0] -eq 'install' -and $args[1] -eq '-o') { $global:geFiles[$args[-1]] = Get-Content -LiteralPath $args[-2] -Raw }
    $global:LASTEXITCODE = 0
    if ($args -contains 'psql') {
        $text = $input | Out-String
        $global:geSql.Add($text)
        if ($text -like '*query_to_xml*') { $global:geApplied }
        elseif ($global:geRoleFails -and $text -like '*ALTER ROLE sailfold_gateway*') {
            # What psql -b prints, quoting the statement that holds the new password.
            $password = [regex]::Match($text, "PASSWORD '([0-9a-f]{64})'").Groups[1].Value
            Write-Error "psql:<stdin>:9: ERROR:  synthetic failure`nSTATEMENT:  ALTER ROLE sailfold_gateway PASSWORD '$password';"
            $global:LASTEXITCODE = 3
        }
    }
    if ($args -contains 'is-active' -and -not $global:geActive) { $global:LASTEXITCODE = 3 }
    if ($global:geStartFails -and $args -contains 'start') { $global:LASTEXITCODE = 1 }
}
function global:setfacl { }
function global:synthetic-dotnet {
    if ($args[0] -eq 'user-secrets') { $global:geSecrets }
    if ($args[0] -eq 'publish') { $global:geCalls.Add('dotnet publish') }
    $global:LASTEXITCODE = 0
}
function global:bws {
    '{"value":"Host=localhost;Port=5432;Database=sailfold;Username=sailfold;Password=synthetic-app-password"}'
    $global:LASTEXITCODE = 0
}
function global:Invoke-WebRequest { [pscustomobject]@{ StatusCode = 200 } }
function global:Start-Sleep { }

$saved = $env:BWS_ACCESS_TOKEN, $env:SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN, $env:PGPASSWORD
$savedRuntime = $env:XDG_RUNTIME_DIR
$savedSecretId = $env:Sailfold__Database__ConnectionStringSecretId
$savedPath = $env:PATH
$temp = [IO.Directory]::CreateTempSubdirectory('ge-linux-test-').FullName
try {
    $global:SailfoldLinuxTestHost = $true
    $expected = @(Get-SailfoldExpectedMigration -RepoRoot (Join-Path $scripts '..'))
    $global:geApplied = $expected
    $global:geActive = $true
    $global:geRoleFails = $false
    $global:geStartFails = $false
    $env:Sailfold__Database__ConnectionStringSecretId = $null
    # The installer builds the web app with whatever npm is on PATH, so a stand-in goes first: no real install or build runs.
    $npm = Join-Path $temp ($IsWindows ? 'bin/npm.cmd' : 'bin/npm')
    New-Item -ItemType Directory -Force (Split-Path $npm) | Out-Null
    [IO.File]::WriteAllText($npm, ($IsWindows ? "@exit /b 0`r`n" : "#!/bin/sh`nexit 0`n"))
    if (-not $IsWindows) { [IO.File]::SetUnixFileMode($npm, [IO.UnixFileMode]'UserRead, UserWrite, UserExecute') }
    $env:PATH = (Split-Path $npm) + [IO.Path]::PathSeparator + $env:PATH
    $env:BWS_ACCESS_TOKEN = 'synthetic-host-token'
    $env:SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN = 'synthetic-gateway-token'
    $global:geSecrets = @(
        'Gateway:Authority = https://tenant.example.test/'
        'Gateway:Audience = https://node.example.test/mcp'
        'Gateway:PublicUrl = https://node.example.test'
        'Gateway:Users:0:Subject = https://tenant.example.test/|synthetic-user'
        'Gateway:DevSigningKey = synthetic-dev-key'
        'Sailfold:Database:ConnectionStringSecretId = 00000000-0000-0000-0000-000000000001'
        'Sailfold:Documents:EncryptionKeySecretId = 00000000-0000-0000-0000-000000000002'
    )

    # Paths a unit file or the hardened service could not use.
    foreach ($bad in 'relative/path', '/', '/opt', '/srv/has space/docs', '/srv/a/../b', "/srv/a`n/b") {
        Assert-Throws { Assert-SailfoldLinuxPath -Name InstallDir -Path $bad } '*-InstallDir*absolute path*' "a bad path is refused: $bad"
    }
    Assert-Throws { Assert-SailfoldLinuxPath -Name DocumentRoot -Path '/home/someone/docs' } '*ProtectHome*Choose*' 'a home folder is refused with the next step'
    Assert-Throws { Expand-SailfoldUnit -Template 'sailfold-backup.timer' -Values @{} } '*__TIME__*' 'an unfilled placeholder is refused'
    Assert-Throws { Expand-SailfoldUnit -Template 'sailfold-backup.timer' -Values @{ TIME = "03:00`nUser=root" } } '*line break*' 'a value cannot add a line to a unit'

    $installer = Join-Path $scripts 'linux/install-gateway-service.ps1'
    $options = @{ DotnetPath = 'synthetic-dotnet'; BwsPath = '/usr/local/bin/bws' }
    # The unit needs a path, so the stand-in is also defined under a path that does not exist on any machine.
    Assert-Throws { & $installer @options } '*-DotnetPath*absolute path*' 'a dotnet that is not an absolute path is refused'
    function global:/opt/synthetic-sdk/dotnet { synthetic-dotnet @args }
    $options.DotnetPath = '/opt/synthetic-sdk/dotnet'

    $preview = & $installer @options -DryRun *>&1 | Out-String
    Assert-True ($global:geCalls.Count -eq 0) 'a dry run calls nothing as root'
    Assert-True ($preview -notmatch 'synthetic-(host|gateway)-token|synthetic-app-password|synthetic-dev-key') 'a dry run prints no secret'

    $output = & $installer @options *>&1 | Out-String
    Assert-True ($output -notmatch 'synthetic-(host|gateway)-token|synthetic-app-password') 'an install prints no secret'
    Assert-True (($global:geCalls -join "`n") -notmatch 'synthetic-(host|gateway)-token|synthetic-app-password|PASSWORD') 'no secret is on a sudo command line'
    $settings = $global:geFiles['/etc/sailfold/gateway.settings.json'] | ConvertFrom-Json
    Assert-True ($settings.Sailfold.Database.ConnectionString -match 'Username=sailfold_gateway;Password=[0-9a-f]{64}$') 'the service gets its own role and password'
    Assert-True ($settings.Sailfold.Secrets.BwsAccessToken -ceq 'synthetic-gateway-token') 'the service gets the gateway token'
    Assert-True ($null -eq $settings.Gateway.DevSigningKey) 'the dev signing key is not copied'
    Assert-True ([bool]($global:geCalls | Where-Object { $_ -like 'install -o root -g sailfold -m 0640 *gateway.settings.json' })) 'only root and the service can read the settings'
    $sql = $global:geSql -join "`n"
    Assert-True ($sql -match 'ALTER ROLE sailfold_gateway LOGIN NOSUPERUSER NOBYPASSRLS' -and $sql -notmatch '__[A-Z]+__') 'the shared role SQL is filled in and run'
    $unit = $global:geFiles['/etc/systemd/system/sailfold-gateway.service']
    Assert-True ($unit -match 'ExecStart=/opt/synthetic-sdk/dotnet /opt/sailfold/gateway/Sailfold\.Gateway\.dll' -and $unit -match 'Restart=always') 'the unit runs the published gateway and restarts it'
    Assert-True ($unit -match 'ReadWritePaths=/var/log/sailfold /srv/sailfold/documents /srv/sailfold/attachments\s') 'the unit may write only logs, documents and attachments'
    Assert-True ([bool]($global:geCalls | Where-Object { $_ -eq 'systemctl enable sailfold-gateway' })) 'the service starts at boot'
    # Health data deletion refuses everything unless the service can remove stored files, with or without a health portal.
    foreach ($sub in 'recordings', 'Pending', 'Processed', 'health') {
        foreach ($acl in 'setfacl -R -m', 'setfacl -R -d -m') {
            Assert-True ([bool]($global:geCalls | Where-Object { $_ -like "$acl *u:sailfold:rwX* /srv/sailfold/documents/$sub" })) "the service can write ${sub} ($acl)"
        }
    }
    Assert-True ([bool]($global:geCalls | Where-Object { $_ -like 'setfacl -R -m *u:sailfold:rX,* /srv/sailfold/documents' })) 'the document root stays read-only for the service'
    foreach ($folder in '/srv/sailfold/attachments', '/srv/sailfold/attachments/photos') {
        Assert-True ([bool]($global:geCalls | Where-Object { $_ -like "install -d -o * -g sailfold -m 0770 $folder" })) "the attachment folder is created: $folder"
    }
    foreach ($acl in 'setfacl -R -m', 'setfacl -R -d -m') {
        Assert-True ([bool]($global:geCalls | Where-Object { $_ -like "$acl u:*:rwX,u:sailfold:rwX,o::--- /srv/sailfold/attachments" })) "the service writes attachments and you read them ($acl)"
    }
    Assert-True ($settings.Sailfold.Attachments.Root -ceq '/srv/sailfold/attachments') 'the service is told the attachment folder'

    # A pending migration stops the install before anything is touched, and is named.
    $global:geCalls.Clear(); $global:geFiles.Clear()
    $global:geApplied = @($expected | Select-Object -SkipLast 2)
    Assert-Throws { & $installer @options *>&1 | Out-Null } "*missing 2 migration(s): $($expected[-2]), $($expected[-1])*not touched*setup-database.ps1*" 'pending migrations are named with the next step'
    Assert-True (($global:geCalls -join "`n") -notmatch 'systemctl|useradd|install |publish|rm ') "pending migrations change nothing: $($global:geCalls -join '; ')"
    Assert-True ($global:geFiles.Count -eq 0) 'pending migrations write no file'
    $global:geApplied = $expected

    # A failed role step starts the previous service again, with the previous files and settings.
    $global:geRoleFails = $true
    foreach ($case in @{ Active = $true; StartFails = $false; Says = '*was started again*' }, @{ Active = $false; StartFails = $false; Says = '*was not running before*' },
        @{ Active = $true; StartFails = $true; Says = '*also failed*sudo systemctl start sailfold-gateway*' }) {
        $global:geCalls.Clear(); $global:geFiles.Clear()
        $global:geActive = $case.Active; $global:geStartFails = $case.StartFails
        $failure = $null
        try { & $installer @options *>&1 | Out-Null } catch { $failure = $_.Exception.Message }
        Assert-True ($failure -like '*rolled back*password and grants are unchanged*synthetic failure*STATEMENT:*') "the failed statement is named: $failure"
        Assert-True ($failure -like $case.Says) "the message says what happened to the service: $failure"
        Assert-True ($failure -notmatch '[0-9a-f]{32}') 'the new password is not shown'
        $calls = $global:geCalls -join "`n"
        Assert-True ($calls -like '*systemctl stop*') 'the service was stopped for the role step'
        Assert-True (($calls -match '(?m)^systemctl start sailfold-gateway$') -eq $case.Active) "the service is started only when it was running: $calls"
        Assert-True ($global:geFiles.Count -eq 0 -and $calls -notmatch 'cp -R') 'neither the settings nor the installed files are replaced'
    }
    $global:geRoleFails = $false; $global:geStartFails = $false; $global:geActive = $true

    # A folder set in User Secrets is used, and a passed one wins over it.
    $secretsBefore = $global:geSecrets
    $global:geSecrets = $secretsBefore + 'Sailfold:Attachments:Root = /srv/synthetic/media'
    foreach ($case in @{ Extra = @{}; Root = '/srv/synthetic/media' }, @{ Extra = @{ AttachmentRoot = '/srv/synthetic/passed/' }; Root = '/srv/synthetic/passed' }) {
        $extra = $case.Extra
        & $installer @options @extra *>&1 | Out-Null
        Assert-True ($global:geFiles['/etc/systemd/system/sailfold-gateway.service'] -match "ReadWritePaths=\S+ \S+ $($case.Root)\s") "the unit may write $($case.Root)"
        Assert-True (($global:geFiles['/etc/sailfold/gateway.settings.json'] | ConvertFrom-Json).Sailfold.Attachments.Root -ceq $case.Root) "the service is told $($case.Root)"
    }
    $global:geSecrets = $secretsBefore + 'Sailfold:Attachments:Root = /home/someone/media'
    Assert-Throws { & $installer @options *>&1 | Out-Null } '*AttachmentRoot*ProtectHome*' 'an attachment folder the service cannot reach is refused'
    $global:geSecrets = $secretsBefore

    $global:geCalls.Clear()
    & (Join-Path $scripts 'linux/install-backup-timer.ps1') -PwshPath '/usr/bin/pwsh' *>&1 | Out-Null
    $backup = $global:geFiles['/etc/systemd/system/sailfold-backup.service']
    Assert-True ($backup -match 'EnvironmentFile=/etc/sailfold/backup\.env' -and $backup -match 'backup-sailfold\.ps1 -Remote gdrive-crypt:sailfold-backups') 'the backup unit runs the shared backup script'
    Assert-True ($backup -match '-AttachmentRoot /srv/sailfold/attachments ') 'the backup is told the attachment folder'
    Assert-Throws { & (Join-Path $scripts 'linux/install-backup-timer.ps1') -PwshPath '/usr/bin/pwsh' -AttachmentRoot '/srv/has space/media' } '*-AttachmentRoot*absolute path*' 'a bad attachment folder is refused'
    & (Join-Path $scripts 'linux/install-backup-timer.ps1') -PwshPath '/usr/bin/pwsh' -AttachmentRoot '/srv/synthetic/media' *>&1 | Out-Null
    Assert-True ($global:geFiles['/etc/systemd/system/sailfold-backup.service'] -match '-AttachmentRoot /srv/synthetic/media ') 'a passed attachment folder reaches the backup'
    Assert-True ($global:geFiles['/etc/systemd/system/sailfold-backup.timer'] -match 'OnCalendar=\*-\*-\* 03:00:00' ) 'the timer runs daily'
    Assert-True ([bool]($global:geCalls | Where-Object { $_ -eq 'chmod 0600 /etc/sailfold/backup.env' })) 'the environment file is restricted to root'

    # The database script, on a first run and then again as an update does.
    $global:geSecrets = @()
    $global:geCalls.Clear(); $global:geSql.Clear()
    $env:XDG_RUNTIME_DIR = $temp
    function global:dotnet {
        if ($args[0] -eq 'user-secrets' -and $args[1] -eq 'list') { $global:geSecrets }
        $global:geCalls.Add("dotnet $($args -join ' ')")
        $global:LASTEXITCODE = if ($global:geListFails -and $args[1] -eq 'list') { 1 } else { 0 }
    }
    function global:Read-Host { '00000000-0000-0000-0000-000000000009' }
    function global:bws {
        (@{ value = [IO.File]::ReadAllText((Join-Path $env:XDG_RUNTIME_DIR 'sailfold-connection-string')) } | ConvertTo-Json -Compress)
        $global:LASTEXITCODE = 0
    }
    $database = Join-Path $scripts 'linux/setup-database.ps1'
    # A failed read is not "no secrets": nothing may create a new password or database after it.
    $global:geListFails = $true
    Assert-Throws { & $database *>&1 | Out-Null } '*Could not read User Secrets*dotnet exit code 1*Next:*' 'a failed user-secrets list stops the database setup'
    Assert-True (($global:geSql -join "`n") -notmatch 'PASSWORD|CREATE DATABASE') 'no password or database SQL runs after a failed read'
    Assert-True ($global:geSql.Count -eq 0) 'no SQL at all runs after a failed read'
    $global:geListFails = $false
    $output = & $database -HouseholdName 'Example Household' *>&1 | Out-String
    Assert-True (-not (Test-Path (Join-Path $temp 'sailfold-connection-string'))) 'the handed-off connection string is removed'
    Assert-True ($output -notmatch 'Password=') 'the database script prints no password'
    Assert-True (($global:geSql -join "`n") -match "CREATE DATABASE sailfold OWNER sailfold") 'the database is created'
    Assert-True (($global:geCalls -join "`n") -notmatch 'Password=|PASSWORD') 'no password is on a command line'
    Assert-True (@($global:geCalls | Where-Object { $_ -like 'dotnet run *--migrate' }).Count -eq 2) 'both migration runs happen'

    $global:geSecrets = @('Sailfold:Database:ConnectionStringSecretId = 00000000-0000-0000-0000-000000000009')
    $global:geSql.Clear()
    & $database *>&1 | Out-Null
    Assert-True (($global:geSql -join "`n") -notmatch 'PASSWORD|CREATE DATABASE') 'a re-run keeps the database and its password'

    $global:geSql.Clear()
    $output = & $database -Backup *>&1 | Out-String
    Assert-True ($output -like '*Sailfold__Database__BackupConnectionStringSecretId=00000000-0000-0000-0000-000000000009*') 'the backup secret id is given for backup.env'
    Assert-True (($global:geSql -join "`n") -match 'sailfold_backup LOGIN .* NOBYPASSRLS') 'the shared backup role SQL is run'
    Assert-True ([bool]($global:geCalls | Where-Object { $_ -like '*psql*-d sailfold *' })) 'the backup role SQL runs in the Sailfold database'

    if ($IsLinux -and (Get-Command systemd-analyze -ErrorAction SilentlyContinue)) {
        $values = @{ USER = 'root'; INSTALL_DIR = '/tmp'; DOTNET = '/bin/true'; BWS_DIR = '/usr/bin'; CONFIG_FILE = '/etc/hostname'; LOG_DIR = '/tmp'; DOCUMENT_ROOT = '/tmp'; ATTACHMENT_ROOT = '/tmp' }
        [IO.File]::WriteAllText("$temp/sailfold-gateway.service", (Expand-SailfoldUnit -Template 'sailfold-gateway.service' -Values $values))
        [IO.File]::WriteAllText("$temp/sailfold-backup.service", $backup.Replace('/usr/bin/pwsh', '/bin/true').Replace("User=$([Environment]::UserName)", 'User=root'))
        [IO.File]::WriteAllText("$temp/sailfold-backup.timer", $global:geFiles['/etc/systemd/system/sailfold-backup.timer'])
        $verify = & systemd-analyze verify "$temp/sailfold-gateway.service" "$temp/sailfold-backup.service" "$temp/sailfold-backup.timer" 2>&1 | Out-String
        Assert-True ($LASTEXITCODE -eq 0 -and $verify -notmatch 'sailfold-[a-z]+\.(service|timer):') "systemd accepts the units: $verify"
    } else {
        Write-Host 'Skipped systemd-analyze verify: it needs Linux.'
    }
    if ($IsLinux) {
        # The shared backup and health scripts, as the timer and the guide run them, with stand-ins for the PostgreSQL tools.
        foreach ($tool in 'pg_dump', 'pg_restore', 'pg_isready') {
            $body = if ($tool -eq 'pg_dump') { "#!/bin/sh`nfor a; do f=`$a; done`necho synthetic > `"`$f`"`n" } else { "#!/bin/sh`nexit 0`n" }
            [IO.File]::WriteAllText("$temp/$tool", $body)
            [IO.File]::SetUnixFileMode("$temp/$tool", [IO.UnixFileMode]'UserRead, UserWrite, UserExecute')
        }
        $env:PGPASSWORD = 'synthetic-backup-password'
        $backupOutput = & pwsh -NoProfile -File (Join-Path $scripts 'backup-sailfold.ps1') -SkipUpload -PgBin $temp -LocalDir "$temp/dumps" -LogDir "$temp/logs" -AttachmentRoot "$temp/attachments" 2>&1 | Out-String
        Assert-True ($LASTEXITCODE -eq 0 -and $backupOutput -like '*Dump OK*' -and $backupOutput -notlike '*WARNING*') "the backup runs on Linux: $backupOutput"
        Assert-True ([IO.File]::GetUnixFileMode("$temp/dumps") -eq [IO.UnixFileMode]'UserRead, UserWrite, UserExecute') 'only the owner can open the dump folder'
        $health = & pwsh -NoProfile -Command "& '$(Join-Path $scripts 'check-host-health.ps1')' -StoragePath '$temp' -MinimumFreeGiB 1 -PgIsReady '$temp/pg_isready' -LocalHealthUrl 'http://127.0.0.1:9/healthz' -DiagnosticLogPath '$temp/health.log' | Where-Object Check -like 'Storage*' | ForEach-Object Status"
        Assert-True ("$health" -eq 'OK') "free space is read on Linux: $health"
    }
    Write-Output 'Linux host checks passed.'
} finally {
    $env:BWS_ACCESS_TOKEN, $env:SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN, $env:PGPASSWORD = $saved
    $env:XDG_RUNTIME_DIR = $savedRuntime
    $env:Sailfold__Database__ConnectionStringSecretId = $savedSecretId
    $env:PATH = $savedPath
    Remove-Variable -Name SailfoldLinuxTestHost, geApplied, geActive, geRoleFails, geStartFails, geCalls, geFiles, geSql, geSecrets, geListFails -Scope Global -ErrorAction SilentlyContinue
    Remove-Item -Path Function:\sudo, Function:\setfacl, Function:\synthetic-dotnet, Function:\bws, Function:\Invoke-WebRequest, Function:\Start-Sleep, Function:\dotnet, Function:\Read-Host, 'Function:\/opt/synthetic-sdk/dotnet' -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
exit 0
