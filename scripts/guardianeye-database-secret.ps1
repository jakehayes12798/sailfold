. "$PSScriptRoot\sailfold-secret-helpers.ps1"
. "$PSScriptRoot\user-secrets.ps1"
# Separate so a test can stand in for it: a user-level variable cannot be hidden from the process that reads it.
function Get-SailfoldSecretIdVariable([string]$Variable) {
    # A variable saved after this session or scheduled task started is only in the user environment.
    $value = [Environment]::GetEnvironmentVariable($Variable)
    if (-not $value) { $value = [Environment]::GetEnvironmentVariable($Variable, 'User') }
    return $value
}

function Get-SailfoldDatabaseConnectionString([string[]]$SecretsProjects, [string]$Variable = 'Sailfold__Database__ConnectionStringSecretId') {
    $secretId = Get-SailfoldSecretIdVariable $Variable
    $readFailures = @()
    foreach ($project in $SecretsProjects) {
        if ($secretId) { break }
        if (-not $project) { continue }
        # An unreadable project must not hide a later one that holds the id; its cause is reported if none does.
        try { $secretId = (Read-SailfoldUserSecrets -Project $project)['Sailfold:Database:ConnectionStringSecretId'] }
        catch { $readFailures += $_.Exception.Message }
    }
    if (-not $secretId) {
        if ($Variable -ne 'Sailfold__Database__ConnectionStringSecretId') { throw "No database secret id found in the $Variable environment variable. Run scripts/setup-backup-role.ps1, then try again." }
        throw 'No database secret id found: set the Sailfold__Database__ConnectionStringSecretId environment variable (or Sailfold:Database:ConnectionStringSecretId in User Secrets). ' + ($readFailures -join ' ')
    }
    if (-not (Get-Command bws -ErrorAction SilentlyContinue)) { throw 'bws was not found on PATH. Install the Bitwarden Secrets Manager CLI, add it to PATH and run this script again.' }
    if (-not $env:BWS_ACCESS_TOKEN) { throw 'BWS_ACCESS_TOKEN is not set in this session. Set it from your password manager and run this script again.' }

    return Get-SailfoldVaultValue $secretId
}
