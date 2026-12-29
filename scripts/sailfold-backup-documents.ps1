# Dot-sourced by backup-sailfold.ps1 and its tests.
# Picks the document folder the backup copies, so a folder left at the default path is not mistaken for the configured one.
function Resolve-SailfoldBackupDocumentRoot {
    <#
    .SYNOPSIS
      Returns Path (the folder to copy), Warning and Failure. A folder that was not passed follows the Sailfold:Documents:Root User Secret.
    .PARAMETER Requested
      The -DocumentRoot value, or its default.
    .PARAMETER Given
      Whether the caller passed -DocumentRoot.
    .PARAMETER Default
      The built-in default folder. Tasks registered by earlier versions pass it even when nobody chose it.
    .PARAMETER Configured
      The Sailfold:Documents:Root User Secret, or nothing when it is not set.
    .PARAMETER Reschedule
      How to re-register the scheduled backup on this system.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Requested,
        [bool]$Given,
        [Parameter(Mandatory)][string]$Default,
        [string]$Configured,
        [string]$Reschedule = 're-run with -Register'
    )

    $result = [pscustomobject]@{ Path = $Requested; Warning = $null; Failure = $null }
    if (-not $Configured) { return $result }
    if (-not $Given) { $result.Path = $Configured; return $result }
    if ($Requested.TrimEnd('\', '/') -eq $Configured.TrimEnd('\', '/')) { return $result }

    $difference = "The documents were copied from '$Requested', but Sailfold:Documents:Root is '$Configured'."
    # Passing another folder can be deliberate (the installer's -DocumentRoot wins over the secret); the default rarely is.
    if ($Requested.TrimEnd('\', '/') -eq $Default.TrimEnd('\', '/')) {
        $result.Failure = "$difference To back up the configured folder, $Reschedule without -DocumentRoot, or pass -DocumentRoot '$Configured'."
    } else {
        $result.Warning = "$difference If the Gateway stores documents in the configured folder, pass -DocumentRoot with it (and $Reschedule)."
    }
    return $result
}
