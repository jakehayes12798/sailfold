<#
.SYNOPSIS
  Checks, and with -Apply sets, what keeps a Windows Sailfold host available: no sleep on AC power, services that
  start by themselves and restart after a failure, Tailscale unattended mode and Windows Update active hours.

.DESCRIPTION
  Without -Apply nothing is changed and no elevation is needed. With -Apply, run from an elevated (Run as
  administrator) PowerShell prompt, signed in as the Windows user who set up Tailscale. Run it on the host, after
  install-gateway-service.ps1. It is safe to run again: settings that are already right are left alone.

  It reports each item as OK, Applied or Failed and returns exit code 1 when any item is Failed. It covers:
    - Sleep and hibernation on AC power are off in the active power plan. Run it again after changing plans.
    - PostgreSQL and Tailscale start automatically, restart after their first and second failure, and are running.
      The SailfoldGateway service is checked only, because install-gateway-service.ps1 sets it.
    - Tailscale runs unattended, so it connects before anyone signs in.
    - Windows Update active hours, so automatic restarts happen outside them. Windows can still restart during
      active hours once an update's deadline has passed.

.PARAMETER Apply
  Change the settings that are wrong.
.PARAMETER ActiveHoursStart
  The hour (0 to 23) active hours start. Default 6.
.PARAMETER ActiveHoursEnd
  The hour (0 to 23) active hours end. Default 0 (midnight). Active hours may span at most 18 hours.
.PARAMETER PostgresService
  The PostgreSQL service the gateway uses, for example postgresql-x64-18. Needed only when it cannot be told.

.EXAMPLE
  .\scripts\set-host-always-on.ps1            # check only
.EXAMPLE
  .\scripts\set-host-always-on.ps1 -Apply     # elevated
#>
[CmdletBinding()]
param(
    [switch]$Apply,
    [int]$ActiveHoursStart = 6,
    [int]$ActiveHoursEnd = 0,
    [string]$PostgresService
)

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')
$ErrorActionPreference = 'Stop'
if (Get-Variable -Name IsLinux -ValueOnly -ErrorAction SilentlyContinue) {
    throw 'set-host-always-on.ps1 configures a Windows host. On Linux, follow docs/quickstart-linux.md.'
}
. (Join-Path $PSScriptRoot 'host-always-on-settings.ps1')

$results = @(Invoke-SailfoldAlwaysOn -Apply:$Apply -ActiveHoursStart $ActiveHoursStart -ActiveHoursEnd $ActiveHoursEnd -PostgresService $PostgresService)
foreach ($result in $results) {
    $color = switch ($result.Status) { 'Failed' { 'Red' } 'Applied' { 'Yellow' } default { 'Green' } }
    Write-SailfoldHost ("{0}: {1} {2}" -f $result.Status, $result.Item, $result.Detail).TrimEnd() -ForegroundColor $color
}
$failed = @($results | Where-Object Status -eq 'Failed').Count
if ($failed) {
    $next = if ($Apply) { 'Follow the next step on each Failed line, then run this again.' } else { 'Run again with -Apply from an elevated prompt, or follow each next step.' }
    Write-SailfoldHost "$failed of $($results.Count) items failed. $next"
    exit 1
}
Write-SailfoldHost "All $($results.Count) items are right. Restart the PC once and check the public /healthz from another device before signing in."
exit 0
