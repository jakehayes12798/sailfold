# Checks the attached-video copy: the free-space guard with a stand-in for rclone, then a real copy to a local folder when rclone is installed.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../scripts/sailfold-backup-videos.ps1')
$work = Join-Path ([IO.Path]::GetTempPath()) ('ge-videos-' + [guid]::NewGuid().ToString('N'))
$source = Join-Path $work 'videos'
$stub = Join-Path $work 'rclone-stub.ps1'
$calls = Join-Path $work 'calls.txt'

function Assert-True($Condition, [string]$Message) { if (-not $Condition) { throw "Assertion failed: $Message" } }

function Set-Stub([string]$About, [int]$AboutExit = 0, [int]$CopyExit = 0) {
    Remove-Item -LiteralPath $calls -ErrorAction SilentlyContinue
    Set-Content -LiteralPath $stub -Value @"
Add-Content -LiteralPath '$calls' -Value (`$args -join ' ')
if (`$args[0] -eq 'about') { '$About'; exit $AboutExit }
exit $CopyExit
"@
}

function Invoke-Copy([string]$Rclone, [string]$Destination, [long]$Reserve) {
    try { @{ Message = (Copy-SailfoldVideos $Rclone $source $Destination $Reserve); Failed = $false } }
    catch { @{ Message = $_.Exception.Message; Failed = $true } }
}

try {
    New-Item -ItemType Directory -Force $work | Out-Null

    Set-Stub '{}'
    $none = Invoke-Copy $stub 'synthetic:videos' 100
    Assert-True (-not $none.Failed -and $none.Message -like 'No attached videos*') "a missing folder is not a failure: $($none.Message)"
    Assert-True (-not (Test-Path $calls)) 'rclone must not run without videos.'

    New-Item -ItemType Directory -Force $source | Out-Null
    [IO.File]::WriteAllBytes((Join-Path $source 'synthetic.bin'), (New-Object byte[] 4096))

    Set-Stub '{"free":1000}'
    $ok = Invoke-Copy $stub 'synthetic:videos' 100
    Assert-True (-not $ok.Failed) $ok.Message
    Assert-True ((Get-Content $calls -Raw) -like '*about synthetic: --json*--max-transfer 900B --cutoff-mode cautious*') "the upload was not limited to the space above the reserve: $(Get-Content $calls -Raw)"

    Set-Stub '{"free":100}'
    $full = Invoke-Copy $stub 'synthetic:videos' 100
    Assert-True ($full.Failed -and $full.Message -like '*not copied*free*larger target*') "a full target: $($full.Message)"
    Assert-True ((Get-Content $calls -Raw) -notlike '*copy *') 'nothing may be uploaded to a full target.'

    Set-Stub '{"free":1000}' -CopyExit 8
    $over = Invoke-Copy $stub 'synthetic:videos' 100
    Assert-True ($over.Failed -and $over.Message -like 'Some attached videos were not copied*larger target*') "the limit: $($over.Message)"

    Set-Stub '{"free":1000}' -CopyExit 1
    $broken = Invoke-Copy $stub 'synthetic:videos' 100
    Assert-True ($broken.Failed -and $broken.Message -like '*exit 1*run the backup again*') "an upload failure: $($broken.Message)"

    Set-Stub '' -AboutExit 3
    $unknown = Invoke-Copy $stub 'synthetic:videos' 100
    Assert-True ($unknown.Failed -and $unknown.Message -like '*rclone about synthetic:*exit 3*') "unknown free space: $($unknown.Message)"

    Set-Stub '{}'
    $unlimited = Invoke-Copy $stub 'synthetic:videos' 100
    Assert-True (-not $unlimited.Failed -and $unlimited.Message -like '*no limit was applied*') "a target without a quota: $($unlimited.Message)"

    $rclone = (Get-Command rclone -ErrorAction SilentlyContinue).Source
    if ($rclone) {
        $target = Join-Path $work 'target'
        $limited = Invoke-Copy $rclone $target ([long]::MaxValue / 2)
        Assert-True ($limited.Failed -and -not (Test-Path (Join-Path $target 'synthetic.bin'))) "a reserve larger than the disk must copy nothing: $($limited.Message)"
        $copied = Invoke-Copy $rclone $target 0
        Assert-True (-not $copied.Failed) $copied.Message
        Assert-True ((Get-FileHash (Join-Path $target 'synthetic.bin')).Hash -eq (Get-FileHash (Join-Path $source 'synthetic.bin')).Hash) 'the copied video differs from the source.'
    } else {
        Write-Output 'rclone is not installed, so the real local copy was not checked.'
    }
    Write-Output 'Backup video checks passed.'
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
exit 0
