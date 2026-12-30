<#
.SYNOPSIS
  Creates the Sailfold database and its roles on the local PostgreSQL of an Ubuntu host. DRAFT: not yet verified on a real Linux host.
.DESCRIPTION
  The Linux counterpart of setup-pets-database.ps1 and setup-backup-role.ps1. Run with pwsh as your own user with BWS_ACCESS_TOKEN set.
  It uses 'sudo -u postgres', so no PostgreSQL superuser password is needed. A generated password is handed to you in a file in
  your private runtime folder (memory, not disk), to paste into a new Bitwarden secret; the file is removed when the script ends.
  Without -Backup it creates the database and the 'sailfold' app role, records the secret's id in User Secrets and applies every
  migration. Safe to re-run, for example after an update.
.PARAMETER Backup
  Creates the read-only 'sailfold_backup' role (scripts/sql/backup-role.sql) instead, and prints the id to put in backup.env.
.PARAMETER Database
  With -Backup, the Sailfold database the backup role reads. Default sailfold; pass the restored database's name after a restore.
.PARAMETER ResetPassword
  With -Backup, replaces the password of an existing backup role.
#>
[CmdletBinding()]
param(
    [string]$HouseholdName = 'Household',
    [string]$DocumentRoot = '/srv/sailfold/documents',
    [string]$PostgresPort = '5432',
    [switch]$Backup,
    [ValidatePattern('^[A-Za-z0-9_]+$')][string]$Database = 'sailfold',
    [switch]$ResetPassword
)

. (Join-Path (Split-Path -Parent $PSScriptRoot) 'sailfold-console.ps1')

$ErrorActionPreference = 'Stop'
$ScriptsDir = Split-Path -Parent $PSScriptRoot
$RepoRoot = Split-Path -Parent $ScriptsDir
$gateway = Join-Path $RepoRoot 'Sailfold.Gateway'
$pets = Join-Path $RepoRoot 'Sailfold.Lens.Pets'
. (Join-Path $PSScriptRoot 'linux-host.ps1')
. (Join-Path $ScriptsDir 'sailfold-secret-helpers.ps1')
. (Join-Path $ScriptsDir 'database-locale.ps1')
. (Join-Path $ScriptsDir 'user-secrets.ps1')

Assert-SailfoldLinux
if (-not (Get-Command bws -ErrorAction SilentlyContinue)) { throw 'bws was not found on PATH. Install the Bitwarden Secrets Manager CLI (docs/quickstart-linux.md) and run this again.' }
if (-not $env:BWS_ACCESS_TOKEN) { throw "BWS_ACCESS_TOKEN is not set. In this pwsh session run `$env:BWS_ACCESS_TOKEN = Read-Host -MaskInput 'Host token', then run this again." }

function Request-SecretId([string]$SecretName, [string]$ConnectionString) {
    # Hands the connection string to the operator, then returns the id of the Bitwarden secret that holds exactly that value.
    if (-not $env:XDG_RUNTIME_DIR) { throw 'XDG_RUNTIME_DIR is not set, so there is no private in-memory folder for the connection string. Sign in with an ordinary SSH or console session (not su) and run this again.' }
    $file = Join-Path $env:XDG_RUNTIME_DIR 'sailfold-connection-string'
    try {
        New-Item -ItemType File -Path $file -Force | Out-Null
        if (-not $IsWindows) { [IO.File]::SetUnixFileMode($file, [IO.UnixFileMode]'UserRead, UserWrite') }
        [IO.File]::WriteAllText($file, $ConnectionString)
        Write-SailfoldHost "The connection string is in $file (read it in a second terminal with: cat '$file')."
        Write-SailfoldHost "Create the secret $SecretName in Bitwarden Secrets Manager with that value, then enter the new secret's ID here."
        $id = Read-Host (Add-SailfoldSourceTag 'Bitwarden secret ID')
        if (-not (Test-SailfoldSecretId $id)) { throw 'That is not a Bitwarden secret ID. Run this again and enter the ID shown on the secret.' }
        if ((Get-SailfoldVaultValue $id) -cne $ConnectionString) { throw "Secret '$id' does not hold the connection string from this run. Run this again (with -ResetPassword for the backup role) and paste the whole value." }
        return $id
    } finally { Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue }
}

