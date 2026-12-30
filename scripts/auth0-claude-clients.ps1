<#
.SYNOPSIS
  Checks the Auth0 tenant for the Claude connector's client registrations and, only when told exactly which, deletes stale ones.

.DESCRIPTION
  Claude's "Register automatically" option creates a new Auth0 application (Dynamic Client Registration) each time a connector
  is added or retried. A free tenant allows 10 applications, so retries can fill it and sign-in then fails with a generic error.
  Open registration also lets an unknown party register an application. docs/configuration.md, 'Close open connector registration', closes it.

  This script:
    1. Reads the tenant's public OAuth metadata and reports whether it advertises Client ID Metadata Document (CIMD) support
       and Dynamic Client Registration. This needs no credential and changes nothing.
    2. With a Management API credential, lists the tenant's applications, how many slots are used, and which look like Claude
       registrations (named "Claude", not first-party and not imported from a Client ID Metadata Document). Nothing is changed.
    3. With -Prune <client ids>, deletes only those applications, and only if each is in the Claude list above. Each delete asks
       for confirmation (use -Confirm:$false to skip the prompt) and -WhatIf previews. Preserve any client still in use: Auth0 does not
       say which phone or app a registration belongs to, so a deleted one means that device removes and re-adds its connector.
    4. With -CheckRegistrationRefused, tries to register a throwaway application, as an unknown client would, and fails unless the
       tenant refuses. If registration is still open this creates an application: the error names its client id so you can
       delete it. -WhatIf previews.

  The Management API credential is never printed. Give it one of three ways:
    - $env:AUTH0_MANAGEMENT_TOKEN                      a short-lived Management API access token
    - -TokenSecretId <bws id>                          a Bitwarden Secrets Manager secret that holds such a token
    - -ClientIdSecretId and -ClientSecretSecretId      Bitwarden secrets holding a machine-to-machine application's id and secret
                                                       (authorized for the Management API with read:clients and delete:clients)
  Reading from Bitwarden needs BWS_ACCESS_TOKEN and the bws CLI, as for the other scripts.

.PARAMETER Domain  The tenant domain, such as your-tenant.us.auth0.com. Defaults to $env:SAILFOLD_AUTH0_DOMAIN.
.PARAMETER Prune   Client ids to delete. Each must appear in the Claude list.
.PARAMETER Limit   The tenant's application limit (10 on the free plan).
.PARAMETER CheckRegistrationRefused  Verify that the tenant refuses Dynamic Client Registration. Needs no credential.
.PARAMETER RegistrationResponseJsonPath  Judge a saved {"status":403,"body":"...","issuer":"https://<domain>/"} response instead of calling the tenant (for testing).
.PARAMETER MetadataJsonPath  Report on a saved copy of the tenant's public metadata instead of fetching it (for testing).
.PARAMETER ClientsJsonPath  Read the application list from a JSON file instead of the API (for testing the selection logic).
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [string]$Domain = $env:SAILFOLD_AUTH0_DOMAIN,
    [string]$TokenSecretId,
    [string]$ClientIdSecretId,
    [string]$ClientSecretSecretId,
    [string[]]$Prune = @(),
    [int]$Limit = 10,
    [string]$ClientsJsonPath,
    [string]$MetadataJsonPath,
    [switch]$CheckRegistrationRefused,
    [string]$RegistrationResponseJsonPath
)

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')
. (Join-Path $PSScriptRoot 'sailfold-secret-helpers.ps1')
$ErrorActionPreference = 'Stop'

function Get-VaultValue([string]$id) {
    if (-not (Get-Command bws -ErrorAction SilentlyContinue)) { throw 'bws was not found on PATH. Install the Bitwarden Secrets Manager CLI, add it to PATH and run this script again.' }
    if (-not $env:BWS_ACCESS_TOKEN) { throw 'BWS_ACCESS_TOKEN is not set in this session. Set it from your password manager and run this script again.' }
    $read = Invoke-SailfoldVaultRead $id
    if ($read.ExitCode -ne 0) { throw "Could not read Bitwarden secret '$id' (bws exit $($read.ExitCode)): $($read.Errors) Check that BWS_ACCESS_TOKEN is current and can read this secret, then run this script again." }
    $value = ($read.Response | ConvertFrom-Json).value
    if (-not $value) { throw "Bitwarden secret '$id' has no value. Set its value in Secrets Manager, then run this script again." }
    return [string]$value
}

