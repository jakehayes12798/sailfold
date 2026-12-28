# Dot-sourced by backup-guardianeye.ps1 and its tests.
# Keeps one database dump per calendar month, in its own off-site folder, for 12 months. The month comes from the dump's name, so a
# run that failed to upload is made up by the next one and nothing has to be remembered between runs.
function Copy-SailfoldMonthlyDump([string]$Rclone, [string]$Dump, [string]$Destination) {
    $name = Split-Path $Dump -Leaf
    if ($name -notmatch '^guardianeye-(\d{6})\d\d-\d{6}\.dump$') {
        throw "The monthly copy was not made: '$name' is not named guardianeye-yyyyMMdd-HHmmss.dump, so its month is unknown. Pass the dump written by backup-guardianeye.ps1."
    }
    $month = $matches[1]

    # Listing a folder that does not exist yet fails on some targets, so make it first.
    & $Rclone mkdir $Destination | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "The monthly copy was not made: rclone could not create '$Destination' (exit $LASTEXITCODE). The rclone messages above name the cause; fix it and run the backup again."
    }
    $held = @(& $Rclone lsf $Destination --files-only)
    if ($LASTEXITCODE -ne 0) {
        throw "The monthly copy was not made: rclone could not list '$Destination' (exit $LASTEXITCODE). The rclone messages above name the cause; fix it and run the backup again."
    }

    if ($held -like "guardianeye-$month*.dump") {
        $result = "Monthly copy for $month is already in '$Destination'."
    } else {
        & $Rclone copy $Dump $Destination --retries 3 | Out-Null
        if ($LASTEXITCODE -ne 0) {
            throw "rclone failed to upload the monthly copy '$name' to '$Destination' (exit $LASTEXITCODE). The rclone messages above name the cause; fix it and run the backup again. The next run tries again."
        }
        $result = "Monthly copy kept: '$name' in '$Destination'."
    }

    # Only after this month's copy is known to be there, so a failing upload never shrinks what is held.
    & $Rclone delete $Destination --min-age 365d --include 'guardianeye-*.dump' | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "rclone could not remove monthly copies older than 12 months from '$Destination' (exit $LASTEXITCODE). The rclone messages above name the cause; fix it and run the backup again."
    }
    $result
}
