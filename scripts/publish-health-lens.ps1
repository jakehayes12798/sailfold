<#
.SYNOPSIS
  Publishes the Health Lens to a stable folder so Claude can run it from there. Rebuilding the project no longer
  fails because a running MCP client has the program file locked.
.DESCRIPTION
  Re-run after changing Health Lens code. If an MCP client is running the old copy, restart it (or stop the
  'GuardianEye.Lens.Health.dll' dotnet process) so it picks up the new files.
#>
param([string]$Output = "C:\Dev\guardianeye\health-lens")

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'set-private-folder-acl.ps1')
. (Join-Path $PSScriptRoot 'publish-lens.ps1')
$interactive = [Security.Principal.WindowsIdentity]::GetCurrent().Name
Publish-SailfoldLens -Project (Join-Path $repo 'Sailfold.Lens.Health') -Output $Output -Entry 'GuardianEye.Lens.Health.dll' -InteractiveAccount $interactive
Write-SailfoldHost "Published to $Output"
Write-SailfoldHost "Register with Claude Code:  claude mcp add guardianeye-health -- dotnet `"$Output\GuardianEye.Lens.Health.dll`""
