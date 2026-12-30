# The host scripts' failure messages name the cause and the next step. Runs copies of the scripts in a temporary folder with
# stand-ins for bws, PostgreSQL, rclone, dotnet and prompts, so no service, database, vault or remote is touched.
$ErrorActionPreference = 'Stop'
function Assert-True($Condition, [string]$Message) { if (-not $Condition) { throw "Assertion failed: $Message" } }
function Assert-Says([string]$Message, [string[]]$Parts) {
    foreach ($part in $Parts) { Assert-True ($Message -and $Message.Contains($part)) "expected '$part' in: $Message" }
}
function Get-Failure([scriptblock]$Body) {
    try { & $Body *>&1 | Out-Null } catch { return $_.Exception.Message }
}

$temp = Join-Path ([IO.Path]::GetTempPath()) ('sailfold-messages-' + [guid]::NewGuid().ToString('N'))
$scripts = Join-Path $temp 'scripts'
$bin = Join-Path $temp 'bin'
$saved = $env:BWS_ACCESS_TOKEN, $env:PGPASSWORD, $env:LOCALAPPDATA, $env:Sailfold__Database__ConnectionStringSecretId
$suffix = if ($IsLinux) { '' } else { '.exe' }
try {
    New-Item -ItemType Directory -Force $scripts, $bin, (Join-Path $temp 'documents'), (Join-Path $temp 'attachments/photos') | Out-Null
    Copy-Item -Path (Join-Path $PSScriptRoot '../scripts/*') -Destination $scripts -Recurse
    . (Join-Path $scripts 'sailfold-console.ps1')

    # --== Stand-ins. Each reads a global switch that says whether it fails. ==-- #
    $global:msg = @{}
    function global:Get-Command { param($Name, $ErrorAction) if ($global:msg.missing -notcontains $Name) { [pscustomobject]@{ Source = "stub-$Name" } } }
    function global:bws { if ($global:msg.bwsError) { Write-Error $global:msg.bwsError }; $global:LASTEXITCODE = [int]$global:msg.bwsExit; $global:msg.bwsOutput }
    function global:Read-Host { param($Prompt, [switch]$AsSecureString) if ($AsSecureString) { ConvertTo-SecureString 'synthetic' -AsPlainText -Force } else { 'synthetic' } }

    # --== Bitwarden reads ==-- #
    $tokens = $null; $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $scripts 'auth0-claude-clients.ps1'), [ref]$tokens, [ref]$errors)
    $vault = $ast.Find({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Get-VaultValue' }, $true)
    . ([scriptblock]::Create($vault.Extent.Text))

    . (Join-Path $scripts 'guardianeye-database-secret.ps1')
    function Get-SailfoldSecretIdVariable { '00000000-0000-0000-0000-000000000001' }

    . (Join-Path $scripts 'gateway-settings.ps1')
    $secrets = @{ 'Sailfold:Database:ConnectionStringSecretId' = '00000000-0000-0000-0000-000000000001' }
    $admin = { Get-GatewayAdminConnection -Secrets $secrets -Dotnet 'synthetic' -RepoRoot $temp }

    $global:msg.missing = @('bws')
    $next = 'Install the Bitwarden Secrets Manager CLI, add it to PATH'
    Assert-Says (Get-Failure { Get-VaultValue 'synthetic-id' }) 'bws was not found on PATH', $next
    Assert-Says (Get-Failure { Get-SailfoldDatabaseConnectionString @() }) 'bws was not found on PATH', $next
    Assert-Says (Get-Failure $admin) 'bws was not found on PATH', $next
    $global:msg.missing = @()

    $env:BWS_ACCESS_TOKEN = $null
    $next = 'BWS_ACCESS_TOKEN is not set in this session. Set it from your password manager and run this script again'
    Assert-Says (Get-Failure { Get-VaultValue 'synthetic-id' }) $next
    Assert-Says (Get-Failure { Get-SailfoldDatabaseConnectionString @() }) $next

    $env:BWS_ACCESS_TOKEN = 'synthetic-token'
    $global:msg.bwsExit = 7
    $global:msg.bwsError = 'synthetic bws cause for synthetic-token'
    $cause = 'synthetic bws cause for [redacted]'
    Assert-Says (Get-Failure { Get-VaultValue 'synthetic-id' }) $cause
    Assert-Says (Get-Failure $admin) $cause
    Assert-Says (Get-Failure { Get-VaultValue 'synthetic-id' }) "Could not read Bitwarden secret 'synthetic-id' (bws exit 7)", 'Check that BWS_ACCESS_TOKEN is current'
    Assert-Says (Get-Failure $admin) "Could not retrieve database secret '00000000-0000-0000-0000-000000000001'", '(bws exit 7)', 'then run the installer again'
    $global:msg.bwsError = $null
    $global:msg.bwsExit = 0
    $global:msg.bwsOutput = '{"value":""}'
    Assert-Says (Get-Failure { Get-VaultValue 'synthetic-id' }) "Bitwarden secret 'synthetic-id' has no value", 'Set its value in Secrets Manager'

    # --== The installer's dry run says what would need a token ==-- #
    $preview = Write-GatewaySettingsPreview -Secrets @{} -DbRole 'synthetic' -Connection ([pscustomobject]@{ Host = 'localhost'; Port = 5432; Database = 'synthetic' }) `
        -Built ([pscustomobject]@{ Settings = @{}; GatewayToken = [pscustomobject]@{ Token = $null; Source = $null } }) 6>&1 | Out-String -Width 4000
    Assert-Says $preview 'not needed: no document encryption, Plaid, health portal, Google, smart home, web sign-in, web push or hosted pet Ask configured'

    # --== republish-all.ps1 ==-- #
    $republish = Join-Path $scripts 'republish-all.ps1'
    Assert-Says (Get-Failure { & $republish -SkipGateway -SkipLenses }) 'Both -SkipGateway and -SkipLenses were given', 'Remove one of them'
    Set-Content "$scripts/elevation.ps1" 'function Test-SailfoldAdmin { $true }'
    Set-Content "$scripts/host-bws-token.ps1" 'function Import-HostBwsToken { $false }'
    Set-Content "$scripts/gateway-secret-prompts.ps1" @'
function Read-GatewayUserSecrets { param($ProjectPath) @{ 'Sailfold:Database:ConnectionStringSecretId' = 'synthetic' } }
function Assert-SmartHomeOriginsAreHttps { param($Secrets) }
function Set-GatewayBwsIdentifiers { param($Secrets, $Project, [switch]$RepromptAll) }
'@
    Set-Content "$scripts/install-gateway-service.ps1" 'exit 3'
    Assert-Says (Get-Failure { & $republish -SkipLenses }) 'The gateway installer failed or its health check did not pass (exit 3)', 'run republish-all.ps1 again'

    # --== restore-test.ps1 ==-- #
    Set-Content "$scripts/guardianeye-database-secret.ps1" "function Get-SailfoldDatabaseConnectionString { 'synthetic' }"
    Set-Content "$scripts/sailfold-test-run.ps1" @'
function Get-SailfoldTestConnection { param($ConnectionString, $TestDb) [pscustomobject]@{ Database = 'synthetic_live' } }
function Assert-SailfoldScratchDatabaseName { param($TestDb, $RealDatabase, $ParameterName) }
'@
    Set-Content "$scripts/sailfold-backup-dump.ps1" @'
function Select-SailfoldDump { 'sailfold-synthetic.dump' }
function Invoke-SailfoldDump { param($Program, $Arguments) Set-Content -LiteralPath $Arguments[-1] 'synthetic' }
'@
    function global:stub-rclone {
        $global:LASTEXITCODE = 0
        if ($args[0] -ne 'copy') { return }
        if ($args[2] -like '*/db' -and $global:msg.rcloneFails -eq 'dump') { $global:LASTEXITCODE = 4 }
        if ($args[2] -like '*/documents' -and $global:msg.rcloneFails -eq 'documents') { $global:LASTEXITCODE = 5 }
        # A download from the remote, unless it is meant to fail.
        if ($args[1] -like 'synthetic:*' -and $global:msg.rcloneFails -ne 'download') { Set-Content (Join-Path $args[2] 'sailfold-synthetic.dump') 'synthetic' }
    }
    function global:stub-psql {
        $global:LASTEXITCODE = 0
        $line = "$args"
        if ($global:msg.psqlFails -and $line -like "*$($global:msg.psqlFails)*") { $global:LASTEXITCODE = 2; return }
        if ($line -like '*string_agg*') { 'select 1' }
    }
    function global:stub-pg_restore { $global:LASTEXITCODE = [int]$global:msg.restoreExit }
    foreach ($name in 'psql', 'pg_restore', 'pg_dump') { Set-Alias -Name (Join-Path $bin "$name$suffix") -Value "stub-$name" -Scope Global }
    function global:stub-pg_dump { $global:LASTEXITCODE = 0 }

    $restore = { & (Join-Path $scripts 'restore-test.ps1') -Remote 'synthetic:backups' -PgBin $bin -Scratch 'synthetic_test' }
    $env:LOCALAPPDATA = $null
    $global:msg.missing = @('rclone')
    Assert-Says (Get-Failure $restore) 'rclone was not found', 'Install rclone, add it to PATH and run the restore test again'
    $global:msg.missing = @()
    $global:msg.rcloneFails = 'download'
    Assert-Says (Get-Failure $restore) "Downloading 'sailfold-synthetic.dump' from 'synthetic:backups/db' failed", 'Check the network', 'then run the restore test again'
    $global:msg.rcloneFails = $null
    $global:msg.psqlFails = 'create database'
    Assert-Says (Get-Failure $restore) "Could not create the scratch database 'synthetic_test'", '(psql exit 2)', 'Check the password'
    $global:msg.psqlFails = $null
    $global:msg.restoreExit = 1
    Assert-Says (Get-Failure $restore) "pg_restore could not restore 'sailfold-synthetic.dump' into 'synthetic_test' (exit 1)", 'test an older one'
    $global:msg.restoreExit = 0
    $global:msg.psqlFails = 'string_agg'
    Assert-Says (Get-Failure $restore) 'Could not list tables in synthetic_test', '(psql exit 2)', 'then run the restore test again'
    $global:msg.psqlFails = '-tAF'
    Assert-Says (Get-Failure $restore) 'Could not count rows in synthetic_test', '(psql exit 2)', 'Read the PostgreSQL message above'
    $global:msg.psqlFails = $null

    # --== backup-sailfold.ps1 uploads ==-- #
    Set-Content "$scripts/set-private-folder-acl.ps1" @'
function Set-SailfoldPrivateFolderAcl { param($Path, $InteractiveAccount, $InteractiveAccess) }
function Set-SailfoldPrivateFileAcl { param($Path, $InteractiveAccount, $InteractiveAccess) }
'@
    Set-Content "$scripts/sailfold-backup-remote.ps1" 'function Assert-SailfoldEncryptedRemote { }'
    Set-Content "$scripts/user-secrets.ps1" 'function Read-SailfoldUserSecrets { @{} }'
    $env:PGPASSWORD = 'synthetic'
    function Get-BackupLog([string]$Fails) {
        $global:msg.rcloneFails = $Fails
        $logs = Join-Path $temp "logs-$Fails"
        $env:PGPASSWORD = 'synthetic'
        & (Join-Path $scripts 'backup-sailfold.ps1') -Remote 'synthetic:backups' -PgBin $bin -LocalDir (Join-Path $temp 'dumps') -LogDir $logs `
            -DocumentRoot (Join-Path $temp 'documents') -AttachmentRoot (Join-Path $temp 'attachments') *>&1 | Out-Null
        Get-Content -LiteralPath (Join-Path $logs 'sailfold-backup.log') -Raw
    }
    Assert-Says (Get-BackupLog 'dump') 'rclone failed to upload the dump', "to 'synthetic:backups/db' (exit 4)", 'The local dump is kept. Check the network'
    Assert-Says (Get-BackupLog 'documents') 'rclone failed to upload the documents from', "to 'synthetic:backups/documents' (exit 5)", 'run the backup again'
    $global:msg.rcloneFails = $null

    # --== setup-pets-database.ps1 ==-- #
    Set-Content "$scripts/postgres-bin.ps1" "param([switch]`$Psql) 'stub-psql'"
    Set-Content "$scripts/user-secrets.ps1" "function Read-SailfoldUserSecrets { @{ 'Sailfold:Database:ConnectionStringSecretId' = 'synthetic' } }"
    function global:dotnet { $global:LASTEXITCODE = if ($args[0] -eq 'run') { [int]$global:msg.migrateExit } else { 0 } }
    $env:Sailfold__Database__ConnectionStringSecretId = $null
    $setup = { & (Join-Path $scripts 'setup-pets-database.ps1') }
    $global:msg.psqlFails = 'postgres'
    Assert-Says (Get-Failure $setup) "psql failed against database 'postgres' on localhost:5432 (exit 2)", 'fix it and run this script again'
    $global:msg.psqlFails = $null
    $global:msg.migrateExit = 6
    Assert-Says (Get-Failure $setup) 'The Pets Lens migration failed (exit 6)', 'fix the cause and run this script again'

    Write-Output 'Script error message checks passed.'
} finally {
    $env:BWS_ACCESS_TOKEN, $env:PGPASSWORD, $env:LOCALAPPDATA, $env:Sailfold__Database__ConnectionStringSecretId = $saved
    Remove-Variable -Name msg -Scope Global -ErrorAction SilentlyContinue
    # The Alias: drive reads a Linux path as folders, so the aliases are removed by name.
    foreach ($name in 'psql', 'pg_restore', 'pg_dump') { try { Remove-Alias -Name (Join-Path $bin "$name$suffix") -Scope Global -Force } catch { Write-Verbose "No stand-in to remove for $name." } }
    Remove-Item -Path Function:\Get-Command, Function:\bws, Function:\Read-Host, Function:\stub-rclone, Function:\stub-psql, Function:\stub-pg_restore, Function:\stub-pg_dump, Function:\dotnet -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
exit 0
