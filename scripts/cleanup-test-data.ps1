<#
.SYNOPSIS
  Removes leftover test pets, test people and test providers from the Sailfold household database.

.DESCRIPTION
  Database tests that ran before the scratch-database guard left machine-named pets (Portal-1a2b3c4d, Rls-...,
  Synthetic Pet ...), people (Child-1a2b3c4d, P-..., Synthetic dependent ...) and providers (Epic-1a2b3c4d,
  Provider-..., Synthetic ...) in the real database. This script removes them, and everything recorded about the
  test people, with scripts/sql/cleanup-test-data.sql.

  It is a dry run unless -Apply is given: the whole run happens in a transaction that is rolled back, so the report
  shows exactly what would be removed and what would be kept. Anything still referenced (for example by an
  append-only audit record, or a person or provider that someone who is kept uses) is kept and reported with the
  reason; no audit protection is turned off unless -IncludeMonitorHistory is given. Real pets, people and providers never match the name patterns, and a
  person with a sign-in, bank link, health connection or mailbox that no test created is never removed. The report
  lists, for each person it would remove, how many records of each kind go with them.

  -Apply needs a PostgreSQL dump from the last 24 hours (see scripts/backup-sailfold.ps1) and asks you to type
  the database name before it commits. The PostgreSQL admin password is asked for here, held only in this
  process's environment, and cleared when the script ends.

.PARAMETER Apply              Commit the removal instead of rolling it back.
.PARAMETER IncludeMonitorHistory
  Off by default. Also removes test people who are kept only because of their reminder monitor events, and deletes
  those events. This permanently deletes history that is otherwise append-only
  (docs/adr/0024-operational-records-are-pruned.md); only a backup restore brings it back. The delete protection on
  mobile.monitor_event is lifted inside the cleanup transaction only, then
  restored and checked. Other writes to that table wait while the run holds it, in a dry run too. Everything else that
  keeps a person still keeps them, and if removing one of these people fails, the whole run is aborted.
.PARAMETER Database           The database to clean. Default sailfold.
.PARAMETER PgHost             PostgreSQL host. Default localhost.
.PARAMETER PgPort             PostgreSQL port. Default 5432.
.PARAMETER AdminUser          A superuser login. Default postgres.
.PARAMETER BackupDir          Where scripts/backup-sailfold.ps1 writes dumps. Default C:\Dev\backups.
.PARAMETER MaxBackupAgeHours  How recent the newest dump must be to allow -Apply. Default 24.
.PARAMETER PgBin              PostgreSQL's bin folder. Found automatically when it is on PATH or under Program Files.
#>
[CmdletBinding()]
param(
    [switch]$Apply,
    [switch]$IncludeMonitorHistory,
    [string]$Database = 'sailfold',
    [string]$PgHost = 'localhost',
    [int]$PgPort = 5432,
    [string]$AdminUser = 'postgres',
    [string]$BackupDir = 'C:\Dev\backups',
    [int]$MaxBackupAgeHours = 24,
    [string]$PgBin
)

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'cleanup-test-data-gates.ps1')

function Find-Psql {
    param([string]$Bin)
    if ($Bin) {
        $candidate = Join-Path $Bin 'psql.exe'
        if (Test-Path $candidate) { return $candidate }
        throw "psql.exe was not found in '$Bin'. Next step: pass -PgBin with PostgreSQL's bin folder."
    }
    $onPath = Get-Command psql -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    $found = Get-ChildItem 'C:\Program Files\PostgreSQL\*\bin\psql.exe' -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
    if ($found) { return $found }
    throw "psql.exe was not found on PATH or under C:\Program Files\PostgreSQL. Next step: pass -PgBin with PostgreSQL's bin folder."
}

