. (Join-Path $PSScriptRoot 'sailfold-console.ps1')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'gateway-secret-prompts.ps1')

function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw "Assertion failed: $Message" }
}

function New-TestSecrets {
    return @{
        'GuardianEye:Database:ConnectionStringSecretId' = 'synthetic-database-id'
        'GuardianEye:Plaid:ClientId' = 'synthetic-plaid-client-id'
    }
}

$project = Join-Path ([System.IO.Path]::GetTempPath()) 'Sailfold.Gateway.Tests'
$saved = [System.Collections.Generic.List[string]]::new()
$prompted = [System.Collections.Generic.List[string]]::new()
$prompt = {
    param($key, $purpose)
    $prompted.Add($key)
    return "synthetic-value-for-$key"
}
$save = {
    param($key, $value, $projectPath)
    Assert-True ($projectPath -eq $project) 'the configured Gateway project is passed to the save action'
    $saved.Add($key)
}

# Missing-only prompts only for missing Plaid IDs, and persists each answer.
$secrets = New-TestSecrets
$requirements = Get-GatewayBwsIdentifierRequirements -Secrets $secrets
$expected = @(
    'GuardianEye:Database:ConnectionStringSecretId',
    'GuardianEye:Plaid:ClientIdSecretId',
    'GuardianEye:Plaid:ClientSecretSecretId',
    'GuardianEye:Plaid:TokenProjectId'
)
$directClientIdRequirements = Get-GatewayBwsIdentifierRequirements -Secrets $secrets
Assert-True (($directClientIdRequirements.Key -join '|') -eq 'GuardianEye:Database:ConnectionStringSecretId|GuardianEye:Plaid:ClientSecretSecretId|GuardianEye:Plaid:TokenProjectId') 'a direct Plaid client ID is not treated as a BWS reference'
$secrets['GuardianEye:Plaid:ClientIdSecretId'] = 'synthetic-plaid-client-id-ref'
$requirements = Get-GatewayBwsIdentifierRequirements -Secrets $secrets
Assert-True (($requirements.Key -join '|') -eq ($expected -join '|')) 'an existing legacy Plaid client-ID BWS reference remains in the manifest for reprompt-all'
$databaseOnly = Get-GatewayBwsIdentifierRequirements -Secrets @{ 'GuardianEye:Database:ConnectionStringSecretId' = 'synthetic-database-id' }
Assert-True (($databaseOnly.Key -join '|') -eq 'GuardianEye:Database:ConnectionStringSecretId') 'unset optional integrations do not add prompts'
$epic = @{
    'GuardianEye:Database:ConnectionStringSecretId' = 'synthetic-database-id'
    'GuardianEye:HealthSystems:RedirectUri' = 'https://synthetic.example/callback'
    'GuardianEye:HealthSystems:Systems:first-clinic:FhirBase' = 'https://fhir.synthetic.example/r4'
    'GuardianEye:HealthSystems:Systems:first-clinic:Name' = 'Synthetic Clinic'
    'GuardianEye:HealthSystems:Systems:first-clinic:ClientId' = 'synthetic-public-client-id'
    'GuardianEye:HealthSystems:Systems:first-clinic:PublicClient' = 'true'
}
Assert-True (Test-GatewayHealthSystemsConfigured -Secrets $epic) 'configured Epic systems satisfy the shared configuration predicate'
Assert-True (-not (Test-GatewayHealthSystemsConfigured -Secrets @{ 'GuardianEye:HealthSystems:RedirectUri' = 'https://synthetic.example/callback' })) 'Epic configuration requires at least one FHIR system'
Assert-True (-not (Test-GatewayHealthSystemsConfigured -Secrets @{ 'GuardianEye:HealthSystems:Systems:first-clinic:FhirBase' = 'https://fhir.synthetic.example/r4' })) 'Epic configuration requires an HTTPS callback'
$epicRequirements = Get-GatewayBwsIdentifierRequirements -Secrets $epic
Assert-True (($epicRequirements.Key -join '|') -eq 'GuardianEye:Database:ConnectionStringSecretId|GuardianEye:HealthSystems:TokenProjectId') 'configured public Epic clients need the token project but no client ID or secret BWS reference'
$epic['GuardianEye:HealthSystems:Systems:first-clinic:PublicClient'] = 'false'
$epic['GuardianEye:HealthSystems:ClientSecretId'] = 'synthetic-epic-default-secret-id'
$epicRequirements = Get-GatewayBwsIdentifierRequirements -Secrets $epic
Assert-True (($epicRequirements.Key -join '|') -eq 'GuardianEye:Database:ConnectionStringSecretId|GuardianEye:HealthSystems:TokenProjectId|GuardianEye:HealthSystems:ClientSecretId') 'a configured legacy Epic default secret satisfies confidential systems that do not override it'
$epic.Remove('GuardianEye:HealthSystems:ClientSecretId')
$epicRequirements = Get-GatewayBwsIdentifierRequirements -Secrets $epic
Assert-True (($epicRequirements.Key -join '|') -eq 'GuardianEye:Database:ConnectionStringSecretId|GuardianEye:HealthSystems:TokenProjectId|GuardianEye:HealthSystems:Systems:first-clinic:ClientSecretId') 'confidential Epic systems without a default secret require their per-system secret ID'
$epic['GuardianEye:HealthSystems:ClientIdSecretId'] = 'synthetic-epic-default-client-id-ref'
$epic['GuardianEye:HealthSystems:Systems:first-clinic:ClientIdSecretId'] = 'synthetic-epic-system-client-id-ref'
$epicRequirements = Get-GatewayBwsIdentifierRequirements -Secrets $epic
Assert-True (($epicRequirements.Key -join '|') -eq 'GuardianEye:Database:ConnectionStringSecretId|GuardianEye:HealthSystems:TokenProjectId|GuardianEye:HealthSystems:ClientIdSecretId|GuardianEye:HealthSystems:Systems:first-clinic:ClientIdSecretId|GuardianEye:HealthSystems:Systems:first-clinic:ClientSecretId') 'configured Epic client-ID BWS references remain in the manifest for reprompt-all'

