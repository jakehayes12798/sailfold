. (Join-Path $PSScriptRoot 'sailfold-console.ps1')

# Keep this manifest aligned with the BWS identifiers read by Sailfold.Gateway
# and copied by install-gateway-service.ps1. Update it in the same change that
# adds, renames, or removes a Gateway BWS secret/project ID requirement.
$script:GatewayBwsIdentifierManifest = @{
    Database = 'Sailfold:Database:ConnectionStringSecretId'
    Documents = 'Sailfold:Documents:EncryptionKeySecretId'
    Web = 'Gateway:Web:ClientSecretSecretId'
    HealthSystems = @{
        ClientIdSecretId = 'Sailfold:HealthSystems:ClientIdSecretId'
        ClientSecretId = 'Sailfold:HealthSystems:ClientSecretId'
        TokenProjectId = 'Sailfold:HealthSystems:TokenProjectId'
        SystemClientIdSecretId = 'Sailfold:HealthSystems:Systems:<slug>:ClientIdSecretId'
        SystemClientSecretId = 'Sailfold:HealthSystems:Systems:<slug>:ClientSecretId'
    }
    Plaid = @{
        ClientIdSecretId = 'Sailfold:Plaid:ClientIdSecretId'
        ClientSecretSecretId = 'Sailfold:Plaid:ClientSecretSecretId'
        TokenProjectId = 'Sailfold:Plaid:TokenProjectId'
    }
}

function Assert-SmartHomeOriginsAreHttps {
    # The gateway and its migrator refuse to start while an approved Home Assistant address is http, so this runs before anything is stopped.
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Secrets)

    $configured = @(
        foreach ($key in $Secrets.Keys) { if ($key -like 'Sailfold:SmartHome:AllowedOrigins:*') { [pscustomobject]@{ Name = $key; Value = [string]$Secrets[$key] } } }
        Get-ChildItem Env:Sailfold__SmartHome__AllowedOrigins__* | ForEach-Object { [pscustomobject]@{ Name = "environment variable $($_.Name)"; Value = $_.Value } }
    )
    $plain = @($configured | Where-Object { $_.Value -match '^\s*http://' } | Sort-Object Name | ForEach-Object { "$($_.Name) = $($_.Value.Trim())" })
    if ($plain.Count -gt 0) {
        throw "Sailfold connects to Home Assistant only over https, but Sailfold:SmartHome:AllowedOrigins lists plain http: $($plain -join '; '). Serve the hub over https (docs/smart-home.md), set that address with 'dotnet user-secrets set' for Sailfold.Gateway (or in the environment variable), or remove the entry, then run this again. Nothing was stopped."
    }
}

function Get-ConfiguredHealthSystemSlugs {
    # Slugs <slug> of every Sailfold:HealthSystems:Systems:<slug>:FhirBase that has a value.
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Secrets)

    return @(
        $Secrets.Keys | ForEach-Object {
            if ($_ -match '^Sailfold:HealthSystems:Systems:(?<slug>[a-z0-9]+(?:-[a-z0-9]+)*):FhirBase$' -and -not [string]::IsNullOrWhiteSpace($Secrets[$_])) {
                $Matches.slug
            }
        } | Sort-Object -Unique
    )
}

function Get-HealthSystemLabel {
    # Show the configured display name and FHIR host in secret prompts.
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][hashtable]$Secrets,
        [Parameter(Mandatory)][string]$Slug
    )

    $name = [string]$Secrets["Sailfold:HealthSystems:Systems:${Slug}:Name"]
    $fhirBase = [string]$Secrets["Sailfold:HealthSystems:Systems:${Slug}:FhirBase"]
    $uri = $null
    $hostName = ''
    if ([Uri]::TryCreate($fhirBase, [UriKind]::Absolute, [ref]$uri)) { $hostName = $uri.Host }

    if (-not $name.Trim()) { throw "Missing display name for health system '$Slug'. Set its Name in Gateway User Secrets before publishing." }
    if ($hostName) { return "$($name.Trim()) ($hostName)" }
    return $name.Trim()
}