# A stale Claude registration is a non-first-party application named "Claude". First-party applications are never selected, and
# neither is the imported stable identity: it is also named "Claude", but carries a metadata URL as its external client id.
function Select-ClaudeClients($clients) {
    @($clients | Where-Object {
        $_.name -eq 'Claude' -and $_.is_first_party -eq $false -and
        $_.external_metadata_type -ne 'cimd' -and "$($_.external_client_id)" -notlike 'https://*'
    })
}

# A refusal only counts when it comes from the named tenant: a mistyped domain or another server can answer 403 or 404 too.
function Assert-TenantIssuer([string]$issuer) {
    if ($issuer.TrimEnd('/') -ne "https://$Domain") {
        throw "Could not tell whether registration is refused: https://$Domain did not identify itself as that tenant (issuer '$issuer'). This is not a pass. Check -Domain, then run the check again."
    }
}

# Passes only when the answer says registration itself is off. Any other error leaves open registration unproven.
function Assert-RegistrationRefused([int]$status, [string]$body) {
    if ($status -ge 200 -and $status -lt 300) {
        $id = try { ($body | ConvertFrom-Json).client_id } catch { $null }
        throw "Open registration is still ON: the tenant accepted an unknown client (HTTP $status) and created application '$id'. Delete that application in Applications, turn off Dynamic Client Registration (docs/configuration.md, 'Close open connector registration'), then run this check again."
    }
    if ($status -in 400, 401, 403, 404 -and $body -match '(?i)dynamic (client |application )?registration[^.]{0,40}(not (enabled|allowed|available|supported)|disabled)') {
        Write-SailfoldHost "Unknown client registration refused (HTTP $status)."
        return
    }
    throw "Could not tell whether registration is refused: the tenant answered HTTP $status with '$body'. This is not a pass. If it was rate limited, wait a minute and run the check again. Otherwise confirm in the Auth0 Dashboard that Dynamic Client Registration is off."
}

function Get-ManagementToken {
    if ($env:AUTH0_MANAGEMENT_TOKEN) { return $env:AUTH0_MANAGEMENT_TOKEN }
    if ($TokenSecretId) { return Get-VaultValue $TokenSecretId }
    if ($ClientIdSecretId -and $ClientSecretSecretId) {
        $body = @{ grant_type = 'client_credentials'; client_id = (Get-VaultValue $ClientIdSecretId); client_secret = (Get-VaultValue $ClientSecretSecretId); audience = "https://$Domain/api/v2/" }
        return (Invoke-RestMethod -Method Post -Uri "https://$Domain/oauth/token" -ContentType 'application/json' -Body ($body | ConvertTo-Json)).access_token
    }
    return $null
}

function Get-AllClients([string]$token) {
    $all = @(); $page = 0
    do {
        # No field filter, so the external_* markers that protect the imported identity are always present.
        $uri = "https://$Domain/api/v2/clients?per_page=100&page=$page"
        $batch = @(Invoke-RestMethod -Uri $uri -Headers @{ Authorization = "Bearer $token" } | ForEach-Object { $_ })
        $all += $batch; $page++
    } while ($batch.Count -eq 100)
    return $all
}

# --== Verification: an unknown client cannot register ==-- #
if ($RegistrationResponseJsonPath) {
    $saved = Get-Content $RegistrationResponseJsonPath -Raw | ConvertFrom-Json
    Assert-TenantIssuer $saved.issuer
    Assert-RegistrationRefused $saved.status $saved.body
    return
}
if ($CheckRegistrationRefused) {
    if (-not $Domain) { throw 'Give -Domain (or set SAILFOLD_AUTH0_DOMAIN) to check that registration is refused.' }
    if ($PSVersionTable.PSVersion.Major -lt 7) { throw "-CheckRegistrationRefused needs PowerShell 7 or later (this is $($PSVersionTable.PSVersion)). Run the script with pwsh." }
    if (-not $PSCmdlet.ShouldProcess('the Auth0 tenant', 'Attempt to register a throwaway application (created only if registration is still open)')) { return }
    try {
        $issuer = (Invoke-RestMethod -Uri "https://$Domain/.well-known/openid-configuration").issuer
    } catch {
        throw "Could not tell whether registration is refused: reading https://$Domain/.well-known/openid-configuration failed: $($_.Exception.Message) This is not a pass. Check -Domain and the network, then run the check again."
    }
    Assert-TenantIssuer $issuer
    $request = @{ client_name = 'Sailfold refusal check'; redirect_uris = @('https://client.example.invalid/callback'); token_endpoint_auth_method = 'none' }
    $response = Invoke-WebRequest -Method Post -Uri "https://$Domain/oidc/register" -ContentType 'application/json' -Body ($request | ConvertTo-Json) -SkipHttpErrorCheck
    Assert-RegistrationRefused $response.StatusCode $response.Content
    return
}