# Epic prompts name each system by its configured Name and FHIR host, not just its index.
$labelled = @{
    'GuardianEye:Database:ConnectionStringSecretId' = 'synthetic-database-id'
    'GuardianEye:HealthSystems:RedirectUri' = 'https://synthetic.example/callback'
    'GuardianEye:HealthSystems:Systems:first-clinic:FhirBase' = 'https://fhir.first.synthetic.example/r4'
    'GuardianEye:HealthSystems:Systems:first-clinic:Name' = 'First Synthetic Health'
    'GuardianEye:HealthSystems:Systems:second-clinic:Name' = 'Second Synthetic Health'
    'GuardianEye:HealthSystems:Systems:second-clinic:FhirBase' = 'https://fhir.second.synthetic.example/r4'
}
$labelRequirements = Get-GatewayBwsIdentifierRequirements -Secrets $labelled
$firstPurpose = ($labelRequirements | Where-Object Key -eq 'GuardianEye:HealthSystems:Systems:first-clinic:ClientSecretId').Purpose
$secondPurpose = ($labelRequirements | Where-Object Key -eq 'GuardianEye:HealthSystems:Systems:second-clinic:ClientSecretId').Purpose
Assert-True ($firstPurpose -eq 'Health portal client secret for First Synthetic Health (fhir.first.synthetic.example)') 'a named Epic system is identified by name and FHIR host in its prompt'
Assert-True ($secondPurpose -eq 'Health portal client secret for Second Synthetic Health (fhir.second.synthetic.example)') 'a second system gets its own name and FHIR host in the prompt'

