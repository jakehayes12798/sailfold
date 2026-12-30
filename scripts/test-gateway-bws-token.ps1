# Self-test for gateway-bws-token.ps1 and host-bws-token.ps1, and for how install-gateway-service.ps1 uses them. Needs no elevation, no bws, no database.
# Run: pwsh -NoProfile -File scripts/test-gateway-bws-token.ps1
. (Join-Path $PSScriptRoot 'sailfold-console.ps1')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'gateway-bws-token.ps1')
. (Join-Path $PSScriptRoot 'host-bws-token.ps1')

function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw "Assertion failed: $Message" }
}

function Assert-Throws([scriptblock]$Action, [string]$Because, [string[]]$Contains = @(), [string[]]$Excludes = @()) {
    $message = $null
    try { & $Action } catch { $message = $_.Exception.Message }
    Assert-True ($null -ne $message) "$Because (expected an error, none was thrown)"
    foreach ($text in $Contains) { Assert-True ($message -like "*$text*") "$Because (the error should mention '$text': $message)" }
    foreach ($text in $Excludes) { Assert-True (-not ($message -like "*$text*")) "$Because (the error must not contain '$text')" }
}

function ConvertTo-Secure([string]$Text) { ConvertTo-SecureString $Text -AsPlainText -Force }

$gatewayToken = 'synthetic-gateway-token-value'
$hostToken = 'synthetic-host-token-value'
$envName = 'SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN'

# --== Resolve-GatewayBwsAccessToken ==-- #
$r = Resolve-GatewayBwsAccessToken -ParameterToken (ConvertTo-Secure "  $gatewayToken  ") -HostToken $hostToken -Required $true
Assert-True ($r.Token -ceq $gatewayToken -and $r.Source -eq 'parameter') 'the -GatewayBwsAccessToken parameter is used, trimmed'

$r = Resolve-GatewayBwsAccessToken -EnvironmentToken $gatewayToken -HostToken $hostToken -Required $true
Assert-True ($r.Token -ceq $gatewayToken -and $r.Source -eq 'environment') 'the gateway environment variable is used when there is no parameter'

$r = Resolve-GatewayBwsAccessToken -ParameterToken (ConvertTo-Secure $gatewayToken) -EnvironmentToken 'synthetic-env-token' -HostToken $hostToken -Required $true
Assert-True ($r.Token -ceq $gatewayToken -and $r.Source -eq 'parameter') 'the parameter wins over the environment variable'

$r = Resolve-GatewayBwsAccessToken -HostToken $hostToken -Required $false
Assert-True ($null -eq $r.Token -and $r.Source -eq 'none') 'with no integration needing Secrets Manager no token is required and none is chosen, not even the host token'

Assert-Throws { Resolve-GatewayBwsAccessToken -HostToken $hostToken -Required $true } 'a missing gateway token is refused, never replaced by the host token' `
    -Contains @('-GatewayBwsAccessToken', $envName, '-UseHostBwsToken', 'Gateway secrets access') -Excludes @($hostToken)
Assert-Throws { Resolve-GatewayBwsAccessToken -Required $true } 'a missing gateway token is refused even when there is no host token' -Contains @('-GatewayBwsAccessToken')
Assert-Throws { Resolve-GatewayBwsAccessToken -ParameterToken (ConvertTo-Secure ' ') -HostToken $hostToken -Required $true } 'a blank gateway token counts as missing' -Contains @('none was supplied')

Assert-Throws { Resolve-GatewayBwsAccessToken -ParameterToken (ConvertTo-Secure $hostToken) -HostToken $hostToken -Required $true } 'the host token passed as the gateway token is refused' `
    -Contains @('identical to BWS_ACCESS_TOKEN', 'separate Secrets Manager machine account') -Excludes @($hostToken)
Assert-Throws { Resolve-GatewayBwsAccessToken -EnvironmentToken $hostToken -HostToken " $hostToken " -Required $false } 'the host token in the gateway variable is refused even when not required' -Contains @('identical to BWS_ACCESS_TOKEN')

