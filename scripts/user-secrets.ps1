# The one reader of a project's .NET User Secrets. Dot-sourced by the scripts that need them; each adds its own validation.

function Read-SailfoldUserSecrets {
    <#
    .SYNOPSIS
      Returns a project's User Secrets as a hashtable, or throws with dotnet's own diagnostic.
    .PARAMETER Project
      The project folder.
    .PARAMETER Dotnet
      The dotnet command or its full path.
    .PARAMETER NextStep
      What the person should do when the read fails.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Project,
        [string]$Dotnet = 'dotnet',
        [string]$NextStep = 'verify the .NET SDK and the project path, run as the user who set the secrets, then run the script again.'
    )

    # Windows PowerShell turns redirected native errors into terminating ones under 'Stop', before the exit code can be read.
    $ErrorActionPreference = 'Continue'
    $PSNativeCommandUseErrorActionPreference = $false
    $lines = @(& $Dotnet user-secrets list --project $Project 2>&1)
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        # A failed listing can still print values, which must not reach the message.
        $diagnostic = @(foreach ($line in $lines) {
                if ([string]$line -match '^(?<key>[^=]+?) = ') { "$($Matches.key) = <redacted value>" } else { [string]$line }
            }) -join ' '
        if ([string]::IsNullOrWhiteSpace($diagnostic)) { $diagnostic = 'dotnet returned no diagnostic output.' }
        throw "Could not read User Secrets for project '$Project' (dotnet exit code $exitCode): $diagnostic Next: $NextStep"
    }

    $secrets = @{}
    foreach ($line in $lines) {
        if ([string]$line -match '^(?<key>.+?) = (?<value>.*)$') { $secrets[$Matches.key] = $Matches.value }
    }
    return , $secrets
}