function Test-GatewayHealthSystemsConfigured {
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Secrets)

    $systemSlugs = @(Get-ConfiguredHealthSystemSlugs -Secrets $Secrets)
    return $systemSlugs.Count -gt 0 -and
        $Secrets.ContainsKey('Sailfold:HealthSystems:RedirectUri') -and
        $Secrets['Sailfold:HealthSystems:RedirectUri'] -match '^https://'
}

function Get-GatewayBwsIdentifierRequirements {
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Secrets)

    $requirements = [System.Collections.Generic.List[object]]::new()
    $add = {
        param([string]$Key, [string]$Purpose)
        if (-not ($requirements.Key -contains $Key)) {
            $requirements.Add([pscustomobject]@{ Key = $Key; Purpose = $Purpose })
        }
    }

    & $add $script:GatewayBwsIdentifierManifest.Database 'database connection secret'

    # Document encryption is enabled by its key reference and can be reprompted when configured.
    if (-not [string]::IsNullOrWhiteSpace($Secrets[$script:GatewayBwsIdentifierManifest.Documents])) {
        & $add $script:GatewayBwsIdentifierManifest.Documents 'document encryption key reference'
    }
    # Web sign-in is configured by its Auth0 client id; prompt for the matching secret reference.
    if (-not [string]::IsNullOrWhiteSpace($Secrets['Gateway:Web:ClientId']) -or
        -not [string]::IsNullOrWhiteSpace($Secrets[$script:GatewayBwsIdentifierManifest.Web])) {
        & $add $script:GatewayBwsIdentifierManifest.Web 'web app client secret'
    }
    # Plaid is configured when any of its direct client ID or required BWS references is present.
    # Prompt for the complete set so a partial setup cannot reach the installer.
    $plaidConfigured = @(
        'Sailfold:Plaid:ClientId',
        $script:GatewayBwsIdentifierManifest.Plaid.ClientIdSecretId,
        $script:GatewayBwsIdentifierManifest.Plaid.ClientSecretSecretId,
        $script:GatewayBwsIdentifierManifest.Plaid.TokenProjectId
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($Secrets[$_]) }
    if ($plaidConfigured) {
        # Keep already-configured legacy BWS client-ID references eligible for force-all updates.
        if (-not [string]::IsNullOrWhiteSpace($Secrets[$script:GatewayBwsIdentifierManifest.Plaid.ClientIdSecretId])) {
            & $add $script:GatewayBwsIdentifierManifest.Plaid.ClientIdSecretId 'Plaid client ID reference'
        }
        & $add $script:GatewayBwsIdentifierManifest.Plaid.ClientSecretSecretId 'Plaid client secret'
        & $add $script:GatewayBwsIdentifierManifest.Plaid.TokenProjectId 'Plaid token project'
    }

    # A configured chat connection has a callback and at least one FHIR system.
    # Public clients may use a direct client ID and do not need a client secret.
    $systemSlugs = @(Get-ConfiguredHealthSystemSlugs -Secrets $Secrets)
    $healthSystemsConfigured = Test-GatewayHealthSystemsConfigured -Secrets $Secrets
    if ($healthSystemsConfigured) {
        & $add $script:GatewayBwsIdentifierManifest.HealthSystems.TokenProjectId 'Health portal refresh-token project'

        $defaultClientIdSecretIdKey = $script:GatewayBwsIdentifierManifest.HealthSystems.ClientIdSecretId
        if (-not [string]::IsNullOrWhiteSpace($Secrets[$defaultClientIdSecretIdKey])) {
            & $add $defaultClientIdSecretIdKey 'Health portal default client ID reference'
        }

        $defaultClientSecretIdKey = $script:GatewayBwsIdentifierManifest.HealthSystems.ClientSecretId
        $defaultClientSecretConfigured = -not [string]::IsNullOrWhiteSpace($Secrets[$defaultClientSecretIdKey])
        foreach ($slug in $systemSlugs) {
            $prefix = "Sailfold:HealthSystems:Systems:${slug}:"
            $systemLabel = Get-HealthSystemLabel -Secrets $Secrets -Slug $slug
            $systemClientIdSecretIdKey = $script:GatewayBwsIdentifierManifest.HealthSystems.SystemClientIdSecretId -replace '<slug>', [string]$slug
            if (-not [string]::IsNullOrWhiteSpace($Secrets[$systemClientIdSecretIdKey])) {
                & $add $systemClientIdSecretIdKey "Health portal client ID reference for $systemLabel"
            }

            $systemClientSecretIdKey = $script:GatewayBwsIdentifierManifest.HealthSystems.SystemClientSecretId -replace '<slug>', [string]$slug
            $publicClient = [string]::Equals([string]$Secrets["${prefix}PublicClient"], 'true', [StringComparison]::OrdinalIgnoreCase)
            if (-not $publicClient) {
                if (-not [string]::IsNullOrWhiteSpace($Secrets[$systemClientSecretIdKey])) {
                    & $add $systemClientSecretIdKey "Health portal client secret for $systemLabel"
                } elseif ($defaultClientSecretConfigured) {
                    & $add $defaultClientSecretIdKey 'Health portal default client secret'
                } else {
                    & $add $systemClientSecretIdKey "Health portal client secret for $systemLabel"
                }
            }
        }
    }
    return $requirements.ToArray()
}