$r = Resolve-GatewayBwsAccessToken -HostToken " $hostToken " -UseHostToken -Required $true
Assert-True ($r.Token -ceq $hostToken -and $r.Source -eq 'host') '-UseHostBwsToken explicitly selects the host token'
Assert-Throws { Resolve-GatewayBwsAccessToken -UseHostToken -Required $true } '-UseHostBwsToken without a host token is refused' -Contains @('BWS_ACCESS_TOKEN is not set')
Assert-Throws { Resolve-GatewayBwsAccessToken -ParameterToken (ConvertTo-Secure $gatewayToken) -HostToken $hostToken -UseHostToken -Required $true } 'a gateway token together with -UseHostBwsToken is ambiguous' `
    -Contains @('Choose one') -Excludes @($gatewayToken, $hostToken)

# --== Assert-NoHostTokenInSettings ==-- #
$clean = [ordered]@{ Sailfold = [ordered]@{ Secrets = [ordered]@{ BwsAccessToken = $gatewayToken } } }
Assert-NoHostTokenInSettings -Settings $clean -HostToken $hostToken
$leaky = [ordered]@{ Sailfold = [ordered]@{ Plaid = [ordered]@{ BwsAccessToken = $hostToken } } }
Assert-Throws { Assert-NoHostTokenInSettings -Settings $leaky -HostToken $hostToken } 'a host token anywhere in the settings is refused' -Contains @('Nothing was written', 'BwsAccessToken') -Excludes @($hostToken)
Assert-NoHostTokenInSettings -Settings $leaky -HostToken $hostToken -AllowHostToken
Assert-NoHostTokenInSettings -Settings $leaky -HostToken ''

# --== The installer passes the token choice to the shared settings builder, which uses the resolver ==-- #
. (Join-Path $PSScriptRoot 'stubbed-release.ps1')
# The installer reads the Windows identity, so this part runs only on Windows (the windows-scripts CI job).
if ((Get-Variable -Name IsWindows -ValueOnly -ErrorAction SilentlyContinue) -or $PSVersionTable.PSVersion.Major -lt 6) {
    $passed = Invoke-StubbedInstallerDryRun -Arguments @{ GatewayBwsAccessToken = (ConvertTo-Secure $gatewayToken) }
    Assert-True ($null -ne $passed -and $passed.ContainsKey('GatewayBwsAccessToken')) 'the installer builds its settings with the shared builder'
    Assert-True ([Net.NetworkCredential]::new('', $passed.GatewayBwsAccessToken).Password -ceq $gatewayToken -and -not $passed.UseHostBwsToken) 'the installer passes -GatewayBwsAccessToken to the builder'
    $passed = Invoke-StubbedInstallerDryRun -Arguments @{ UseHostBwsToken = $true }
    Assert-True ([bool]$passed.UseHostBwsToken) 'the installer passes -UseHostBwsToken to the builder'
} else {
    Write-SailfoldHost 'Skipped the installer dry run: it needs Windows.'
}

# --== The shared settings builder, run on synthetic settings, writes the gateway's own token and never the host's ==-- #
. (Join-Path $PSScriptRoot 'gateway-settings.ps1')
$builderSecrets = @{
    'Gateway:Authority'              = 'https://id.example.invalid/'
    'Gateway:Audience'               = 'https://gateway.example.invalid'
    'Gateway:PublicUrl'              = 'https://gateway.example.invalid'
    'Gateway:Users:0:Subject'        = 'synthetic|owner'
    'Sailfold:Google:TokenProjectId' = 'synthetic-project'
    'Sailfold:Plaid:BwsAccessToken'  = $hostToken
}
$builderArguments = @{
    Secrets        = $builderSecrets
    Connection     = [pscustomobject]@{ Host = 'localhost'; Port = 5432; Database = 'synthetic' }
    DbRole         = 'synthetic_role'
    LogDir         = [IO.Path]::GetTempPath()
    DocumentRoot   = 'synthetic-documents'
    AttachmentRoot = 'synthetic-attachments'
}
$savedTokens = $env:BWS_ACCESS_TOKEN, $env:SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN
try {
    $env:BWS_ACCESS_TOKEN = $hostToken
    Remove-Item Env:SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN -ErrorAction SilentlyContinue
    $built = New-GatewayServiceSettings @builderArguments -GatewayBwsAccessToken (ConvertTo-Secure $gatewayToken) 3>$null 6>$null
    $written = $built.Settings | ConvertTo-Json -Depth 10
    Assert-True ($built.GatewayToken.Source -eq 'parameter' -and $written.Contains($gatewayToken)) 'the settings builder writes the token the resolver chose'
    Assert-True (-not $written.Contains($hostToken)) 'the settings builder copies no token from User Secrets or BWS_ACCESS_TOKEN'
    Assert-Throws { New-GatewayServiceSettings @builderArguments 3>$null 6>$null } 'the settings builder refuses to fall back to the host token' -Contains @('-GatewayBwsAccessToken') -Excludes @($hostToken)
} finally {
    $env:BWS_ACCESS_TOKEN, $env:SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN = $savedTokens
}

# --== republish-all.ps1 forwards the gateway token choice to the installer, both for its check and for the install ==-- #
foreach ($choice in @{ GatewayBwsAccessToken = (ConvertTo-Secure $gatewayToken) }, @{ UseHostBwsToken = $true }) {
    $name = @($choice.Keys)[0]
    $calls = (Invoke-StubbedRelease -Arguments $choice).InstallerArguments
    Assert-True ($calls.Count -eq 2 -and @($calls | Where-Object { $_.ContainsKey($name) }).Count -eq 2) "republish-all.ps1 forwards -$name to the installer"
}
$calls = (Invoke-StubbedRelease).InstallerArguments
Assert-True (@($calls | Where-Object { $_.ContainsKey('GatewayBwsAccessToken') -or $_.ContainsKey('UseHostBwsToken') }).Count -eq 0) 'republish-all.ps1 forwards no token choice that the caller did not make'

# --== host-bws-token.ps1 (Windows DPAPI) ==-- #
$onWindows = (Get-Variable -Name IsWindows -ValueOnly -ErrorAction SilentlyContinue) -or $PSVersionTable.PSVersion.Major -lt 6
$savedEnv = $env:BWS_ACCESS_TOKEN
$tempDir = Join-Path ([IO.Path]::GetTempPath()) ('sf-token-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$tokenPath = Join-Path $tempDir 'host-bws-token.dpapi'
try {
    Remove-Item Env:BWS_ACCESS_TOKEN -ErrorAction SilentlyContinue
    Assert-True (-not (Import-HostBwsToken -Path $tokenPath)) 'with no saved token and no variable, Import-HostBwsToken reports that no token is available'
    Assert-True (-not $env:BWS_ACCESS_TOKEN) 'a failed import leaves BWS_ACCESS_TOKEN unset'
    Assert-Throws { Remove-UserBwsTokenEnvironment -Path $tokenPath -WhatIf } 'the user variable is never removed before a saved copy exists' -Contains @('Save-HostBwsToken first')

    if ($onWindows) {
        $path = Save-HostBwsToken -Token (ConvertTo-Secure $hostToken) -Path $tokenPath
        Assert-True ($path -eq $tokenPath -and (Test-Path $tokenPath)) 'Save-HostBwsToken writes the file it reports'
        Assert-True (-not ((Get-Content -Raw $tokenPath) -like "*$hostToken*")) 'the saved file does not contain the token in plain text'
        Assert-True (Import-HostBwsToken -Path $tokenPath) 'a saved token is imported'
        Assert-True ($env:BWS_ACCESS_TOKEN -ceq $hostToken) 'the imported token is the one that was saved'
        $env:BWS_ACCESS_TOKEN = 'synthetic-already-set'
        Assert-True (Import-HostBwsToken -Path $tokenPath) 'an already-set variable counts as available'
        Assert-True ($env:BWS_ACCESS_TOKEN -ceq 'synthetic-already-set') 'an already-set variable is never overwritten by the saved token'
        Remove-Item Env:BWS_ACCESS_TOKEN
        Set-Content -Path $tokenPath -Value 'not-a-dpapi-blob'
        Assert-Throws { Import-HostBwsToken -Path $tokenPath } 'a corrupt saved token is reported with the next step' -Contains @('could not be decrypted', 'Save-HostBwsToken')
        Assert-Throws { Save-HostBwsToken -Token (New-Object Security.SecureString) -Path $tokenPath } 'an empty token is not saved' -Contains @('nothing was saved')
    } else {
        Write-SailfoldHost 'Skipped the DPAPI round trip: it needs Windows.'
    }
} finally {
    if ($null -ne $savedEnv) { $env:BWS_ACCESS_TOKEN = $savedEnv } else { Remove-Item Env:BWS_ACCESS_TOKEN -ErrorAction SilentlyContinue }
    Remove-Item -Recurse -Force $tempDir -ErrorAction SilentlyContinue
}

Write-SailfoldHost 'Gateway BWS token checks passed.'
