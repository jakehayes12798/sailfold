# Runs in CI after the database tests, against the PostgreSQL container they used.
param([Parameter(Mandatory)][string]$Container, [string]$Database = 'guardianeye_test', [string]$Admin = 'guardianeye_admin')
$ErrorActionPreference = 'Stop'

function Invoke-Sql([string]$Sql, [string]$User = $Admin) {
    $out = $Sql | docker exec -i -e PGPASSWORD=synthetic-backup $Container psql -h localhost -U $User -d $Database -v ON_ERROR_STOP=1 -tAq 2>&1
    if ($LASTEXITCODE -ne 0) { throw "psql as $User failed: $out" }
    "$out".Trim()
}

$env:PGPASSWORD = $null
$role = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../scripts/sql/backup-role.sql') -Raw
# A role an earlier release made could bypass row-level security; setup must take that away.
Invoke-Sql "DO `$`$ BEGIN IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'guardianeye_backup') THEN CREATE ROLE guardianeye_backup; END IF; END `$`$; ALTER ROLE guardianeye_backup BYPASSRLS;" | Out-Null
# Twice: the setup must be safe to re-run.
foreach ($i in 1..2) { $role | docker exec -i $Container psql -U $Admin -d $Database -v ON_ERROR_STOP=1 -q; if ($LASTEXITCODE -ne 0) { throw 'backup-role.sql failed.' } }
$set = "ALTER ROLE guardianeye_backup PASSWORD 'synthetic-backup';
CREATE TABLE IF NOT EXISTS public.backup_probe (id int);
INSERT INTO public.backup_probe VALUES (424242);"
$set | docker exec -i $Container psql -U $Admin -d $Database -v ON_ERROR_STOP=1 -q
if ($LASTEXITCODE -ne 0) { throw 'Could not prepare the probe table.' }

try {
    docker exec -e PGPASSWORD=synthetic-backup $Container pg_dump -h localhost -U guardianeye_backup -d $Database -Fc -f /tmp/backup.dump
    if ($LASTEXITCODE -ne 0) { throw 'pg_dump as the backup role failed.' }
    $restored = (docker exec $Container pg_restore -f - --data-only -t backup_probe /tmp/backup.dump) -join "`n"
    if ($restored -notmatch '424242') { throw 'The dump does not contain the row that was written.' }

    $denied = $null
    try { Invoke-Sql 'SET default_transaction_read_only = off; INSERT INTO public.backup_probe VALUES (1);' 'guardianeye_backup' } catch { $denied = $_.Exception.Message }
    if ($denied -notlike '*permission denied*') { throw "The backup role must not be able to write: $denied" }

    $bypass = Invoke-Sql "SELECT string_agg(rolname, ',') FROM pg_roles WHERE rolname LIKE 'guardianeye%' AND rolname <> '$Admin' AND rolbypassrls;"
    if ($bypass) { throw "No Sailfold role may bypass row-level security, found: $bypass" }
    Write-Output 'Backup role checks passed.'
} finally {
    'DROP TABLE public.backup_probe;' | docker exec -i $Container psql -U $Admin -d $Database -q
}
exit 0
