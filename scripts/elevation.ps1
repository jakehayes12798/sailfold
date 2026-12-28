# The one elevation check of the Windows host scripts. Dot-sourced by the scripts that need an administrator prompt.

function Test-SailfoldAdmin {
    <#
    .SYNOPSIS
      Returns whether this session runs as a local administrator (an elevated prompt). Windows only.
    #>
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    ([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}
