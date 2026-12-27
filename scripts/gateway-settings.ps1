# Builds what the installed gateway service runs with: the settings object and the database role SQL. Dot-sourced by
# install-gateway-service.ps1 (Windows) and linux/install-gateway-service.ps1 (systemd), so both hosts copy the same User Secrets and apply
# the same token rules. Needs gateway-bws-token.ps1 and host-bws-token.ps1 dot-sourced first. Nothing here prints a secret.

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')

# Which User Secrets the service receives. The health system keys let the gateway finish a sign-in started from chat (ADR-0014): ids and addresses only, never a secret's value.
$script:GatewayHealthSystemKeys = 'GuardianEye:HealthSystems:ClientId', 'GuardianEye:HealthSystems:ClientIdSecretId', 'GuardianEye:HealthSystems:ClientSecretId', 'GuardianEye:HealthSystems:RedirectUri', 'GuardianEye:HealthSystems:TokenProjectId'

function Test-GatewaySettingCopied([string]$key) {
    $key -like 'Gateway:*' -or $key -in 'GuardianEye:Documents:Root', 'GuardianEye:Documents:EncryptionKeySecretId', 'GuardianEye:Attachments:Root', 'GuardianEye:HouseholdName', 'GuardianEye:Logging:MinimumLevel', 'GuardianEye:Logging:FilePath' -or
        $key -in $script:GatewayHealthSystemKeys -or $key -like 'GuardianEye:HealthSystems:Systems:*' -or
        $key -like 'GuardianEye:Google:*' -or $key -like 'GuardianEye:WebPush:*' -or $key -like 'GuardianEye:Plaid:*' -or $key -like 'GuardianEye:SmartHome:*' -or $key -like 'GuardianEye:Oracle:*' -or $key -like 'GuardianEye:LocalChat:*' -or
        $key -in 'GuardianEye:HostedPetAsk:Endpoint', 'GuardianEye:HostedPetAsk:Model', 'GuardianEye:HostedPetAsk:ApiKeySecretId'
}

# Adds a:b:c keys to a nested object (list indexes become "0", "1", ...).
function Set-GatewayNestedSetting($root, [string]$path, $value) {
    $parts = $path -split ':'
    $node = $root
    for ($i = 0; $i -lt $parts.Count - 1; $i++) {
        if (-not $node.Contains($parts[$i])) { $node[$parts[$i]] = [ordered]@{} }
        $node = $node[$parts[$i]]
    }
    $node[$parts[-1]] = $value
}

function Read-GatewayUserSecrets {
    # The Gateway project's User Secrets as a hashtable.
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Dotnet, [Parameter(Mandatory)][string]$Project)

    $secrets = @{}
    foreach ($line in (& $Dotnet user-secrets list --project $Project)) {
        if ($line -match '^(?<k>.+?) = (?<v>.*)$') { $secrets[$Matches.k] = $Matches.v }
    }
    if ($secrets.Count -eq 0) { throw 'No User Secrets found. Run this as the same user that set them (not a different admin account or root).' }

    if ($secrets.Keys | Where-Object { $_ -like 'GuardianEye:Epic:*' }) {
        throw 'Gateway User Secrets still contain positional portal settings. Run scripts/convert-health-system-secrets.ps1 before installing.'
    }
    return $secrets
}