function Read-GatewayBwsIdentifier {
    # With -ExpectedName, a blank answer means "search Bitwarden again"; without it, a blank answer cancels.
    # Returns $null to cancel.
    param([string]$Key, [string]$Purpose, [string]$ExpectedName)
    $message = if ($ExpectedName) {
        "Paste the ID for $ExpectedName ($Purpose), or rename it in Bitwarden and press Enter to search again (input hidden; Ctrl+C cancels)"
    } else {
        "BWS Secret or Project ID for $Purpose [$Key] (input hidden; blank cancels)"
    }
    $secureValue = Read-Host (Add-SailfoldSourceTag $message) -AsSecureString
    if ($null -eq $secureValue) { return $null }
    if ($secureValue.Length -eq 0) {
        $secureValue.Dispose()
        # Redirected input can only ever answer blank, so searching again would loop forever.
        if ([Console]::IsInputRedirected) { return $null }
        return ''
    }

    $pointer = [IntPtr]::Zero
    try {
        $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secureValue)
        return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
    } finally {
        if ($pointer -ne [IntPtr]::Zero) { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
        $secureValue.Dispose()
    }
}

function Get-GatewayBwsExpectedName {
    # The Bitwarden name to search for: the settings key without "Sailfold:" and the trailing "Id",
    # with a doubled "SecretSecret" collapsed to "Secret". The database secret keeps the name the setup
    # scripts have always told households to create.
    param([Parameter(Mandatory)][string]$Key)
    if ($Key -eq $script:GatewayBwsIdentifierManifest.Database) { return 'Database:ConnectionString' }
    return (($Key -replace '^Sailfold:', '') -replace 'Id$', '') -replace 'SecretSecret$', 'Secret'
}

function Get-BwsSecretNames {
    # Returns the id and name of every secret the token can read. "bws secret list" also returns every
    # value, so nothing from its standard output may reach a message, a log or the returned objects.
    $ErrorActionPreference = 'Continue'
    if (-not (Get-Command bws -ErrorAction SilentlyContinue)) { throw 'The bws CLI was not found on PATH. Install it or add it to PATH.' }
    $output = @(& bws secret list --output json --color no 2>&1)
    $exitCode = $LASTEXITCODE
    $errorText = [string]::Join(' ', [string[]]@($output | Where-Object { $_ -is [System.Management.Automation.ErrorRecord] }))
    if ($exitCode -ne 0) {
        if ([string]::IsNullOrWhiteSpace($errorText)) { $errorText = 'bws returned no diagnostic output.' }
        throw "bws secret list failed (exit code $exitCode): $errorText Check that BWS_ACCESS_TOKEN holds a valid token."
    }
    $json = [string]::Join("`n", [string[]]@($output | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] }))
    try { $secrets = $json | ConvertFrom-Json -ErrorAction Stop }
    catch { throw 'bws secret list did not return valid JSON. The output is not shown because it holds secret values. Run "bws --version" and check the CLI.' }
    return @($secrets | ForEach-Object { [pscustomobject]@{ id = [string]$_.id; key = [string]$_.key } })
}

