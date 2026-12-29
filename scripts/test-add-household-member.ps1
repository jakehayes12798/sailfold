. (Join-Path $PSScriptRoot 'sailfold-console.ps1')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'add-household-member.ps1')

function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw "Assertion failed: $Message" }
}

$authority = 'https://synthetic.auth0.example'
$ownerSubject = "$authority/|google-oauth2|synthetic-owner"
$newSubject = "$authority/|google-oauth2|synthetic-member"
$settings = @{
    'Gateway:Authority' = $authority
    'Gateway:Users:0:Subject' = $ownerSubject
    'Gateway:Users:0:Name' = 'Synthetic owner'
    'Gateway:Users:2:Subject' = "$authority/|google-oauth2|synthetic-existing"
    'Gateway:Users:3:Name' = 'Synthetic partial slot'
}

# The lowest genuinely free index is selected; a partially populated slot remains occupied.
$plan = Get-GatewayUserPlan $settings $authority $newSubject 'Synthetic member' 'read'
Assert-True ($plan.Index -eq 1) 'the first free Gateway user index is selected'
Assert-True ($plan.SubjectKey -eq 'Gateway:Users:1:Subject') 'the planned secret keys use the selected index'
Assert-True ((@($plan.Auth0UserIds | Sort-Object) -join '##') -eq 'google-oauth2|synthetic-existing##google-oauth2|synthetic-member##google-oauth2|synthetic-owner') 'the Auth0 list is rebuilt from existing Gateway users plus the new member'

# A retry for the same Subject reuses its slot and does not duplicate its Auth0 ID.
$settings['Gateway:Users:2:Subject'] = $newSubject
$retry = Get-GatewayUserPlan $settings $authority $newSubject 'Synthetic member' 'read'
Assert-True ($retry.Index -eq 2) 'a matching Subject reuses its existing slot'
Assert-True (@($retry.Auth0UserIds | Where-Object { $_ -eq 'google-oauth2|synthetic-member' }).Count -eq 1) 'a matching Subject appears only once in the Auth0 allow-list'
$settings['Gateway:Users:2:Name'] = 'Synthetic previous name'
$nameFailure = $null
try { Get-GatewayUserPlan $settings $authority $newSubject 'Synthetic member' 'read' }
catch { $nameFailure = $_.Exception.Message }
Assert-True ($nameFailure -like '*different Name*') 'a retry cannot accidentally create a second person by changing the existing member name'
$settings.Remove('Gateway:Users:2:Name')

# A new login under a name another slot already uses is refused unless the operator confirms it is the same person.
$failure = $null
try { Get-GatewayUserPlan $settings $authority "$authority/|google-oauth2|synthetic-second" 'synthetic OWNER' 'read' }
catch { $failure = $_.Exception.Message }
Assert-True ($failure -like '*already uses this Name*-LinkExistingPerson*') 'a second login under an existing name needs confirmation'
$confirmed = Get-GatewayUserPlan $settings $authority "$authority/|google-oauth2|synthetic-second" 'Synthetic owner' 'read' $true
Assert-True ($confirmed.Index -eq 1) 'a confirmed second login takes a free slot'

# Once both slots are saved, rerunning either login needs no new confirmation.
$secondSubject = "$authority/|google-oauth2|synthetic-second"
$settings['Gateway:Users:1:Subject'] = $secondSubject
$settings['Gateway:Users:1:Name'] = 'Synthetic owner'
foreach ($login in $ownerSubject, $secondSubject) {
    $again = Get-GatewayUserPlan $settings $authority $login 'Synthetic owner' 'read'
    Assert-True ($again.Index -in 0, 1) 'an unchanged login under a shared name stays idempotent'
}
$settings.Remove('Gateway:Users:1:Subject')
$settings.Remove('Gateway:Users:1:Name')

# Cross-issuer Subjects fail before configuration or Auth0 changes.
$failure = $null
try { Get-GatewayUserPlan $settings 'https://synthetic.auth0.example' 'https://other.auth0.example/|google-oauth2|synthetic-member' 'Synthetic member' 'read' }
catch { $failure = $_.Exception.Message }
Assert-True ($failure -like '*configured Gateway:Authority*') 'a Subject from another issuer is rejected with a clear cause'
$failure = $null
try { Get-GatewayUserPlan $settings $authority "$authority/|google-oauth2|synthetic-member,synthetic-owner" 'Synthetic member' 'read' }
catch { $failure = $_.Exception.Message }
Assert-True ($failure -like '*without commas*') 'a Subject cannot inject additional IDs into the comma-separated Auth0 allow-list'
$failure = $null
try { Get-GatewayUserPlan $settings $authority "$authority/|" 'Synthetic member' 'read' }
catch { $failure = $_.Exception.Message }
Assert-True ($failure -like '*non-empty Auth0 user ID*') 'an empty Auth0 user ID is rejected'

