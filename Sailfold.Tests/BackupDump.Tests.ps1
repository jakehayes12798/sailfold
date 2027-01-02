$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../scripts/sailfold-backup-dump.ps1')
$stub = Join-Path ([IO.Path]::GetTempPath()) ('sf-pgdump-' + [guid]::NewGuid().ToString('N') + '.ps1')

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
    foreach ($table in 'core.location_observation', 'core.location_sharing') {
        if ($SailfoldBackupExcludedData -notcontains $table) { throw "$table must be left out of the backup." }
        if ((Get-SailfoldRestoreVerdict $table '3' '0') -ne 'excluded') { throw "An empty restored $table is expected." }
        foreach ($restored in '2', 'MISSING') {
            if ((Get-SailfoldRestoreVerdict $table '2' $restored) -ne 'differs') { throw "$table restored as '$restored' must be reported." }
        }
    }
    if ((Get-SailfoldRestoreVerdict 'core.access_log' '3' '3') -ne 'same') { throw 'Equal counts must match.' }
    if ((Get-SailfoldRestoreVerdict 'core.access_log' '3' '0') -ne 'differs') { throw 'Lost rows in a backed up table must be reported.' }
    . (Join-Path $PSScriptRoot '../scripts/sailfold-backup-remote.ps1')
    function Get-RemoteRefusal([string]$Body, [string]$Remote) {
        Set-Content -LiteralPath $stub -Value $Body
        try { Assert-SailfoldEncryptedRemote $stub $Remote } catch { return $_.Exception.Message }
    }
    $listing = "'synthetic-crypt: crypt'; 'synthetic-plain:  drive'; exit 0"
    if ($null -ne (Get-RemoteRefusal $listing 'synthetic-crypt:backups')) { throw 'A crypt remote must be accepted.' }
    $plain = Get-RemoteRefusal $listing 'synthetic-plain:backups'
    if ($plain -notlike "*'synthetic-plain:'*type 'drive', not 'crypt'*nothing was uploaded*-Remote*") { throw "A remote that does not encrypt was not refused with its cause and next step: $plain" }
    $absent = Get-RemoteRefusal $listing 'absent:backups'
    if ($absent -notlike "*'absent:' is not configured*rclone config*") { throw "An unknown remote: $absent" }
    $broken = Get-RemoteRefusal 'exit 3' 'synthetic-crypt:backups'
    if ($broken -notlike '*exit 3*nothing was uploaded*') { throw "An unreadable remote list must be refused: $broken" }
    Write-Output 'Backup dump checks passed.'
} finally {
    Remove-Item -LiteralPath $stub -Force -ErrorAction SilentlyContinue
}
exit 0
