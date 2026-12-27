<#
.SYNOPSIS
  Creates the scratch database 'guardianeye_test' and its test-only role for Sailfold.Tests, and optionally runs
  the tests, printing each test as it finishes so a long run shows progress.

.DESCRIPTION
  The tests create people, grants and audit rows, and the audit tables are append-only, so they must never run
  against the real database. Each database test class runs in its own database, cloned from a migrated template and
  dropped afterwards, so the classes run in parallel. The role that owns them, '<TestDb>_runner', may create
  databases but is not a superuser and cannot bypass row-level security. With -Run it gets a random password that is
  cleared when the run ends; the application's role is never changed. Without -Run the script only creates the role
  and, if it is missing, the scratch database. With -Run it
  first drops and recreates it, because rows left by earlier runs pile up in one test household, slow the run and make
  some tests fail; add -Reuse to keep the contents. A database whose name does not contain 'test' is refused, and
  connections are never forced closed, so a database that another run is using is left alone.
  It asks for the PostgreSQL superuser password once and does not store it. Works in Windows PowerShell 5.1 and 7.
.PARAMETER Reuse
  With -Run, keep the existing scratch database instead of recreating it. Test classes still start from their own
  empty databases, so only what tests write to the scratch database itself (bill history) is kept.
#>
[CmdletBinding()]
param(
    [string]$PostgresAdmin = 'postgres',
    [string]$PgBin = (& (Join-Path $PSScriptRoot 'postgres-bin.ps1')),
    [string]$TestDb = 'guardianeye_test',
    [switch]$Run,
    [switch]$Reuse
)

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSCommandPath)

. "$PSScriptRoot\guardianeye-database-secret.ps1"
. "$PSScriptRoot\sailfold-test-run.ps1"
$cs = Get-SailfoldDatabaseConnectionString @((Join-Path $repo 'Sailfold.Lens.Pets'))
$connection = Get-SailfoldTestConnection -ConnectionString $cs -TestDb $TestDb
# Refuse a bad name before asking for a password.
Assert-SailfoldScratchDatabaseName -TestDb $TestDb -RealDatabase $connection.Database
$role = Get-SailfoldTestRoleName $TestDb

$secure = Read-Host (Add-SailfoldSourceTag "Password for PostgreSQL user '$PostgresAdmin' (used once, not stored)") -AsSecureString
$env:PGPASSWORD = ConvertTo-SailfoldPlainText $secure
$psql = {
    param($Sql)
    # Windows PowerShell turns psql's error output into a terminating error under 'Stop'; keep it as text for the message.
    $ErrorActionPreference = 'Continue'
    $output = (& "$PgBin\psql.exe" -h localhost -U $PostgresAdmin -d postgres -v ON_ERROR_STOP=1 -tAc $Sql 2>&1 | ForEach-Object { "$_" }) -join ' '
    [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = $output.Trim() }
}
$password = $null
try {
    Initialize-SailfoldTestRole -Role $role -Psql $psql
    Initialize-SailfoldTestDatabase -TestDb $TestDb -Owner $role -Psql $psql -RealDatabase $connection.Database -Recreate:($Run -and -not $Reuse)
    if ($Run) {
        Assert-SailfoldTestDatabaseOwner -TestDb $TestDb -Owner $role -Psql $psql
        $password = New-SailfoldTestPassword
        Set-SailfoldTestRolePassword -Role $role -Password $password -Psql $psql
    }
} finally { Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue }

if ($Run) {
    $env:GUARDIANEYE_TEST_DB = (Get-SailfoldTestConnection -ConnectionString $cs -TestDb $TestDb -Username $role -Password $password).TestConnectionString
    try { & dotnet @(Get-SailfoldTestRunArguments (Join-Path $repo 'Sailfold.Tests')) }
    finally {
        Remove-Item Env:\GUARDIANEYE_TEST_DB -ErrorAction SilentlyContinue
        $env:PGPASSWORD = ConvertTo-SailfoldPlainText $secure
        try { Set-SailfoldTestRolePassword -Role $role -Psql $psql }
        finally { Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue }
    }
} else {
    Write-SailfoldHost "Run the tests with: .\scripts\create-test-database.ps1 -Run   (plain 'dotnet test' needs GUARDIANEYE_TEST_DB set to a scratch database and a role with CREATEDB)"
}
