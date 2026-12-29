# Reads the nightly backup log. Shared by check-host-health.ps1 and watch-host.ps1. Needs sailfold-console.ps1 dot-sourced first.

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')

function Get-SailfoldLastOffsiteBackup {
    <#
    .SYNOPSIS
      Returns when the last off-site backup succeeded, as local time, or nothing when the log records none.
    .PARAMETER Path
      The log written by backup-sailfold.ps1. It must exist.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Path)

    $last = Read-SailfoldLogLine $Path | Where-Object { $_ -match '^\d{4}-\d\d-\d\d \d\d:\d\d:\d\dZ? Off-site OK' } | Select-Object -Last 1
    if ($last) {
        # The log writes local time. Lines written by older versions end it with a Z, which was never a conversion to UTC.
        [datetime]::ParseExact($last.Substring(0, 19), 'yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture)
    }
}
