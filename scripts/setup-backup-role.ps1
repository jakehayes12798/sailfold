<#
.SYNOPSIS
  Creates the read-only PostgreSQL role the backup uses and records where its connection string is kept.

.DESCRIPTION
  Creates 'guardianeye_backup' (scripts/sql/backup-role.sql): it can read every row, including rows behind row-level
  security, and cannot write. Asks once for the 'postgres' password. On first run it generates a password, puts the
  connection string on the clipboard for a Bitwarden Secrets Manager secret in the HOST project (never the gateway
  project), and saves that secret's id in the user environment variable
  GuardianEye__Database__BackupConnectionStringSecretId. A re-run reapplies the role's rights and keeps the password;
  use -ResetPassword to replace it.
#>
[CmdletBinding()]
param(
    [string]$PgHost = 'localhost',
    [int]$PgPort = 5432,
    [string]$Database = 'guardianeye',
    [string]$PostgresAdmin = 'postgres',
    [string]$PgBin = (& (Join-Path $PSScriptRoot 'postgres-bin.ps1')),
    [switch]$ResetPassword
)

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\sailfold-secret-helpers.ps1"
$variable = 'GuardianEye__Database__BackupConnectionStringSecretId'
$psql = Join-Path $PgBin 'psql.exe'
if (-not (Test-Path -LiteralPath $psql)) { throw "psql was not found at '$psql'. Pass PostgreSQL's bin folder with -PgBin." }
if (-not (Get-Command bws -ErrorAction SilentlyContinue)) { throw 'bws was not found on PATH. Install the Bitwarden Secrets Manager CLI, then run this again.' }
if (-not $env:BWS_ACCESS_TOKEN) { throw "BWS_ACCESS_TOKEN is not set in this session. Set the host's token, then run this again." }

$secretId = [Environment]::GetEnvironmentVariable($variable, 'User')
$secure = Read-Host (Add-SailfoldSourceTag "Password for PostgreSQL user '$PostgresAdmin' (used once, not stored)") -AsSecureString
$env:PGPASSWORD = ConvertTo-SailfoldPlainText $secure

# SQL goes through stdin so a password never appears on a command line.
function Invoke-AdminSql([string]$Sql) {
    $Sql | & $psql -h $PgHost -p $PgPort -U $PostgresAdmin -d postgres -v ON_ERROR_STOP=1 -q
    if ($LASTEXITCODE -ne 0) { throw "psql failed (exit $LASTEXITCODE). Read the PostgreSQL message above, fix it and run this again." }
}

try {
    Invoke-AdminSql (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'sql/backup-role.sql') -Raw)
    if ($secretId -and -not $ResetPassword) {
        Write-SailfoldHost "Role rights applied. The password and the secret id in $variable are unchanged."
        return
    }

    $password = New-SailfoldDatabasePassword
    Invoke-AdminSql "ALTER ROLE guardianeye_backup PASSWORD '$password';"
    $connectionString = "Host=$PgHost;Port=$PgPort;Database=$Database;Username=guardianeye_backup;Password=$password"

    Set-Clipboard -Value $connectionString
    try {
        Write-SailfoldHost 'The backup connection string is on the clipboard. In the Bitwarden HOST project, create or update the secret GuardianEye:Database:BackupConnectionString with it.'
        $secretId = Read-Host (Add-SailfoldSourceTag "That secret's ID")
        if (-not (Test-SailfoldSecretId $secretId)) { throw 'That is not a Bitwarden secret ID. Run this again with -ResetPassword and enter the ID shown on the secret.' }
        try { $stored = Get-SailfoldVaultValue $secretId } catch { throw "$($_.Exception.Message) Then run this again with -ResetPassword." }
        if ($stored -cne $connectionString) { throw "Secret '$secretId' does not hold the new connection string. Run this again with -ResetPassword." }
        [Environment]::SetEnvironmentVariable($variable, $secretId, 'User')
        Write-SailfoldHost "Saved the secret id in $variable. Run scripts/backup-guardianeye.ps1 to confirm." -ForegroundColor Green
    } finally {
        Set-Clipboard -Value ' '
    }
} finally {
    Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
}