# A blank or duplicate configured Subject must not replace the Auth0 source list with an incomplete set.
$badSettings = @{}
foreach ($key in $settings.Keys) { $badSettings[$key] = $settings[$key] }
$badSettings.Remove('Gateway:Users:2:Subject')
$badSettings['Gateway:Users:0:Subject'] = ' '
$failure = $null
try { Get-GatewayUserPlan $badSettings $authority $newSubject 'Synthetic member' 'read' }
catch { $failure = $_.Exception.Message }
Assert-True ($failure -like '*Subject is blank*') 'a blank configured user subject is rejected before rebuilding the Auth0 list'
$badSettings['Gateway:Users:0:Subject'] = $ownerSubject
$badSettings['Gateway:Users:1:Subject'] = $newSubject
$badSettings['Gateway:Users:4:Subject'] = $newSubject
$failure = $null
try { Get-GatewayUserPlan $badSettings $authority $newSubject 'Synthetic member' 'read' }
catch { $failure = $_.Exception.Message }
Assert-True ($failure -like '*same Subject more than once*') 'duplicate configured user subjects are rejected for operator cleanup'

# Existing Auth0 Action secrets retain their names while ALLOWED_USERS is replaced with the computed list.
$secretPlan = @(New-Auth0SecretUpdatePlan @(@{ name = 'ALLOWED_USERS' }, @{ name = 'SYNTHETIC_OTHER_SECRET' }) @('synthetic-owner', 'synthetic-member'))
$allowList = $secretPlan | Where-Object { $_.name -eq 'ALLOWED_USERS' }
$otherSecret = $secretPlan | Where-Object { $_.name -eq 'SYNTHETIC_OTHER_SECRET' }
Assert-True ($allowList.value -eq 'synthetic-owner,synthetic-member') 'the Auth0 allow-list is updated with the planned identities'
Assert-True ($null -eq $otherSecret.value) 'other Auth0 secret values are preserved by sending only their names'

# Exercise the orchestration with mocked external boundaries and verify partial failures stop later writes.
$global:OnboardingCalls = [System.Collections.Generic.List[string]]::new()
$global:OnboardingFailure = ''
function Get-GatewaySettings([string]$ProjectPath) {
    return @{ 'Gateway:Authority' = $authority; 'Gateway:Users:0:Subject' = $ownerSubject }
}
function Test-SailfoldAdmin { return $true }
function Get-Command {
    param([string]$Name, [switch]$ErrorAction)
    if ($Name -eq 'bws') { return [pscustomobject]@{ Name = 'bws'; Source = 'bws.exe' } }
    return $null
}
function Read-Host { param([string]$Prompt, [switch]$AsSecureString) ConvertTo-SecureString 'synthetic-password' -AsPlainText -Force }
function Get-Auth0AllowListAction { $global:OnboardingCalls.Add('auth0-read'); return [pscustomobject]@{ id = 'synthetic-action' } }
function Invoke-CheckedDotnet {
    param([string]$ProjectPath, [string[]]$Arguments, [string]$Step)
    $global:OnboardingCalls.Add($Step)
    $global:OnboardingArguments = $Arguments
    if ($global:OnboardingFailure -eq $Step) { throw "synthetic failure at $Step" }
}
function Set-GatewayUserSecret {
    param([string]$ProjectPath, [string]$Key, [string]$Value)
    $global:OnboardingCalls.Add("secret:$Key")
    if ($global:OnboardingFailure -eq "secret:$Key") { throw 'synthetic secret save failure' }
}
function Update-Auth0AllowList {
    $global:OnboardingCalls.Add('auth0-update')
    if ($global:OnboardingFailure -eq 'auth0-update') { throw 'synthetic Auth0 deploy failure' }
}
function Invoke-GatewayInstaller([hashtable]$Arguments) {
    $global:OnboardingCalls.Add('installer')
    $global:InstallerArguments = $Arguments
    $global:LASTEXITCODE = 0
    if ($global:OnboardingFailure -eq 'installer') { throw 'synthetic installer failure' }
}