function Get-GatewayAdminConnection {
    # Reads the shared database connection string with the HOST's token and returns Host, Port, Database, Username and Password.
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Secrets, [Parameter(Mandatory)][string]$Dotnet, [Parameter(Mandatory)][string]$RepoRoot)

    $connectionStringSecretId = $Secrets['GuardianEye:Database:ConnectionStringSecretId']
    if (-not $connectionStringSecretId) { $connectionStringSecretId = $env:GuardianEye__Database__ConnectionStringSecretId }
    if (-not $connectionStringSecretId) {
        $petsProject = Join-Path $RepoRoot 'Sailfold.Lens.Pets'
        foreach ($line in (& $Dotnet user-secrets list --project $petsProject)) {
            if ($line -match '^GuardianEye:Database:ConnectionStringSecretId = (?<v>.*)$') { $connectionStringSecretId = $Matches.v; break }
        }
    }
    if (-not $connectionStringSecretId) { throw "No database secret id: set the GuardianEye__Database__ConnectionStringSecretId environment variable (or GuardianEye:Database:ConnectionStringSecretId in the Gateway or Pets Lens User Secrets)." }
    if (-not (Get-Command bws -ErrorAction SilentlyContinue)) { throw 'bws was not found on PATH.' }
    # The host's own token (not the gateway's) reads the database connection secret, which is deliberately kept OUTSIDE the gateway project: the running gateway never reads it.
    if (-not $env:BWS_ACCESS_TOKEN) { [void](Import-HostBwsToken) }
    if (-not $env:BWS_ACCESS_TOKEN) { throw 'The host token is needed to read the database connection secret, and BWS_ACCESS_TOKEN is not set in this session (on Windows, nor saved with Save-HostBwsToken). Set it from your password manager, then run the installer again. It is used only to read that one secret and is not written to the gateway settings.' }
    $bwsOutput = & bws secret get $connectionStringSecretId 2>$null | Out-String
    if ($LASTEXITCODE -ne 0) { throw "Could not retrieve database secret '$connectionStringSecretId' from Bitwarden Secrets Manager." }
    try { $adminConn = ($bwsOutput | ConvertFrom-Json).value } catch { throw 'Bitwarden returned an unreadable database secret response.' }
    if (-not $adminConn) { throw "Bitwarden secret '$connectionStringSecretId' has no value." }
    $conn = @{}
    foreach ($part in ($adminConn -split ';')) { if ($part -match '^\s*(?<k>[^=]+?)\s*=\s*(?<v>.*)$') { $conn[$Matches.k.ToLower()] = $Matches.v } }
    $result = [pscustomobject]@{
        Host     = if ($conn['host']) { $conn['host'] } else { 'localhost' }
        Port     = if ($conn['port']) { $conn['port'] } else { '5432' }
        Database = $conn['database']
        Username = $conn['username']
        Password = $conn['password']
    }
    if (-not $result.Database -or -not $result.Username -or -not $result.Password) { throw 'The connection string needs Database, Username and Password.' }
    return $result
}

