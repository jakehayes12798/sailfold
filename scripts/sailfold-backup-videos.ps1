# Dot-sourced by backup-guardianeye.ps1 and its tests.
# Copies attached videos without filling the target: the database backup shares it, and a full target would stop that.
function Copy-SailfoldVideos([string]$Rclone, [string]$Source, [string]$Destination, [long]$ReserveBytes) {
    if (-not (Test-Path -LiteralPath $Source) -or -not (Get-ChildItem -LiteralPath $Source -Recurse -File | Select-Object -First 1)) {
        return "No attached videos at '$Source' yet, so none were copied."
    }

    # A remote name has two or more characters before its colon; a single one is a Windows drive letter.
    if ($Destination -match '^([^\\/:]{2,}):') {
        $space = $matches[1] + ':'
    } else {
        New-Item -ItemType Directory -Force $Destination | Out-Null
        $space = $Destination
    }
    $about = (& $Rclone about $space --json) -join "`n"
    if ($LASTEXITCODE -ne 0) {
        throw "Attached videos were not copied: 'rclone about $space' failed (exit $LASTEXITCODE), so the free space is unknown. Run that command to see why, then run the backup again."
    }
    $free = ($about | ConvertFrom-Json).free

    $limit = @()
    if ($null -ne $free) {
        $budget = [long]$free - $ReserveBytes
        if ($budget -le 0) {
            throw "Attached videos were not copied: '$space' has $([math]::Round($free / 1GB, 1)) GB free, at or under the $([math]::Round($ReserveBytes / 1GB, 1)) GB kept for the database and document backups. Free up space or move the backup to a larger target."
        }
        # Only bytes still to be uploaded count, so videos already copied cost nothing. "cautious" never starts a file that would not fit.
        $limit = @('--max-transfer', "${budget}B", '--cutoff-mode', 'cautious')
    }

    & $Rclone copy $Source $Destination --retries 3 @limit
    if ($LASTEXITCODE -eq 8) {
        throw "Some attached videos were not copied: uploading all of them would leave less than $([math]::Round($ReserveBytes / 1GB, 1)) GB free on '$space'. Free up space or move the backup to a larger target."
    }
    if ($LASTEXITCODE -ne 0) {
        throw "rclone failed to upload the attached videos from '$Source' (exit $LASTEXITCODE). The rclone messages above name the cause; fix it and run the backup again."
    }
    if ($null -eq $free) { return "Attached videos copied to '$Destination'. '$space' does not report free space, so no limit was applied." }
    "Attached videos copied to '$Destination'."
}
