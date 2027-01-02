<#
.SYNOPSIS
  Proves the off-site backup is usable: downloads the newest dump from the encrypted remote, restores it into a
  scratch database, compares row counts with the live database, and drops the scratch database.

  To test a backup made before the rename, pass -Remote gdrive-crypt:guardianeye-backups. Its row counts are not expected to
  match the live database.

.PARAMETER Scratch
  The database to create and drop. Its name must contain 'test' and must not be the live database's.

.DESCRIPTION
  Needs a PostgreSQL superuser (default "postgres") to create and drop the scratch database; the password is asked
  once and never stored. The live database is only read (as the superuser). Works in Windows PowerShell 5.1 and PowerShell 7.
#>
[CmdletBinding()]
param(
    [string]$Remote = 'gdrive-crypt:sailfold-backups',
    [string]$PgBin = (& (Join-Path $PSScriptRoot 'postgres-bin.ps1')),
    [string]$PostgresAdmin = 'postgres',
    [string]$Scratch = 'sailfold_restoretest',
    [string]$SecretsProject
)

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')
$ErrorActionPreference = 'Stop'
if (-not $SecretsProject) { $SecretsProject = Join-Path (Split-Path -Parent $PSCommandPath) '../Sailfold.Gateway' }

. "$PSScriptRoot\sailfold-secret-helpers.ps1"
. "$PSScriptRoot\sailfold-backup-dump.ps1"
. "$PSScriptRoot\sailfold-test-run.ps1"

function Get-RowCounts([string]$dbUser, [string]$password, [string]$db) {
    $env:PGPASSWORD = $password
    $sql = "select string_agg(format('select %L as t, count(*) as n from %I.%I', table_schema || '.' || table_name, table_schema, table_name), ' union all ' order by table_schema, table_name) from information_schema.tables where table_schema not in ('pg_catalog','information_schema') and table_type = 'BASE TABLE'"
    $q = (& $psql -h localhost -U $dbUser -d $db -tAc $sql)
    if ($LASTEXITCODE -ne 0 -or -not $q) { throw "Could not list tables in $db as user '$dbUser' (psql exit $LASTEXITCODE). Check the password and that the database has tables, then run the restore test again." }
    $rows = & $psql -h localhost -U $dbUser -d $db -tAF '|' -c "$q order by t"
    if ($LASTEXITCODE -ne 0) { throw "Could not count rows in $db as user '$dbUser' (psql exit $LASTEXITCODE). Read the PostgreSQL message above, fix it and run the restore test again." }
    $rows | Where-Object { $_ }
}

$exeSuffix = if (Get-Variable -Name IsLinux -ValueOnly -ErrorAction SilentlyContinue) { '' } else { '.exe' }
$psql = Join-Path $PgBin "psql$exeSuffix"
$pgRestore = Join-Path $PgBin "pg_restore$exeSuffix"

# The live database's name comes from the app login in Bitwarden. The scratch database is dropped, so check its name first.
. "$PSScriptRoot\guardianeye-database-secret.ps1"
$cs = Get-SailfoldDatabaseConnectionString @($SecretsProject, (Join-Path (Split-Path -Parent $PSCommandPath) '../Sailfold.Lens.Pets'))
$liveDb = (Get-SailfoldTestConnection -ConnectionString $cs -TestDb $Scratch).Database
if (-not $liveDb) { throw "The application's connection string names no database, so the scratch database '$Scratch' cannot be checked against it. Nothing was changed. Add Database= to the stored connection string, then run the restore test again." }
Assert-SailfoldScratchDatabaseName -TestDb $Scratch -RealDatabase $liveDb -ParameterName '-Scratch'

