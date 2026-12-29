# The one reader of a database connection string for the host scripts. Dot-sourced by the scripts that need its parts.

function ConvertFrom-SailfoldConnectionString {
    <#
    .SYNOPSIS
      Returns a connection string's settings as a hashtable with case-insensitive keys, such as Host, Database and Password.
    .DESCRIPTION
      Quoted values are read as Npgsql reads them, so a password that holds ';' or '=' stays whole.
    .PARAMETER ConnectionString
      The connection string. It holds a password, so it never appears in a message.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$ConnectionString)

    $builder = New-Object System.Data.Common.DbConnectionStringBuilder
    # The set_/get_ calls are deliberate: PowerShell treats property syntax on this type as a key lookup.
    # The parser's own message is left out, because it can quote a piece of the connection string.
    try { $builder.set_ConnectionString($ConnectionString) }
    catch { throw 'The database connection string could not be parsed. Correct the quoting in the stored secret (a value that holds '';'' must be in quotes), then run the script again.' }

    $settings = @{}
    foreach ($key in $builder.get_Keys()) { $settings[$key] = [string]$builder[$key] }
    return $settings
}
