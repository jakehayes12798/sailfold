# Dot-sourced by backup-sailfold.ps1, restore-test.ps1 and their tests.

# The newest database dump among file names, or nothing. Compatibility: dumps made before the rename are named
# guardianeye-*.dump. Newest is by the time in the name, not the prefix.
function Select-SailfoldDump([string[]]$Names) {
    $Names | Where-Object { $_ -like 'sailfold-*.dump' -or $_ -like 'guardianeye-*.dump' } |
        Sort-Object { $_ -replace '^[a-z]+-', '' } -Descending | Select-Object -First 1
}

# Tables whose rows the backup leaves out: precise observations and active collection consent
# (docs/household-location.md). The backup excludes them and the restore test expects them empty.
$SailfoldBackupExcludedData = @('core.location_observation', 'core.location_sharing')

# How a table's restored row count compares with the live one: 'same', 'excluded' (left out of the backup on
# purpose, so restored empty) or 'differs'.
function Get-SailfoldRestoreVerdict([string]$Table, [string]$Live, [string]$Restored) {
    if ($SailfoldBackupExcludedData -contains $Table) {
        if ($Restored -eq '0') { return 'excluded' }
        return 'differs'
    }
    if ($Restored -eq $Live) { return 'same' }
    'differs'
}

function Invoke-SailfoldDump([string]$PgDump, [string[]]$Arguments) {
    # Windows PowerShell turns redirected native stderr into terminating errors under 'Stop', which would lose the exit code.
    $ErrorActionPreference = 'Continue'
    $output = (& $PgDump @Arguments 2>&1 | ForEach-Object { "$_" }) -join ' '
    if ($LASTEXITCODE -ne 0) {
        $next = if ($output -match 'row-level security') {
            'The database still has row-level security from an earlier release, which the dump role can no longer read past. Finish the upgrade so the migrations remove it (docs/postgresql-upgrade.md), then run the backup again.'
        } else {
            'Check that PostgreSQL is running and that the backup role exists (scripts/setup-backup-role.ps1), then run the backup again.'
        }
        throw "pg_dump failed (exit $LASTEXITCODE): $output $next"
    }
}
