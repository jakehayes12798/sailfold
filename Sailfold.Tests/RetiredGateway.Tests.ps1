# The gateway installers refuse what was left from before the Sailfold rename. Uses stand-ins only: no service, User
# Secrets or database is touched.
$ErrorActionPreference = 'Stop'
$scripts = Join-Path $PSScriptRoot '../scripts'
. (Join-Path $scripts 'gateway-settings.ps1')

function Get-Failure([scriptblock]$Body) {
    try { & $Body | Out-Null } catch { return $_.Exception.Message }
}

# The settings both installers read, replaced by a stand-in.
$script:stored = @{}
function Read-SailfoldUserSecrets { param($Dotnet, $Project) $script:stored }
function Read-Stored([hashtable]$Keys) {
    $script:stored = $Keys
    Get-Failure { Read-GatewayServiceSecrets -Dotnet 'synthetic' -Project 'synthetic' }
}

$only = Read-Stored @{ 'GuardianEye:Documents:EncryptionKeySecretId' = 'synthetic-value'; 'Gateway:Audience' = 'a' }
if ($only -notlike '*GuardianEye:Documents:EncryptionKeySecretId*Nothing was changed*rename-to-sailfold.md*') { throw "The old encryption setting was not refused with its name and next step: $only" }
if ($only -like '*synthetic-value*') { throw 'The refusal must not show a setting value.' }
$both = Read-Stored @{ 'GuardianEye:Documents:EncryptionKeySecretId' = 'a'; 'Sailfold:Documents:EncryptionKeySecretId' = 'b' }
if ($both -notlike '*GuardianEye:Documents:EncryptionKeySecretId*') { throw "A leftover old setting beside the new one was not refused: $both" }
$renamed = Read-Stored @{ 'Sailfold:Documents:EncryptionKeySecretId' = 'b'; 'Gateway:Audience' = 'guardianeye-mcp' }
if ($null -ne $renamed) { throw "Renamed settings were refused: $renamed" }

# The old service.
$script:installed = @()
function Get-Service { param($Name, $ErrorAction) if ($script:installed -contains $Name) { [pscustomobject]@{ Name = $Name } } }

if ($null -ne (Get-Failure { Assert-RetiredGatewayServiceRemoved })) { throw 'A host without the old service was refused.' }
$script:installed = @('GuardianEyeGateway')
$refused = Get-Failure { Assert-RetiredGatewayServiceRemoved }
if ($refused -notlike "*GuardianEyeGateway*Nothing was changed*sc.exe delete GuardianEyeGateway*") { throw "The old service was not refused with its next step: $refused" }
if ($null -ne (Get-Failure { Assert-RetiredGatewayServiceRemoved -Uninstall })) { throw 'Uninstall must work while the old service is present.' }

# The Windows installer checks before it asks for a password, reads settings or changes anything.
$installer = Get-Content -LiteralPath (Join-Path $scripts 'install-gateway-service.ps1') -Raw
$check = $installer.IndexOf('Assert-RetiredGatewayServiceRemoved -Uninstall:$Uninstall')
foreach ($later in 'if ($Uninstall) {', '$adminSecure = Read-Host', 'Read-GatewayServiceSecrets -Dotnet') {
    if ($check -lt 0 -or $installer.IndexOf($later) -lt $check) { throw "install-gateway-service.ps1 must check for the old service before '$later'." }
}

# The old systemd unit, with a stand-in file.
$unit = Join-Path ([IO.Path]::GetTempPath()) ('retired-unit-' + [guid]::NewGuid().ToString('N') + '.service')
if ($null -ne (Get-Failure { Assert-RetiredGatewayUnitRemoved -UnitFile $unit })) { throw 'A Linux host without the old unit was refused.' }
try {
    Set-Content -LiteralPath $unit -Value '[Unit]'
    $refused = Get-Failure { Assert-RetiredGatewayUnitRemoved -UnitFile $unit }
    if ($refused -notlike '*Nothing was changed*systemctl disable --now guardianeye-gateway*') { throw "The old unit was not refused with its next step: $refused" }
    if ($null -ne (Get-Failure { Assert-RetiredGatewayUnitRemoved -Uninstall -UnitFile $unit })) { throw 'Uninstall must work while the old unit is present.' }
} finally {
    Remove-Item -LiteralPath $unit -Force -ErrorAction SilentlyContinue
}
$linux = Get-Content -LiteralPath (Join-Path $scripts 'linux/install-gateway-service.ps1') -Raw
$check = $linux.IndexOf('Assert-RetiredGatewayUnitRemoved -Uninstall:$Uninstall')
foreach ($later in 'if ($Uninstall) {', 'Read-GatewayServiceSecrets -Dotnet') {
    if ($check -lt 0 -or $linux.IndexOf($later) -lt $check) { throw "linux/install-gateway-service.ps1 must check for the old unit before '$later'." }
}

Write-Output 'Retired gateway name checks passed.'
exit 0
