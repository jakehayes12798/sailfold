<#
.SYNOPSIS
  Creates the Sailfold database and an app role on a local PostgreSQL, stores the connection string in
  Bitwarden Secrets Manager and its ID in .NET User Secrets, and applies the Pets Lens migrations.

.DESCRIPTION
  Prerequisite: PostgreSQL installed (winget install PostgreSQL.PostgreSQL.18) and its 'postgres' superuser
  password known. The superuser password is prompted for and used only for this run. A random password is
  generated for the 'sailfold' app role. The connection string is placed on the clipboard for entry into
  Bitwarden Secrets Manager; it is never printed or stored in User Secrets. Safe to re-run.
#>
param(
  [string]$HouseholdName = "Household",
  [string]$PgHost = "localhost",
  [int]$PgPort = 5432
)

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo "Sailfold.Lens.Pets"
. "$PSScriptRoot\sailfold-secret-helpers.ps1"
. "$PSScriptRoot\user-secrets.ps1"
. "$PSScriptRoot\database-locale.ps1"

# Find psql
$psql = & (Join-Path $PSScriptRoot 'postgres-bin.ps1') -Psql
if (-not $psql) { throw "psql was not found on PATH or in PostgreSQL 18 or 17. Install PostgreSQL first: winget install PostgreSQL.PostgreSQL.18" }
if (-not (Get-Command bws -ErrorAction SilentlyContinue)) { throw "bws not found on PATH. Install the Bitwarden Secrets Manager CLI first." }
if (-not $env:BWS_ACCESS_TOKEN) { throw "BWS_ACCESS_TOKEN is not set in this PowerShell session. Start a new terminal after configuring it." }

$secure = Read-Host (Add-SailfoldSourceTag "Password for the PostgreSQL 'postgres' superuser") -AsSecureString
$superPw = ConvertTo-SailfoldPlainText $secure

# SQL goes through stdin so a password never appears on a command line.
function Invoke-Psql([string]$db, [string]$sql) {
  $env:PGPASSWORD = $superPw
  try { $sql | & $psql -h $PgHost -p $PgPort -U postgres -d $db -v ON_ERROR_STOP=1 -tA }
  finally { Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue }
  if ($LASTEXITCODE -ne 0) { throw "psql failed against database '$db' on ${PgHost}:$PgPort (exit $LASTEXITCODE). Read the PostgreSQL message above, fix it and run this script again." }
}

# Reuse a configured secret ID or migrate a legacy connection string from User Secrets.
$userSecrets = Read-SailfoldUserSecrets -Project $project
$configuredSecretId = $userSecrets['Sailfold:Database:ConnectionStringSecretId']
$legacyConnectionString = $userSecrets['Sailfold:Database:ConnectionString']

if ($env:Sailfold__Database__ConnectionStringSecretId) {
  Write-SailfoldHost "Bitwarden database secret ID already configured (environment variable); leaving it unchanged."
  $connectionStringSecretId = $env:Sailfold__Database__ConnectionStringSecretId
} elseif ($configuredSecretId) {
  Write-SailfoldHost "Bitwarden database secret ID already configured; leaving it unchanged."
  $connectionStringSecretId = $configuredSecretId
} elseif ($legacyConnectionString) {
  Write-SailfoldHost "Migrating the existing User Secrets connection string to Bitwarden Secrets Manager."
  $cs = $legacyConnectionString
} else {
  $appPw = New-SailfoldDatabasePassword

  $roleExists = Invoke-Psql "postgres" "SELECT 1 FROM pg_roles WHERE rolname='sailfold'"
  if ($roleExists) { Invoke-Psql "postgres" "ALTER ROLE sailfold WITH LOGIN PASSWORD '$appPw' NOSUPERUSER NOBYPASSRLS" | Out-Null }
  else             { Invoke-Psql "postgres" "CREATE ROLE sailfold WITH LOGIN PASSWORD '$appPw' NOSUPERUSER NOBYPASSRLS" | Out-Null }

  $cs = "Host=$PgHost;Port=$PgPort;Database=sailfold;Username=sailfold;Password=$appPw"
}

# The application role is never a superuser and never bypasses row security, including one an earlier setup made with more rights.
Invoke-Psql "postgres" "ALTER ROLE sailfold NOSUPERUSER NOBYPASSRLS" | Out-Null

$dbExists = Invoke-Psql "postgres" "SELECT 1 FROM pg_database WHERE datname='sailfold'"
if (-not $dbExists) { Invoke-Psql "postgres" "CREATE DATABASE sailfold OWNER sailfold $SailfoldDatabaseLocale" | Out-Null }

dotnet user-secrets set "Sailfold:HouseholdName" $HouseholdName --project $project | Out-Null

if (-not $connectionStringSecretId) {
  Set-SailfoldSecretClipboard $cs
  try {
    Write-SailfoldHost "The database connection string is on the clipboard. Create a secret named Sailfold:Database:ConnectionString in the Sailfold Bitwarden project and paste it as the value."
    Write-SailfoldHost "Copy the new secret's ID, then enter it here."
    $connectionStringSecretId = Read-Host (Add-SailfoldSourceTag "Bitwarden secret ID")
    if (-not (Test-SailfoldSecretId $connectionStringSecretId)) { throw "That is not a Bitwarden secret ID. Run this again and enter the ID shown on the secret. Nothing was changed." }
    # Read the secret back before saving the id, so a wrong id (for example the project id) can never replace a working connection string.
    try { $vaultValue = Get-SailfoldVaultValue $connectionStringSecretId } catch { throw "$($_.Exception.Message) Nothing was changed." }
    if ($vaultValue -ne $cs) { throw "The Bitwarden secret '$connectionStringSecretId' does not hold this database's connection string. Nothing was changed." }
    # The id is not a secret, so it lives in one user-level environment variable that every Lens and the gateway read.
    [Environment]::SetEnvironmentVariable('Sailfold__Database__ConnectionStringSecretId', $connectionStringSecretId, 'User')
    $env:Sailfold__Database__ConnectionStringSecretId = $connectionStringSecretId
  } finally {
    Set-Clipboard -Value ""
  }
}

# Remove the legacy plaintext copy only after the vault copy has been read back and found usable.
if ($legacyConnectionString) {
  try { $null = Get-SailfoldVaultValue $connectionStringSecretId } catch { throw "$($_.Exception.Message) The User Secrets connection string was kept." }
  dotnet user-secrets remove "Sailfold:Database:ConnectionString" --project $project | Out-Null
}

Write-SailfoldHost "Applying migrations..."
dotnet run --project $project -- --migrate
if ($LASTEXITCODE -ne 0) { throw "The Pets Lens migration failed (exit $LASTEXITCODE). Read the dotnet output above, fix the cause and run this script again." }
Write-SailfoldHost "Done. The Pets Lens database is ready." -ForegroundColor Green
