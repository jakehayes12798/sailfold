<#
.SYNOPSIS
  Returns PostgreSQL's bin folder for the host scripts: the newest supported major version that is installed.
.DESCRIPTION
  Sailfold targets PostgreSQL 18. A host that has not been upgraded yet still has only 17, so that folder is used until 18 is
  installed (see docs/postgresql-upgrade.md). PostgreSQL 18's client tools also work against a 17 server, so it is safe to
  pick 18 while the upgrade is in progress. When neither is installed the PostgreSQL 18 folder is returned, so the caller's
  "not found" message names the version to install.
.PARAMETER Psql
  Returns the path to psql instead: the one on PATH when there is one, otherwise the one in the newest supported version's bin
  folder that has it. Returns nothing when neither has it, so the caller can say what to do.
.PARAMETER Root
  The folder that holds one folder per major version. Defaults to the platform's install location.
#>
[CmdletBinding()]
[OutputType([string])]
param(
    [string]$Root = $(if (Get-Variable -Name IsLinux -ValueOnly -ErrorAction SilentlyContinue) { '/usr/lib/postgresql' } else { 'C:\Program Files\PostgreSQL' }),
    [switch]$Psql
)

$exeSuffix = if (Get-Variable -Name IsLinux -ValueOnly -ErrorAction SilentlyContinue) { '' } else { '.exe' }
# A root that starts with '/' is a Linux path and keeps its slashes, also when a test reads it on Windows.
$folders = foreach ($version in 18, 17) {
    if ($Root.StartsWith('/')) { "$Root/$version/bin" } else { Join-Path (Join-Path $Root "$version") 'bin' }
}
if ($Psql) {
    $onPath = Get-Command psql -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    return $folders | ForEach-Object { Join-Path $_ "psql$exeSuffix" } | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}
$installed = $folders | Where-Object { Test-Path -LiteralPath (Join-Path $_ "pg_dump$exeSuffix") -PathType Leaf } | Select-Object -First 1
if ($installed) { $installed } else { $folders[0] }