# The release entry point must gather IDs before the password prompt, service stop and migration.
$releaseScript = Get-Content (Join-Path $PSScriptRoot 'republish-all.ps1') -Raw
$promptPosition = $releaseScript.IndexOf('Set-GatewayBwsIdentifiers', [StringComparison]::Ordinal)
$passwordPosition = $releaseScript.IndexOf('Password for the Postgres superuser', [StringComparison]::Ordinal)
$stopPosition = $releaseScript.IndexOf("Write-Step 'Stopping running Lens processes'", [StringComparison]::Ordinal)
$migrationPosition = $releaseScript.IndexOf("Write-Step 'Applying core, pets, health, finance, bills, smart home, vehicles and wellness migrations'", [StringComparison]::Ordinal)
Assert-True ($promptPosition -ge 0 -and $passwordPosition -gt $promptPosition -and $stopPosition -gt $passwordPosition -and $migrationPosition -gt $stopPosition) 'all prompts happen before password entry, service stops and migrations'

$nothingInBitwarden = { @() }
$prompted.Clear(); $saved.Clear()
$output = @(Set-GatewayBwsIdentifiers -Secrets $secrets -Project $project -ListSecrets $nothingInBitwarden -PromptForId $prompt -SaveUserSecret $save 6>&1 | Out-String -Width 500)
Assert-True (($prompted -join '|') -eq 'GuardianEye:Plaid:ClientSecretSecretId|GuardianEye:Plaid:TokenProjectId') 'missing-only prompts for just the unset applicable IDs'
Assert-True (($saved -join '|') -eq ($prompted -join '|')) 'missing IDs are saved to Gateway User Secrets'
Assert-True ($secrets['GuardianEye:Plaid:TokenProjectId'] -eq 'synthetic-value-for-GuardianEye:Plaid:TokenProjectId') 'saved IDs update the in-memory settings used by the release'
Assert-True (-not ($output -match 'synthetic-value-for-')) 'entered IDs are not printed'

# Force-all prompts for every applicable ID, including the ones already set.
$secrets = New-TestSecrets
$secrets['GuardianEye:Plaid:ClientIdSecretId'] = 'synthetic-existing-client-id-ref'
$prompted.Clear(); $saved.Clear()
$null = Set-GatewayBwsIdentifiers -Secrets $secrets -Project $project -RepromptAll -PromptForId $prompt -SaveUserSecret $save
Assert-True (($prompted -join '|') -eq ($expected -join '|')) 'force-all prompts for every applicable ID, including configured legacy client-ID references'
Assert-True (($saved -join '|') -eq ($expected -join '|')) 'force-all replaces every applicable Gateway User Secret'

# Blank input for a project ID and cancellation of a secret both name the missing key and stop before saving.
foreach ($case in @(
    @{ Name = 'blank'; Key = 'GuardianEye:Plaid:TokenProjectId'; Secrets = @{ 'GuardianEye:Database:ConnectionStringSecretId' = 'synthetic-database-id'; 'GuardianEye:Plaid:ClientSecretSecretId' = 'synthetic-plaid-secret-ref' }; Answer = { param($key, $purpose) '  ' } },
    @{ Name = 'cancelled'; Key = 'GuardianEye:Database:ConnectionStringSecretId'; Secrets = @{}; Answer = { param($key, $purpose) $null } }
)) {
    $secrets = $case.Secrets
    $saved.Clear()
    $failure = $null
    try { Set-GatewayBwsIdentifiers -Secrets $secrets -Project $project -ListSecrets $nothingInBitwarden -PromptForId $case.Answer -SaveUserSecret $save }
    catch { $failure = $_.Exception.Message }
    Assert-True ($failure -like "*$($case.Key)*") "$($case.Name) input identifies the setting that must be provided"
    Assert-True ($failure -like '*No services were stopped and no migrations were run*') "$($case.Name) input confirms it stopped before release side effects"
    Assert-True ($saved.Count -eq 0) "$($case.Name) input does not save a blank value"
}

# The expected Bitwarden name drops the prefix and the trailing Id, and never doubles "Secret".
foreach ($case in @(
    @('GuardianEye:HealthSystems:Systems:first-clinic:ClientSecretId', 'HealthSystems:Systems:first-clinic:ClientSecret'),
    @('GuardianEye:Plaid:ClientSecretSecretId', 'Plaid:ClientSecret'),
    @('GuardianEye:Database:ConnectionStringSecretId', 'Database:ConnectionString')
)) {
    Assert-True ((Get-GatewayBwsExpectedName -Key $case[0]) -ceq $case[1]) "expected name for $($case[0])"
}