function New-GatewayServiceSettings {
    # Returns Settings (the object written to gateway.settings.json), Password (the gateway role's new password), DocumentRoot,
    # AttachmentRoot, HealthSystemsOn and GatewayToken.
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][hashtable]$Secrets,
        [Parameter(Mandatory)]$Connection,
        [Parameter(Mandatory)][string]$DbRole,
        [Parameter(Mandatory)][string]$LogDir,
        [Parameter(Mandatory)][string]$DocumentRoot,
        [switch]$DocumentRootGiven,
        [Parameter(Mandatory)][string]$AttachmentRoot,
        [switch]$AttachmentRootGiven,
        [securestring]$GatewayBwsAccessToken,
        [switch]$UseHostBwsToken
    )

    foreach ($required in 'Gateway:Authority', 'Gateway:Audience', 'Gateway:PublicUrl', 'Gateway:Users:0:Subject') {
        if (-not $Secrets.ContainsKey($required)) { throw "Missing required secret '$required'." }
    }
    if ($Secrets.ContainsKey('Gateway:DevSigningKey')) { Write-SailfoldWarning 'Gateway:DevSigningKey is set in User Secrets; it is NOT copied to the service.' }
    if ($Secrets['Gateway:PublicUrl'] -notmatch '^https://') { throw 'Gateway:PublicUrl must be an https:// URL.' }

    $pwBytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create(); $rng.GetBytes($pwBytes); $rng.Dispose()
    $newPassword = -join ($pwBytes | ForEach-Object { '{0:x2}' -f $_ })
    $settings = [ordered]@{}
    foreach ($key in ($Secrets.Keys | Sort-Object)) {
        if ($key -eq 'Gateway:DevSigningKey') { continue }
        # The Secrets Manager token comes only from the resolver below, never from User Secrets: a token copied here could be the host's broad one.
        if ($key -like '*:BwsAccessToken' -or $key -like 'GuardianEye:Secrets:*') {
            Write-SailfoldWarning "User Secrets key '$key' holds a Secrets Manager token. It is NOT copied to the service; the gateway's token comes from -GatewayBwsAccessToken. Remove it with: dotnet user-secrets remove '$key' --project Sailfold.Gateway"
            continue
        }
        if (Test-GatewaySettingCopied $key) { Set-GatewayNestedSetting $settings $key $Secrets[$key] }
    }
    $documentsOn = -not [string]::IsNullOrWhiteSpace($Secrets['GuardianEye:Documents:EncryptionKeySecretId'])
    $hasHealthDefaultClient = $Secrets.ContainsKey('GuardianEye:HealthSystems:ClientId') -or $Secrets.ContainsKey('GuardianEye:HealthSystems:ClientIdSecretId')
    . (Join-Path $PSScriptRoot 'gateway-secret-prompts.ps1')
    $hasSystemClient = @(Get-ConfiguredHealthSystemSlugs -Secrets $Secrets | Where-Object {
        $Secrets["GuardianEye:HealthSystems:Systems:$($_):ClientId"] -or
            $Secrets["GuardianEye:HealthSystems:Systems:$($_):ClientIdSecretId"]
    }).Count -gt 0
    $healthSystemsOn = (Test-GatewayHealthSystemsConfigured -Secrets $Secrets) -and
        ($hasHealthDefaultClient -or $hasSystemClient) -and $Secrets.ContainsKey('GuardianEye:HealthSystems:TokenProjectId')
    $hasPlaidClient = $Secrets.ContainsKey('GuardianEye:Plaid:ClientId') -or $Secrets.ContainsKey('GuardianEye:Plaid:ClientIdSecretId')
    $plaidOn = $hasPlaidClient -and $Secrets.ContainsKey('GuardianEye:Plaid:ClientSecretSecretId') -and $Secrets.ContainsKey('GuardianEye:Plaid:TokenProjectId')
    # The gateway reads Secrets Manager through the bws CLI, which needs a machine-account token. A service has no user profile, so the token goes into the
    # same locked-down settings file (the service and host administrators only) and the gateway hands it to bws. It is the GATEWAY'S OWN token for a
    # machine account limited to the gateway project (docs/adr/0004-secrets-stay-on-the-host.md); the resolver refuses to fall back to the host's broad token.
    $googleOn = -not [string]::IsNullOrWhiteSpace($Secrets['GuardianEye:Google:TokenProjectId'])
    $hostedPetAskOn = -not [string]::IsNullOrWhiteSpace($Secrets['GuardianEye:HostedPetAsk:ApiKeySecretId'])
    $smartHomeOn = @($Secrets.Keys | Where-Object { $_ -like 'GuardianEye:SmartHome:AllowedOrigins:*' }).Count -gt 0
    $webSignInOn = -not [string]::IsNullOrWhiteSpace($Secrets['Gateway:Web:ClientSecretSecretId'])
    $webPushOn = -not [string]::IsNullOrWhiteSpace($Secrets['GuardianEye:WebPush:VapidKeySecretId'])
    $gatewayToken = Resolve-GatewayBwsAccessToken -ParameterToken $GatewayBwsAccessToken -EnvironmentToken $env:GUARDIANEYE_GATEWAY_BWS_ACCESS_TOKEN `
        -HostToken $env:BWS_ACCESS_TOKEN -UseHostToken:$UseHostBwsToken -Required ($documentsOn -or $plaidOn -or $healthSystemsOn -or $googleOn -or $hostedPetAskOn -or $smartHomeOn -or $webSignInOn -or $webPushOn)
    if ($gatewayToken.Token) { Set-GatewayNestedSetting $settings $script:GatewayBwsTokenSettingsKey $gatewayToken.Token }
    if ($gatewayToken.Source -eq 'host') {
        Write-SailfoldWarning 'The gateway will run on the HOST''s broad Secrets Manager token (-UseHostBwsToken). A compromise of the gateway process could read every secret that token reaches. Create the gateway machine account and re-run with -GatewayBwsAccessToken (docs/operations.md, ''Gateway secrets access'').'
    }
    Assert-NoHostTokenInSettings -Settings $settings -HostToken $env:BWS_ACCESS_TOKEN -AllowHostToken:($gatewayToken.Source -eq 'host')
    if (($healthSystemsOn -or $plaidOn -or $googleOn -or $hostedPetAskOn -or $smartHomeOn -or $webSignInOn -or $webPushOn) -and -not (Get-Command bws -ErrorAction SilentlyContinue)) { Write-SailfoldWarning 'bws is not on PATH. The service needs it on the machine PATH (not only your user PATH).' }
    Set-GatewayNestedSetting $settings 'GuardianEye:Database:ConnectionString' "Host=$($Connection.Host);Port=$($Connection.Port);Database=$($Connection.Database);Username=$DbRole;Password=$newPassword"
    $docRoot = if ($DocumentRootGiven) { $DocumentRoot } elseif ($Secrets['GuardianEye:Documents:Root']) { $Secrets['GuardianEye:Documents:Root'] } else { $DocumentRoot }
    Set-GatewayNestedSetting $settings 'GuardianEye:Documents:Root' $docRoot
    # The parameter wins over the User Secret, which wins over the default, as for the document folder.
    $media = if (-not $AttachmentRootGiven -and $Secrets['GuardianEye:Attachments:Root']) { $Secrets['GuardianEye:Attachments:Root'] } else { $AttachmentRoot }
    $media = $media.TrimEnd('/')
    Set-GatewayNestedSetting $settings 'GuardianEye:Attachments:Root' $media
    Set-GatewayNestedSetting $settings 'GuardianEye:Logging:FilePath' (Join-Path $LogDir 'guardianeye-gateway.log')

    return [pscustomobject]@{ Settings = $settings; Password = $newPassword; DocumentRoot = $docRoot; AttachmentRoot = $media; HealthSystemsOn = $healthSystemsOn; GatewayToken = $gatewayToken }
}

function Write-GatewaySettingsPreview {
    # What -DryRun shows: the keys that would be written, with values hidden unless harmless.
    [CmdletBinding()]
    param([Parameter(Mandatory)][hashtable]$Secrets, [Parameter(Mandatory)]$Built, [Parameter(Mandatory)]$Connection, [Parameter(Mandatory)][string]$DbRole)

    Write-SailfoldHost '==> DRY RUN: settings that would be written (values hidden unless harmless)' -ForegroundColor Cyan
    $show = @('Gateway:Authority', 'Gateway:Audience', 'Gateway:PublicUrl', 'Gateway:ListenUrl')
    foreach ($key in ($Secrets.Keys | Sort-Object)) {
        if ($key -eq 'Gateway:DevSigningKey') { Write-SailfoldHost "  (skipped) $key"; continue }
        if (Test-GatewaySettingCopied $key) {
            $v = if ($key -in $show -or $key -like 'Gateway:Users:*:Name' -or $key -like 'Gateway:Users:*:Access') { $Secrets[$key] } else { '(set)' }
            Write-SailfoldHost "  $key = $v"
        }
    }
    $token = $Built.GatewayToken
    Write-SailfoldHost ("  $($script:GatewayBwsTokenSettingsKey) = " + $(if ($token.Token) { "(gateway token from $($token.Source); not the host token unless 'host')" } else { '(not needed: no document encryption, Plaid, health portal or hosted pet Ask configured)' }))
    Write-SailfoldHost "  GuardianEye:Database:ConnectionString = Host=$($Connection.Host);Port=$($Connection.Port);Database=$($Connection.Database);Username=$DbRole;Password=(new random)"
    $json = $Built.Settings | ConvertTo-Json -Depth 10
    Write-SailfoldHost "JSON shape OK ($($json.Length) characters). Nothing was changed."
}

function Get-GatewayRoleSql {
    # scripts/sql/gateway-role.sql with the role, password and database filled in.
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Role, [Parameter(Mandatory)][string]$Password, [Parameter(Mandatory)][string]$Database)

    (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'sql/gateway-role.sql') -Raw).Replace('__ROLE__', $Role).Replace('__PASSWORD__', $Password).Replace('__DB__', $Database)
}
