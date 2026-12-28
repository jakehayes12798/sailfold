# Checks the monthly database copy with a real rclone against a local folder, and failures with a stand-in. No remote is used.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../scripts/sailfold-backup-monthly.ps1')
$work = Join-Path ([IO.Path]::GetTempPath()) ('ge-monthly-' + [guid]::NewGuid().ToString('N'))
$target = Join-Path $work 'db-monthly'
$stub = Join-Path $work 'rclone-stub.ps1'
$calls = Join-Path $work 'calls.txt'
$savedConfig = $env:RCLONE_CONFIG

function Assert-True($Condition, [string]$Message) { if (-not $Condition) { throw "Assertion failed: $Message" } }

function New-Dump([string]$Folder, [datetime]$Time) {
    New-Item -ItemType Directory -Force $Folder | Out-Null
    $path = Join-Path $Folder ('guardianeye-{0:yyyyMMdd-HHmmss}.dump' -f $Time)
    Set-Content -LiteralPath $path -Value 'synthetic'
    (Get-Item -LiteralPath $path).LastWriteTime = $Time
    $path
}

function Set-Stub([string]$FailOn) {
    Remove-Item -LiteralPath $calls -ErrorAction SilentlyContinue
    Set-Content -LiteralPath $stub -Value @"
Add-Content -LiteralPath '$calls' -Value (`$args -join ' ')
if (`$args[0] -eq '$FailOn') { exit 1 }
exit 0
"@
}

function Invoke-Monthly([string]$Rclone, [string]$Dump, [string]$Destination) {
    try { @{ Message = (Copy-SailfoldMonthlyDump $Rclone $Dump $Destination); Failed = $false } }
    catch { @{ Message = $_.Exception.Message; Failed = $true } }
}

try {
    New-Item -ItemType Directory -Force $work | Out-Null
    $dumps = Join-Path $work 'dumps'
    $first = New-Dump $dumps (Get-Date -Year 2030 -Month 3 -Day 1)

    foreach ($step in 'mkdir', 'lsf', 'copy', 'delete') {
        Set-Stub $step
        $broken = Invoke-Monthly $stub $first 'synthetic:db-monthly'
        Assert-True ($broken.Failed -and $broken.Message -like '*synthetic:db-monthly*exit 1*run the backup again*') "a failing $step`: $($broken.Message)"
        if ($step -ne 'delete') { Assert-True ((Get-Content $calls -Raw) -notmatch '(?m)^delete ') "nothing may be pruned after a failing $step." }
    }
    $badName = Invoke-Monthly $stub (Join-Path $dumps 'other.dump') 'synthetic:db-monthly'
    Assert-True ($badName.Failed -and $badName.Message -like "*'other.dump'*month is unknown*") "an unexpected name: $($badName.Message)"

    $rclone = (Get-Command rclone -ErrorAction SilentlyContinue).Source
    if (-not $rclone) {
        if ($env:CI) { throw 'rclone is not installed, so the monthly copy was not checked. Install rclone before this test.' }
        Write-Output 'rclone is not installed, so only the failure checks ran.'
        return
    }
    # An empty configuration, so this cannot reach a real remote.
    $env:RCLONE_CONFIG = Join-Path $work 'rclone.conf'
    Set-Content -LiteralPath $env:RCLONE_CONFIG -Value ''

    $now = Get-Date
    $monthStart = Get-Date -Year $now.Year -Month $now.Month -Day 1 -Hour 0 -Minute 0 -Second 1
    $expired = New-Dump $target $now.AddDays(-370)
    $recent = New-Dump $target $now.AddDays(-340)
    $unrelated = Join-Path $target 'notes.txt'
    Set-Content -LiteralPath $unrelated -Value 'synthetic'
    (Get-Item -LiteralPath $unrelated).LastWriteTime = $now.AddDays(-370)

    $firstOfMonth = New-Dump $dumps $monthStart
    $kept = Invoke-Monthly $rclone $firstOfMonth $target
    Assert-True (-not $kept.Failed -and $kept.Message -like 'Monthly copy kept*') "the first run of a month: $($kept.Message)"
    $copy = Join-Path $target (Split-Path $firstOfMonth -Leaf)
    Assert-True (Test-Path -LiteralPath $copy) 'the first run of a month must keep a copy.'
    Assert-True (-not (Test-Path -LiteralPath $expired)) 'a copy older than 12 months must be removed.'
    Assert-True (Test-Path -LiteralPath $recent) 'a copy younger than 12 months must be kept.'
    Assert-True (Test-Path -LiteralPath $unrelated) 'only dumps may be pruned.'

    $later = New-Dump $dumps $monthStart.AddSeconds(1)
    $again = Invoke-Monthly $rclone $later $target
    Assert-True (-not $again.Failed -and $again.Message -like '*already in*') "a later run: $($again.Message)"
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $target (Split-Path $later -Leaf)))) 'a later run in the month must add nothing.'

    $next = New-Dump $dumps $monthStart.AddMonths(1)
    $following = Invoke-Monthly $rclone $next $target
    Assert-True (-not $following.Failed -and (Test-Path -LiteralPath (Join-Path $target (Split-Path $next -Leaf)))) "the next month: $($following.Message)"
    Write-Output 'Backup monthly copy checks passed.'
} finally {
    $env:RCLONE_CONFIG = $savedConfig
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
exit 0