function Save-GatewayUserSecret {
    param(
        [Parameter(Mandatory)][string]$Key,
        [Parameter(Mandatory)][string]$Value,
        [Parameter(Mandatory)][string]$ProjectPath
    )

    $saveOutput = @(& dotnet user-secrets set $Key $Value --project $ProjectPath 2>&1)
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        $diagnostic = [string]::Join(" ", [string[]]$saveOutput)
        if ([string]::IsNullOrWhiteSpace($diagnostic)) { $diagnostic = "dotnet returned no diagnostic output." }
        $diagnostic = $diagnostic.Replace($Value, "<redacted secret value>")
        throw "dotnet user-secrets set failed for '$Key' (exit code $exitCode): $diagnostic The secret value was not printed. Next: verify the Gateway project path and User Secrets configuration, then retry the command."
    }
}

function Save-GatewayBwsIdentifier {
    param(
        [Parameter(Mandatory)][string]$Key,
        [Parameter(Mandatory)][string]$Value,
        [Parameter(Mandatory)][string]$ProjectPath
    )

    Save-GatewayUserSecret -Key $Key -Value $Value -ProjectPath $ProjectPath
}

function Save-GatewayBwsRequirement {
    # Saves one ID to User Secrets and to the in-memory settings used by the release.
    param(
        [Parameter(Mandatory)][hashtable]$Secrets,
        [Parameter(Mandatory)][string]$Key,
        [Parameter(Mandatory)][string]$Value,
        [Parameter(Mandatory)][string]$Project,
        [scriptblock]$SaveUserSecret
    )

    $normalizedValue = $Value.Trim()
    try {
        if ($SaveUserSecret) { & $SaveUserSecret $Key $normalizedValue $Project }
        else { Save-GatewayBwsIdentifier -Key $Key -Value $normalizedValue -ProjectPath $Project }
    }
    catch {
        $cause = $_.Exception.Message
        if ([string]::IsNullOrWhiteSpace($cause)) { $cause = 'dotnet user-secrets returned no diagnostic detail.' }
        $cause = $cause.Replace($normalizedValue, '<redacted BWS ID>')
        throw "Could not save '$Key' to Gateway User Secrets. Cause: $cause Next: verify the Gateway project path and User Secrets configuration, then rerun scripts/republish-all.ps1. The BWS ID was not printed."
    }
    $Secrets[$Key] = $normalizedValue
    Write-SailfoldHost "  Set $Key in Gateway User Secrets."
}

function Find-GatewayBwsSecrets {
    # Searches Bitwarden once, saves every requirement with exactly one match, reports the rest together
    # and returns them. A failed search is reported and leaves every requirement unresolved.
    param(
        [Parameter(Mandatory)][object[]]$Requirements,
        [Parameter(Mandatory)][hashtable]$Secrets,
        [Parameter(Mandatory)][string]$Project,
        [Parameter(Mandatory)][scriptblock]$ListSecrets,
        [scriptblock]$SaveUserSecret
    )

    try { $available = @(& $ListSecrets) }
    catch {
        Write-SailfoldWarning "Could not search Bitwarden by name: $($_.Exception.Message) Fix it and press Enter to search again, or paste the IDs."
        return $Requirements
    }

    $unresolved = [System.Collections.Generic.List[object]]::new()
    $report = [System.Collections.Generic.List[string]]::new()
    foreach ($requirement in $Requirements) {
        $expected = Get-GatewayBwsExpectedName -Key $requirement.Key
        $found = @($available | Where-Object {
            [string]::Equals($_.key, $expected, [StringComparison]::OrdinalIgnoreCase) -or
            ([string]$_.key).EndsWith(":$expected", [StringComparison]::OrdinalIgnoreCase)
        })
        if ($found.Count -eq 1) {
            Write-SailfoldHost "  Found '$($found[0].key)' in Bitwarden."
            Save-GatewayBwsRequirement -Secrets $Secrets -Key $requirement.Key -Value $found[0].id -Project $Project -SaveUserSecret $SaveUserSecret
            continue
        }
        $unresolved.Add($requirement)
        if ($found.Count -eq 0) { $report.Add("  $expected - not found") }
        else {
            $names = ($found | ForEach-Object { "'$($_.key)'" }) -join ', '
            $report.Add("  $expected - $($found.Count) secrets match ($names); rename so only one does, or paste the ID")
        }
    }
    if ($report.Count -gt 0) {
        Write-SailfoldHost "Couldn't find exactly one Bitwarden secret ending in each of these names:"
        foreach ($line in $report) { Write-SailfoldHost $line }
    }
    return $unresolved.ToArray()
}