$work = Join-Path ([IO.Path]::GetTempPath()) ('sailfold-restore-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
$created = $false
try {
    $rclone = (Get-Command rclone -ErrorAction SilentlyContinue).Source
    if (-not $rclone -and $env:LOCALAPPDATA) {
        $rclone = (Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages" -Recurse -Filter rclone.exe -ErrorAction SilentlyContinue | Select-Object -First 1).FullName
    }
    if (-not $rclone) { throw 'rclone was not found. Install rclone, add it to PATH and run the restore test again.' }

    # Newest dump on the remote.
    $name = Select-SailfoldDump @(& $rclone lsf "$Remote/db" 2>$null)
    if (-not $name) { throw "No sailfold-*.dump or guardianeye-*.dump file was found in '$Remote/db'. Check -Remote (backups made before the rename are in gdrive-crypt:guardianeye-backups) and that rclone can list it." }
    Write-SailfoldHost "Downloading $name from $Remote/db ..."
    & $rclone copy "$Remote/db/$name" $work 2>$null
    $dump = Join-Path $work $name
    if (-not (Test-Path $dump)) { throw "Downloading '$name' from '$Remote/db' failed. Check the network, the rclone remote sign-in and free space in '$work', then run the restore test again." }

    # Superuser from a prompt.
    $adminPass = ConvertTo-SailfoldPlainText (Read-Host (Add-SailfoldSourceTag "Password for PostgreSQL user '$PostgresAdmin'") -AsSecureString)

    $env:PGPASSWORD = $adminPass
    & $psql -h localhost -U $PostgresAdmin -d postgres -v ON_ERROR_STOP=1 -c "drop database if exists $Scratch" | Out-Null
    & $psql -h localhost -U $PostgresAdmin -d postgres -v ON_ERROR_STOP=1 -c "create database $Scratch $SailfoldDatabaseLocale" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not create the scratch database '$Scratch' as '$PostgresAdmin' (psql exit $LASTEXITCODE). Check the password and that nothing is connected to it, then run the restore test again." }
    $created = $true

    Write-SailfoldHost 'Restoring ...'
    & $pgRestore -h localhost -U $PostgresAdmin -d $Scratch --no-owner --no-privileges --exit-on-error $dump
    if ($LASTEXITCODE -ne 0) { throw "pg_restore could not restore '$name' into '$Scratch' (exit $LASTEXITCODE). Read its message above; if the dump is damaged, test an older one." }

    $restored = Get-RowCounts $PostgresAdmin $adminPass $Scratch
    # Counted as the superuser, which can read every table.
    $live = Get-RowCounts $PostgresAdmin $adminPass $liveDb

    Write-SailfoldHost ''
    Write-SailfoldHost ('{0,-34} {1,8} {2,8}' -f 'table', 'live', 'restored')
    $diff = 0
    $map = @{}
    foreach ($r in $restored) { $p = $r -split '\|'; $map[$p[0]] = $p[1] }
    foreach ($r in $live) {
        $p = $r -split '\|'
        $rc = if ($map.ContainsKey($p[0])) { $map[$p[0]] } else { 'MISSING' }
        $flag = switch (Get-SailfoldRestoreVerdict $p[0] $p[1] $rc) {
            'differs' { '  <-- differs'; $diff++ }
            'excluded' { '  (expected: not backed up)' }
            default { '' }
        }
        Write-SailfoldHost ('{0,-34} {1,8} {2,8}{3}' -f $p[0], $p[1], $rc, $flag)
    }
    Write-SailfoldHost ''
    if ($diff -eq 0) { Write-SailfoldHost 'RESTORE TEST PASSED: every table matches the live database, apart from any marked as not backed up.' -ForegroundColor Green }
    else { Write-SailfoldHost "$diff table(s) differ. Rows written since the dump was taken are expected to differ; anything else is not." -ForegroundColor Yellow }
}
finally {
    if ($created) {
        $env:PGPASSWORD = $adminPass
        & $psql -h localhost -U $PostgresAdmin -d postgres -c "drop database if exists $Scratch" | Out-Null
        Write-SailfoldHost "Scratch database $Scratch dropped."
    }
    Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
