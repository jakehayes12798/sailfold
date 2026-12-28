. "$PSScriptRoot\sailfold-secret-helpers.ps1"
function Get-SailfoldDatabaseConnectionString([string[]]$SecretsProjects, [string]$Variable = 'Sailfold__Database__ConnectionStringSecretId') {
    # A variable saved after this session or scheduled task started is only in the user environment.
    $secretId = [Environment]::GetEnvironmentVariable($Variable)
    if (-not $secretId) { $secretId = [Environment]::GetEnvironmentVariable($Variable, 'User') }
    foreach ($project in $SecretsProjects) {
        if ($secretId) { break }
        if (-not $project) { continue }
        foreach ($line in (& dotnet user-secrets list --project $project 2>$null)) {
            if ($line -match '^Sailfold:Database:ConnectionStringSecretId = (?<v>.*)$') {
                $secretId = $Matches.v
                break
            }
        }
        if ($secretId) { break }
    }
    if (-not $secretId) {
        if ($Variable -ne 'Sailfold__Database__ConnectionStringSecretId') { throw "No database secret id found in the $Variable environment variable. Run scripts/setup-backup-role.ps1, then try again." }
        throw 'No database secret id found: set the Sailfold__Database__ConnectionStringSecretId environment variable (or Sailfold:Database:ConnectionStringSecretId in User Secrets).'
    }
    if (-not (Get-Command bws -ErrorAction SilentlyContinue)) { throw 'bws was not found on PATH. Install the Bitwarden Secrets Manager CLI, add it to PATH and run this script again.' }
    if (-not $env:BWS_ACCESS_TOKEN) { throw 'BWS_ACCESS_TOKEN is not set in this session. Set it from your password manager and run this script again.' }

    return Get-SailfoldVaultValue $secretId
}
