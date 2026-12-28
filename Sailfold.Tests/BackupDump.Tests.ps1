$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../scripts/sailfold-backup-dump.ps1')
$stub = Join-Path ([IO.Path]::GetTempPath()) ('ge-pgdump-' + [guid]::NewGuid().ToString('N') + '.ps1')

function Get-DumpFailure([string]$Body) {
    Set-Content -LiteralPath $stub -Value $Body
    try { Invoke-SailfoldDump $stub @('-d', 'synthetic') } catch { return $_.Exception.Message }
}

try {
    if ($null -ne (Get-DumpFailure 'exit 0')) { throw 'A successful dump must not throw.' }
    $rls = Get-DumpFailure "Write-Error 'query would be affected by row-level security policy'; exit 1"
    if ($rls -notlike '*exit 1*row-level security policy*postgresql-upgrade.md*') { throw "The row-level security failure lost its cause or next step: $rls" }
    $other = Get-DumpFailure "Write-Error 'connection refused'; exit 2"
    if ($other -notlike '*exit 2*connection refused*PostgreSQL is running*') { throw "The failure lost its cause or next step: $other" }
    Write-Output 'Backup dump checks passed.'
} finally {
    Remove-Item -LiteralPath $stub -Force -ErrorAction SilentlyContinue
}
exit 0