if ($Backup) {
    $null = Invoke-SailfoldPostgresSql -Sql (Get-Content -LiteralPath (Join-Path $ScriptsDir 'sql/backup-role.sql') -Raw) -Purpose 'create the backup role' -Port $PostgresPort -Database $Database
    $hasPassword = Invoke-SailfoldPostgresSql -Sql "SELECT 1 FROM pg_authid WHERE rolname = 'sailfold_backup' AND rolpassword IS NOT NULL;" -Purpose 'check the backup role' -Port $PostgresPort
    if ($hasPassword -and -not $ResetPassword) {
        Write-SailfoldHost 'Role rights applied. The password is unchanged; use -ResetPassword to replace it.'
        return
    }
    $password = New-SailfoldDatabasePassword
    $null = Invoke-SailfoldPostgresSql -Sql "ALTER ROLE sailfold_backup PASSWORD '$password';" -Purpose 'set the backup role password' -Port $PostgresPort
    $id = Request-SecretId 'Sailfold:Database:BackupConnectionString (HOST project, never the gateway project)' "Host=localhost;Port=$PostgresPort;Database=$Database;Username=sailfold_backup;Password=$password"
    Write-SailfoldHost "Put this line in /etc/sailfold/backup.env: Sailfold__Database__BackupConnectionStringSecretId=$id" -ForegroundColor Green
    return
}

Assert-SailfoldLinuxPath -Name DocumentRoot -Path $DocumentRoot
$idKey = 'Sailfold:Database:ConnectionStringSecretId'
$id = (Read-SailfoldUserSecrets -Project $gateway)[$idKey]
if (-not $id) {
    $password = New-SailfoldDatabasePassword
    $null = Invoke-SailfoldPostgresSql -Port $PostgresPort -Purpose 'create the application role and database' -Sql @"
SELECT 'CREATE ROLE sailfold LOGIN' WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'sailfold') \gexec
ALTER ROLE sailfold WITH LOGIN PASSWORD '$password' NOSUPERUSER NOBYPASSRLS;
SELECT 'CREATE DATABASE sailfold OWNER sailfold $($SailfoldDatabaseLocale.Replace("'", "''"))' WHERE NOT EXISTS (SELECT FROM pg_database WHERE datname = 'sailfold') \gexec
"@
    $id = Request-SecretId 'Sailfold:Database:ConnectionString' "Host=localhost;Port=$PostgresPort;Database=sailfold;Username=sailfold;Password=$password"
}
# The application role is never a superuser and never bypasses row security, including one an earlier setup made with more rights.
$null = Invoke-SailfoldPostgresSql -Sql 'ALTER ROLE sailfold NOSUPERUSER NOBYPASSRLS;' -Purpose 'restrict the application role' -Port $PostgresPort

# The first migration creates folders for documents, which only root can do under /srv.
Invoke-SailfoldRoot -Purpose "create $DocumentRoot" -Command 'sh', '-c', '[ -d "$1" ] || install -d -o "$2" -m 0750 "$1"', 'sh', $DocumentRoot, ([Environment]::UserName)
foreach ($project in $gateway, $pets) {
    foreach ($setting in @{ $idKey = $id; 'Sailfold:HouseholdName' = $HouseholdName; 'Sailfold:Documents:Root' = $DocumentRoot }.GetEnumerator()) {
        & dotnet user-secrets set $setting.Key $setting.Value --project $project | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Could not save $($setting.Key) in the User Secrets of $(Split-Path -Leaf $project). Run 'dotnet build Sailfold.slnx' and then this script again." }
    }
}

Write-SailfoldHost 'Applying migrations...'
foreach ($project in $pets, $gateway) {
    & dotnet run --project $project -- --migrate
    if ($LASTEXITCODE -ne 0) { throw "The migration run by $(Split-Path -Leaf $project) failed. Read the message above, fix the cause and run this again." }
}
Write-SailfoldHost 'Done. The database is ready.' -ForegroundColor Green