# A single match (with or without the prefix, any case) is saved without prompting; a longer name is not a match.
$secrets = New-TestSecrets
$secrets['GuardianEye:Plaid:TokenProjectId'] = 'synthetic-project'
$prompted.Clear(); $saved.Clear()
$null = Set-GatewayBwsIdentifiers -Secrets $secrets -Project $project -PromptForId $prompt -SaveUserSecret $save -ListSecrets {
    [pscustomobject]@{ id = 'synthetic-found-id'; key = 'guardianeye:plaid:clientsecret' }
    [pscustomobject]@{ id = 'synthetic-old-id'; key = 'Plaid:ClientSecretOld' }
    [pscustomobject]@{ id = 'synthetic-other-id'; key = 'NotPlaid:ClientSecret' }
}
Assert-True ($prompted.Count -eq 0) 'a single match needs no prompt'
Assert-True ($secrets['GuardianEye:Plaid:ClientSecretSecretId'] -eq 'synthetic-found-id') 'the matching secret ID is saved'

# All missing names are listed before the first prompt, and Enter finds a secret renamed since the last search.
$script:searches = 0
$renamed = {
    $script:searches++
    if ($script:searches -gt 1) {
        [pscustomobject]@{ id = 'synthetic-database-found'; key = 'Database:ConnectionString' }
        [pscustomobject]@{ id = 'synthetic-plaid-found'; key = 'Plaid:ClientSecret' }
    }
}
$script:answers = 0
$retry = {
    param($key, $purpose, $expectedName)
    $script:answers++
    if ($script:answers -eq 1) { return '' }
    return 'synthetic-project-id'
}
$secrets = @{ 'GuardianEye:Plaid:ClientId' = 'synthetic-plaid-client-id' }
$output = (Set-GatewayBwsIdentifiers -Secrets $secrets -Project $project -ListSecrets $renamed -PromptForId $retry -SaveUserSecret $save 6>&1 | Out-String -Width 500)
Assert-True ($output -match 'Database:ConnectionString - not found' -and $output -match 'Plaid:ClientSecret - not found') 'every missing name is listed'
Assert-True ($secrets['GuardianEye:Database:ConnectionStringSecretId'] -eq 'synthetic-database-found' -and $secrets['GuardianEye:Plaid:ClientSecretSecretId'] -eq 'synthetic-plaid-found') 'searching again saves renamed secrets'
Assert-True ($script:answers -eq 2 -and $secrets['GuardianEye:Plaid:TokenProjectId'] -eq 'synthetic-project-id') 'only the project ID is still prompted for'

# Several matches are named and none is chosen; a pasted ID overrides.
$secrets = @{}
$output = (Set-GatewayBwsIdentifiers -Secrets $secrets -Project $project -PromptForId { param($key, $purpose, $expectedName) 'synthetic-pasted-id' } -SaveUserSecret $save -ListSecrets {
    [pscustomobject]@{ id = 'synthetic-first'; key = 'Database:ConnectionString' }
    [pscustomobject]@{ id = 'synthetic-second'; key = 'GuardianEye:Database:ConnectionString' }
} 6>&1 | Out-String -Width 500)
Assert-True ($output -match "2 secrets match \('Database:ConnectionString', 'GuardianEye:Database:ConnectionString'\)") 'duplicate names are reported'
Assert-True ($secrets['GuardianEye:Database:ConnectionStringSecretId'] -eq 'synthetic-pasted-id') 'no duplicate is chosen automatically'