function Invoke-Cleanup {
    param([string]$Psql, [string]$SqlPath, [bool]$Commit)
    $body = Read-Utf8File -Path $SqlPath
    $script = Join-Path ([IO.Path]::GetTempPath()) ("sailfold-cleanup-{0}.sql" -f [guid]::NewGuid().ToString('N'))
    try {
        Write-Utf8NoBomFile -Path $script -Text (New-CleanupTransactionSql -Body $body -Commit $Commit -IncludeMonitorHistory ([bool]$IncludeMonitorHistory))
        & $Psql -X -P pager=off -v ON_ERROR_STOP=1 -h $PgHost -p $PgPort -U $AdminUser -d $Database -f $script
        if ($LASTEXITCODE -ne 0) {
            throw "psql exited with code $LASTEXITCODE while running the cleanup against '$Database'. Nothing was committed. Next step: read the message above; a wrong password, an unknown database or a stopped PostgreSQL service are the usual causes."
        }
    }
    finally {
        Remove-Item -LiteralPath $script -Force -ErrorAction SilentlyContinue
    }
}

$sqlPath = Join-Path $PSScriptRoot 'sql\cleanup-test-data.sql'
if (-not (Test-Path $sqlPath)) { throw "The cleanup SQL file was not found at $sqlPath. Next step: run this script from a complete checkout of the repository." }
$psql = Find-Psql -Bin $PgBin
$pgRestore = Join-Path (Split-Path -Parent $psql) 'pg_restore.exe'

if ($Apply) {
    if (-not (Test-Path $pgRestore)) {
        throw "pg_restore.exe was not found next to psql at '$pgRestore', so the backup cannot be checked, and -Apply deletes data. Next step: pass -PgBin with a PostgreSQL bin folder that contains pg_restore.exe."
    }
    $backup = Get-RecentBackup -Dir $BackupDir -MaxAgeHours $MaxBackupAgeHours -IsReadable { param($file) Test-DumpReadable -PgRestore $pgRestore -Path $file -Database $Database }
    if (-not $backup) {
        throw "No usable dump newer than $MaxBackupAgeHours hours was found in '$BackupDir' (a dump must be non-empty, readable by pg_restore --list, and taken from the database '$Database' that is being cleaned), and -Apply deletes data. Next step: run .\scripts\backup-sailfold.ps1 -SkipUpload for this database, then run this again. If '$Database' is not the database that script backs up, take a pg_dump of it with -Fc and save it as sailfold-<date>.dump in '$BackupDir'."
    }
    Write-SailfoldHost "Backup found: $($backup.FullName) ($($backup.LastWriteTime))"
}

$secure = Read-Host (Add-SailfoldSourceTag "PostgreSQL password for '$AdminUser' on ${PgHost}:$PgPort") -AsSecureString
$env:PGPASSWORD = [System.Net.NetworkCredential]::new('', $secure).Password
try {
    Write-SailfoldHost ''
    Write-SailfoldHost "== Dry run against '$Database' (rolled back; nothing is deleted) =="
    Invoke-Cleanup -Psql $psql -SqlPath $sqlPath -Commit $false

    if (-not $Apply) {
        Write-SailfoldHost ''
        Write-SailfoldHost 'This was a dry run. Review the removed and kept lists above; run again with -Apply to delete.'
        return
    }

    Write-SailfoldHost ''
    if ($IncludeMonitorHistory) {
        Write-SailfoldHost 'This also permanently deletes the reminder monitor events listed above for test people.'
    }
    $typed = Read-Host (Add-SailfoldSourceTag "Type the database name '$Database' to delete the records marked removed above (anything else cancels)")
    if ((Resolve-ApplyDecision -Apply $true -Typed $typed -Database $Database) -ne 'Commit') {
        Write-SailfoldHost 'Cancelled. Nothing was deleted.'
        return
    }
    Write-SailfoldHost "== Applying to '$Database' =="
    Invoke-Cleanup -Psql $psql -SqlPath $sqlPath -Commit $true
    Write-SailfoldHost 'Done. The removed records are gone; the backup above can restore them (scripts/restore-test.ps1 shows how to check a dump).'
}
finally {
    Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
}
