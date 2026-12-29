# Dot-sourced by backup-sailfold.ps1 and its tests.
# Refuses an rclone remote that does not encrypt. Only the remote's name and type are read, never its configuration.
function Assert-SailfoldEncryptedRemote([string]$Rclone, [string]$Remote) {
    $name = ($Remote -split ':', 2)[0]
    $listing = @(& $Rclone listremotes --long)
    if ($LASTEXITCODE -ne 0) {
        throw "rclone could not list its remotes (exit $LASTEXITCODE), so '${name}:' cannot be checked. Local dump kept; nothing was uploaded. Run 'rclone listremotes --long' to see why, then run the backup again."
    }
    $line = $listing | Where-Object { $_ -cmatch "^$([regex]::Escape($name)):\s" } | Select-Object -First 1
    if (-not $line) {
        throw "rclone remote '${name}:' is not configured. Local dump kept; nothing was uploaded. Create it with 'rclone config', or pass -Remote with the name of your crypt remote."
    }
    $type = (($line -split ':', 2)[1].Trim() -split '\s+')[0]
    if ($type -cne 'crypt') {
        throw "rclone remote '${name}:' has the type '$type', not 'crypt', so it would not encrypt what is uploaded. Local dump kept; nothing was uploaded. Pass -Remote with a crypt remote (docs/operations.md, 'Backups'), then run the backup again."
    }
}
