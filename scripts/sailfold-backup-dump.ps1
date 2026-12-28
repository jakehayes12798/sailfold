# Dot-sourced by backup-guardianeye.ps1 and its tests.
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
