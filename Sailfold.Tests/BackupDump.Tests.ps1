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
    $cases = @(
        @{ Why = 'only old names'; Names = 'guardianeye-20260101-0200.dump', 'guardianeye-20260301-0200.dump'; Newest = 'guardianeye-20260301-0200.dump' }
        @{ Why = 'only new names'; Names = 'sailfold-20260301-0200.dump', 'sailfold-20260101-0200.dump'; Newest = 'sailfold-20260301-0200.dump' }
        @{ Why = 'a newer old name'; Names = 'sailfold-20260101-0200.dump', 'guardianeye-20260301-0200.dump'; Newest = 'guardianeye-20260301-0200.dump' }
        @{ Why = 'a newer new name'; Names = 'guardianeye-20260101-0200.dump', 'sailfold-20260301-0200.dump'; Newest = 'sailfold-20260301-0200.dump' }
        @{ Why = 'unrelated files'; Names = 'zebra-20270101-0200.dump', 'sailfold-20270101-0200.log', 'sailfold-20260101-0200.dump'; Newest = 'sailfold-20260101-0200.dump' }
        @{ Why = 'an empty listing'; Names = @(); Newest = $null }
    )
    foreach ($case in $cases) {
        $picked = Select-SailfoldDump @($case.Names)
        if ($picked -ne $case.Newest) { throw "With $($case.Why), expected '$($case.Newest)' but picked '$picked'." }
    }
    Write-Output 'Backup dump checks passed.'
} finally {
    Remove-Item -LiteralPath $stub -Force -ErrorAction SilentlyContinue
}
exit 0