# Claude uses its published identity only when the tenant advertises CIMD and accepts public clients ("none").
function Write-MetadataReport($meta) {
    $cimd = [bool]$meta.client_id_metadata_document_supported
    $methods = @($meta.token_endpoint_auth_methods_supported)
    $public = $methods -contains 'none'
    Write-SailfoldHost ("CIMD advertised:  " + $(if ($cimd) { 'yes' } else { 'no (not enabled, or not advertised under this name)' }))
    Write-SailfoldHost ("Public clients:   " + $(if ($public) { 'yes' } else { 'no ("none" is not in token_endpoint_auth_methods_supported)' }))
    Write-SailfoldHost ("Claude identity:  " + $(if ($cimd -and $public) { 'yes (Claude normally uses its published identity)' } else { 'no (Claude normally falls back to DCR, so keep DCR on)' }))
    if ($methods -contains 'private_key_jwt') {
        Write-SailfoldHost 'private_key_jwt is listed, so Claude can instead present https://claude.ai/oauth/mcp-oauth-client-metadata/confidential_client. If a sign-in fails with that client id, import it as well.'
    }
    Write-SailfoldHost ("DCR endpoint:     " + $(if ($meta.registration_endpoint) { 'present' } else { 'absent' }))
}

# --== 1. Public metadata (no credential) ==-- #
if ($MetadataJsonPath) {
    Write-MetadataReport (Get-Content $MetadataJsonPath -Raw | ConvertFrom-Json)
    return
}
if ($Domain -or $ClientsJsonPath) {
    if ($Domain) {
        Write-MetadataReport (Invoke-RestMethod -Uri "https://$Domain/.well-known/openid-configuration")
    }
} else {
    throw 'Give -Domain (or set SAILFOLD_AUTH0_DOMAIN).'
}

# --== 2. Applications (needs a credential, or a file) ==-- #
if ($ClientsJsonPath) {
    # Windows PowerShell 5.1 returns a parsed JSON array as one nested object, so flatten it.
    $clients = @(Get-Content $ClientsJsonPath -Raw | ConvertFrom-Json | ForEach-Object { $_ })
} else {
    $token = Get-ManagementToken
    if (-not $token) {
        Write-SailfoldHost 'No Management API credential given, so the application list was skipped. See Get-Help for the options.'
        return
    }
    $clients = Get-AllClients $token
}

$claude = Select-ClaudeClients $clients
Write-SailfoldHost ("Applications:     {0} of {1} slots used ({2} free)" -f $clients.Count, $Limit, [Math]::Max(0, $Limit - $clients.Count))
Write-SailfoldHost ("Claude clients:   {0}" -f $claude.Count)
foreach ($c in $claude) { Write-SailfoldHost ("  {0}  {1}" -f $c.client_id, ($c.callbacks -join ', ')) }

# --== 3. Delete only the named, confirmed-Claude clients ==-- #
foreach ($id in $Prune) {
    $match = $claude | Where-Object { $_.client_id -eq $id }
    if (-not $match) { throw "Refusing to delete '$id': it is not in the Claude client list (name 'Claude', not first-party)." }
    if ($ClientsJsonPath) { Write-SailfoldHost "Would delete $id (offline file, nothing is deleted)."; continue }
    if ($PSCmdlet.ShouldProcess($id, 'Delete Auth0 application')) {
        Invoke-RestMethod -Method Delete -Uri "https://$Domain/api/v2/clients/$id" -Headers @{ Authorization = "Bearer $token" } | Out-Null
        Write-SailfoldHost "Deleted $id."
    }
}