function Set-GatewayBwsIdentifiers {
    # Fills in missing IDs: secrets are searched for by name first, then anything left is prompted for.
    # -RepromptAll skips the search and prompts for every applicable ID.
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][hashtable]$Secrets,
        [Parameter(Mandatory)][string]$Project,
        [switch]$RepromptAll,
        [scriptblock]$PromptForId = { param($key, $purpose, $expectedName) Read-GatewayBwsIdentifier -Key $key -Purpose $purpose -ExpectedName $expectedName },
        [scriptblock]$ListSecrets = { Get-BwsSecretNames },
        [scriptblock]$SaveUserSecret
    )

    $pending = @(Get-GatewayBwsIdentifierRequirements -Secrets $Secrets | Where-Object {
        $RepromptAll -or [string]::IsNullOrWhiteSpace($Secrets[$_.Key])
    })

    # Project IDs cannot be found by secret name, so they are always prompted for.
    $searchable = @()
    if (-not $RepromptAll) { $searchable = @($pending | Where-Object { $_.Key -match 'SecretId$' }) }
    $others = @($pending | Where-Object { $searchable.Key -notcontains $_.Key })

    if ($searchable.Count -gt 0) {
        $searchArgs = @{ Secrets = $Secrets; Project = $Project; ListSecrets = $ListSecrets; SaveUserSecret = $SaveUserSecret }
        $searchable = @(Find-GatewayBwsSecrets -Requirements $searchable @searchArgs)
    }

    $queue = @($searchable) + @($others)
    while ($queue.Count -gt 0) {
        $requirement = $queue[0]
        $expected = ''
        if ($searchable.Key -contains $requirement.Key) { $expected = Get-GatewayBwsExpectedName -Key $requirement.Key }

        try { $value = & $PromptForId $requirement.Key $requirement.Purpose $expected }
        catch {
            throw "Prompt cancelled for '$($requirement.Key)'. No services were stopped and no migrations were run. Rerun scripts/republish-all.ps1 and provide the BWS ID when prompted."
        }
        if ([string]::IsNullOrWhiteSpace([string]$value)) {
            if ($expected -and $null -ne $value) {
                $searchable = @(Find-GatewayBwsSecrets -Requirements $searchable @searchArgs)
                $queue = @($searchable) + @($others)
                continue
            }
            throw "No BWS ID was provided for '$($requirement.Key)'. No services were stopped and no migrations were run. Rerun scripts/republish-all.ps1 and provide that secret or project ID."
        }

        Save-GatewayBwsRequirement -Secrets $Secrets -Key $requirement.Key -Value ([string]$value) -Project $Project -SaveUserSecret $SaveUserSecret
        $searchable = @($searchable | Where-Object Key -ne $requirement.Key)
        $others = @($others | Where-Object Key -ne $requirement.Key)
        $queue = @($searchable) + @($others)
    }
}

function Read-GatewayUserSecrets {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$ProjectPath)

    . (Join-Path $PSScriptRoot 'user-secrets.ps1')
    return , (Read-SailfoldUserSecrets -Project $ProjectPath -NextStep 'verify the .NET SDK, Gateway project path, and User Secrets configuration, then rerun scripts/republish-all.ps1.')
}
