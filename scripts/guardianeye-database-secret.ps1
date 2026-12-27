. "$PSScriptRoot\sailfold-secret-helpers.ps1"
function Get-SailfoldDatabaseConnectionString([string[]]$SecretsProjects, [string]$Variable = 'GuardianEye__Database__ConnectionStringSecretId') {
    # A variable saved after this session or scheduled task started is only in the user environment.
    $secretId = [Environment]::GetEnvironmentVariable($Variable)
    if (-not $secretId) { $secretId = [Environment]::GetEnvironmentVariable($Variable, 'User') }
    foreach ($project in $SecretsProjects) {
        if ($secretId) { break }
        if (-not $project) { continue }
        foreach ($line in (& dotnet user-secrets list --project $project 2>$null)) {
            if ($line -match '^GuardianEye:Database:ConnectionStringSecretId = (?<v>.*)$') {
                $secretId = $Matches.v
                break
            }
        }
        if ($secretId) { break }
    }
    if (-not $secretId) {
        if ($Variable -ne 'GuardianEye__Database__ConnectionStringSecretId') { throw "No database secret id found in the $Variable environment variable. Run scripts/setup-backup-role.ps1, then try again." }
        throw 'No database secret id found: set the GuardianEye__Database__ConnectionStringSecretId environment variable (or GuardianEye:Database:ConnectionStringSecretId in User Secrets).'
    }
    if (-not (Get-Command bws -ErrorAction SilentlyContinue)) { throw 'bws was not found on PATH.' }
    if (-not $env:BWS_ACCESS_TOKEN) { throw 'BWS_ACCESS_TOKEN is not set in this session.' }

    return Get-SailfoldVaultValue $secretId
}