$Name = 'Synthetic member'
$Subject = $newSubject
$Access = 'read'
$Auth0ActionName = 'Sailfold allow-list'
$InstallDir = 'D:\Synthetic\gateway'
$ConfigDir = 'D:\Synthetic\config'
$LogDir = 'D:\Synthetic\logs'
$DocumentRoot = 'D:\Synthetic\documents'
$DryRun = $false
$env:AUTH0_MANAGEMENT_TOKEN = 'synthetic-token'
$env:BWS_ACCESS_TOKEN = 'synthetic-bws-token'
try {
    $global:OnboardingFailure = ''
    $global:OnboardingCalls.Clear()
    Invoke-HouseholdMemberOnboarding
    Assert-True ((@($global:OnboardingCalls) -join '|') -eq 'auth0-read|Health Lens person and login link|secret:Gateway:Users:1:Subject|secret:Gateway:Users:1:Name|secret:Gateway:Users:1:Access|auth0-update|installer') 'successful onboarding follows the safe operation order'
    foreach ($pathName in 'InstallDir', 'ConfigDir', 'LogDir', 'DocumentRoot') {
        Assert-True ($global:InstallerArguments[$pathName] -eq (Get-Variable $pathName -ValueOnly)) "custom $pathName is forwarded to the Gateway installer"
    }

    $LinkExistingPerson = $false
    $global:OnboardingCalls.Clear()
    Invoke-HouseholdMemberOnboarding
    Assert-True ($global:OnboardingArguments -contains '--onboard-member' -and $global:OnboardingArguments -notcontains '--link-existing-person') 'an existing person is not reused without confirmation'
    $LinkExistingPerson = $true
    Invoke-HouseholdMemberOnboarding
    Assert-True ($global:OnboardingArguments -contains '--link-existing-person') 'the confirmation reaches the Health Lens'
    $LinkExistingPerson = $false

    $DryRun = $true
    $global:OnboardingCalls.Clear()
    Invoke-HouseholdMemberOnboarding
    Assert-True ($global:OnboardingCalls.Count -eq 0) 'dry run does not call any external write operation'
    $DryRun = $false

    $global:OnboardingFailure = 'Health Lens person and login link'
    $global:OnboardingCalls.Clear()
    $failure = $null
    try { Invoke-HouseholdMemberOnboarding } catch { $failure = $_.Exception.Message }
    Assert-True ($failure -like '*Health Lens person and login link*') 'a person or link failure is reported with its cause'
    Assert-True (-not ($global:OnboardingCalls -contains 'auth0-update' -or $global:OnboardingCalls -contains 'installer')) 'a person or link failure prevents Auth0 and service updates'

    $global:OnboardingFailure = 'secret:Gateway:Users:1:Name'
    $global:OnboardingCalls.Clear()
    $failure = $null
    try { Invoke-HouseholdMemberOnboarding } catch { $failure = $_.Exception.Message }
    Assert-True ($failure -like '*Gateway User Secrets were not fully updated*') 'a partial secret save reports that the member has not gained Gateway access'
    Assert-True (-not ($global:OnboardingCalls -contains 'auth0-update' -or $global:OnboardingCalls -contains 'installer')) 'a partial secret save prevents Auth0 and service updates'

    $global:OnboardingFailure = 'auth0-update'
    $global:OnboardingCalls.Clear()
    $failure = $null
    try { Invoke-HouseholdMemberOnboarding } catch { $failure = $_.Exception.Message }
    Assert-True ($failure -like '*Auth0 allow-list was not confirmed*') 'Auth0 failure reports completed writes and the remaining action'
    Assert-True (-not ($global:OnboardingCalls -contains 'installer')) 'an Auth0 failure prevents the service reinstall'

    $global:OnboardingFailure = 'installer'
    $global:OnboardingCalls.Clear()
    $failure = $null
    try { Invoke-HouseholdMemberOnboarding } catch { $failure = $_.Exception.Message }
    Assert-True ($failure -like '*Gateway service installation failed*') 'installer failure reports the completed steps and recovery command'
} finally {
    Remove-Item Env:AUTH0_MANAGEMENT_TOKEN, Env:BWS_ACCESS_TOKEN -ErrorAction SilentlyContinue
    Remove-Item Function:\Get-Command, Function:\Read-Host -ErrorAction SilentlyContinue
}

Write-SailfoldHost 'Household member onboarding checks passed.'