# A failed or unreadable listing never shows secret values.
function bws {
    Write-Output '[{"id":"synthetic-id","key":"Plaid:ClientSecret","value":"synthetic-sensitive-value"}]'
    $global:LASTEXITCODE = $script:BwsExitCode
}
$script:BwsExitCode = 0
$names = @(Get-BwsSecretNames)
Assert-True ($names.Count -eq 1 -and $names[0].id -eq 'synthetic-id' -and -not ($names[0].PSObject.Properties.Name -contains 'value')) 'listed secrets carry only id and name'
$script:BwsExitCode = 7
$failure = $null
try { $null = Get-BwsSecretNames } catch { $failure = $_.Exception.Message }
Assert-True ($failure -like '*exit code 7*' -and $failure -notmatch 'synthetic-sensitive-value') 'a failing bws call reports the exit code without values'
function bws { Write-Output 'not json synthetic-sensitive-value'; $global:LASTEXITCODE = 0 }
$failure = $null
try { $null = Get-BwsSecretNames } catch { $failure = $_.Exception.Message }
Assert-True ($failure -like '*valid JSON*' -and $failure -notmatch 'synthetic-sensitive-value') 'unreadable bws output is not repeated'
Remove-Item Function:\bws
$secrets = @{}
$output = (Set-GatewayBwsIdentifiers -Secrets $secrets -Project $project -ListSecrets { throw 'synthetic search failure' } -PromptForId { param($key, $purpose, $expectedName) 'synthetic-pasted-id' } -SaveUserSecret $save 3>&1 | Out-String -Width 500)
Assert-True ($output -match 'synthetic search failure' -and $secrets['GuardianEye:Database:ConnectionStringSecretId'] -eq 'synthetic-pasted-id') 'a failed search is explained and pasting still works'

Write-SailfoldHost 'Gateway secret prompt checks passed.'

# Use a fake dotnet command to cover successful and failed User Secrets reads and writes.
$script:FailUserSecretsList = $false
function dotnet {
    if ($args[1] -eq 'list') {
        if ($script:FailUserSecretsList) {
            Write-Output 'synthetic User Secrets read failure detail'
            Write-Output 'GuardianEye:Plaid:ClientSecret = synthetic-sensitive-value'
            $global:LASTEXITCODE = 23
        } else {
            Write-Output 'GuardianEye:Database:ConnectionStringSecretId = synthetic-database-id'
            $global:LASTEXITCODE = 0
        }
    } else {
        Write-Output 'synthetic User Secrets write failure detail'
        $global:LASTEXITCODE = 23
    }
}
$loadedSecrets = Read-GatewayUserSecrets -ProjectPath $project
Assert-True ($loadedSecrets['GuardianEye:Database:ConnectionStringSecretId'] -eq 'synthetic-database-id') 'successful User Secrets reads load key-value pairs'
$script:FailUserSecretsList = $true
$readFailure = $null
try { $null = Read-GatewayUserSecrets -ProjectPath $project }
catch { $readFailure = $_.Exception.Message }
Assert-True ($readFailure -like '*synthetic User Secrets read failure detail*') 'a User Secrets read failure preserves its diagnostic cause'
Assert-True ($readFailure -like '*verify the .NET SDK, Gateway project path, and User Secrets configuration*') 'a User Secrets read failure explains the next step'
Assert-True (-not ($readFailure -match 'synthetic-sensitive-value')) 'a User Secrets read failure redacts values from list output'

# Save failures preserve the cause while redacting the entered BWS ID.
$failureValue = 'synthetic-bws-id-must-not-be-printed'
$failure = $null
try {
    Set-GatewayBwsIdentifiers -Secrets @{} -Project $project -ListSecrets $nothingInBitwarden -PromptForId { param($key, $purpose) $failureValue }
} catch { $failure = $_.Exception.Message }
Remove-Item Function:\dotnet -ErrorAction SilentlyContinue
Assert-True ($failure -like '*synthetic User Secrets write failure detail*') 'a User Secrets save failure includes its actionable diagnostic cause'
Assert-True ($failure -like '*verify the Gateway project path and User Secrets configuration*') 'a User Secrets save failure explains the next step'
Assert-True (-not ($failure -match [regex]::Escape($failureValue))) 'a User Secrets save failure never prints the entered ID'
