# Dot-sourced by install-gateway-service.ps1 and its tests.

function Select-SailfoldPostgresService {
    <#
    .SYNOPSIS
      Returns the Windows service of the PostgreSQL server the gateway connects to, or $null when it cannot be told apart.
    .DESCRIPTION
      The PostgreSQL installer names its service postgresql-x64-<major>. During an upgrade two of them are installed, so the
      first name is not necessarily the server in use: the major version the server reports decides. A single installed
      service is used when no name carries that version, for example one installed by another packager.
    .PARAMETER ServiceName
      The installed services whose names start with 'postgresql'.
    .PARAMETER ServerVersionNum
      What 'SHOW server_version_num' returned on the connection the gateway uses, for example 180007. Empty when unknown.
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([string[]]$ServiceName, [string]$ServerVersionNum)

    $services = @($ServiceName | Where-Object { $_ })
    if ($ServerVersionNum -match '^\s*(\d{2})\d{4}\s*$') {
        $major = $Matches[1]
        $match = @($services | Where-Object { $_ -match "^postgresql(-x64)?-$major$" })
        if ($match.Count -eq 1) { return $match[0] }
    }
    if ($services.Count -eq 1) { return $services[0] }
    return $null
}
