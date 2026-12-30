# Test helper for test-gateway-secret-prompts.ps1 and test-gateway-bws-token.ps1: runs a copy of republish-all.ps1 or
# install-gateway-service.ps1 beside stand-ins for every script it loads, so the order of its steps and what it passes on
# can be checked without elevation, services, a database or Secrets Manager. Dot-source it. Not used outside tests.

function New-StubbedScriptFolder {
    <#
    .SYNOPSIS
      Copies one real script, with sailfold-console.ps1, into a new temporary scripts folder holding the given stand-ins.
    .OUTPUTS
      The path of the copied script. Remove its parent's parent folder when done.
    #>
    param([Parameter(Mandatory)][string]$Script, [Parameter(Mandatory)][hashtable]$Stubs)
    $scripts = Join-Path ([IO.Path]::GetTempPath()) "sf-stubbed-$([guid]::NewGuid().ToString('N'))/scripts"
    [void](New-Item -ItemType Directory -Force $scripts)
    foreach ($real in $Script, 'sailfold-console.ps1') { Copy-Item (Join-Path $PSScriptRoot $real) $scripts }
    foreach ($name in $Stubs.Keys) { Set-Content -LiteralPath (Join-Path $scripts $name) -Value $Stubs[$name] }
    return Join-Path $scripts $Script
}

function Invoke-StubbedRelease {
    <#
    .SYNOPSIS
      Runs republish-all.ps1 with every step stood in for, and returns what it did, in order.
    .PARAMETER Arguments
      Parameters for republish-all.ps1, besides -LogDir.
    .OUTPUTS
      Events (the step names in order) and InstallerArguments (the parameters of each installer call).
    #>
    param([hashtable]$Arguments = @{})
    $global:SailfoldStubEvents = [Collections.Generic.List[string]]::new()
    $global:SailfoldStubInstallerArguments = [Collections.Generic.List[hashtable]]::new()

    $publisher = '$global:SailfoldStubEvents.Add((Split-Path -Leaf $PSCommandPath)); exit 0'
    $copy = New-StubbedScriptFolder -Script 'republish-all.ps1' -Stubs @{
        'gateway-document-acl.ps1'   = 'function Get-GatewayLogFolder($LogDir) { $LogDir }'
        'elevation.ps1'              = 'function Test-SailfoldAdmin { $true }'
        'host-bws-token.ps1'         = 'function Import-HostBwsToken { $true }'
        'gateway-secret-prompts.ps1' = @'
function Read-GatewayUserSecrets($ProjectPath) { @{} }
function Assert-SmartHomeOriginsAreHttps($Secrets) { $global:SailfoldStubEvents.Add('check smart home origins') }
function Set-GatewayBwsIdentifiers($Secrets, $Project, [switch]$RepromptAll) {
    $global:SailfoldStubEvents.Add('prompt for identifiers')
    $Secrets['Sailfold:Database:ConnectionStringSecretId'] = 'synthetic-database-id'
}
'@
        'build-web-app.ps1'          = 'function Build-SailfoldWebApp($RepoRoot) { $global:SailfoldStubEvents.Add(''build web app'') }'
        'postgres-bin.ps1'           = 'param([switch]$Psql) ''synthetic-psql''; exit 0'
        'install-gateway-service.ps1' = @'
param([switch]$DryRun, [securestring]$PostgresAdminPassword, [securestring]$GatewayBwsAccessToken, [switch]$UseHostBwsToken,
    $InstallDir, $ConfigDir, $LogDir, $DocumentRoot)
$global:SailfoldStubEvents.Add($(if ($DryRun) { 'check gateway prerequisites' } else { 'install gateway' }))
$global:SailfoldStubInstallerArguments.Add(@{} + $PSBoundParameters)
exit 0
'@
        'publish-pets-lens.ps1'      = $publisher
        'publish-health-lens.ps1'    = $publisher
    }

    # Stand-ins for every command that would touch this machine. A function takes precedence over a cmdlet or program.
    function Read-Host {
        param($Prompt, [switch]$AsSecureString)
        $global:SailfoldStubEvents.Add('ask for password')
        ConvertTo-SecureString 'synthetic-password' -AsPlainText -Force
    }
    function dotnet {
        $global:SailfoldStubEvents.Add($(if ($args -contains '--migrate') { 'migrate' } else { "dotnet $($args[0])" }))
        $global:LASTEXITCODE = 0
    }
    function Get-CimInstance { [pscustomobject]@{ ProcessId = -1; Name = 'synthetic'; CommandLine = 'dotnet Sailfold.Lens.Pets.dll' } }
    function Stop-Process { param($Id, [switch]$Force, $ErrorAction) $global:SailfoldStubEvents.Add('stop lens') }
    function Get-Service { [pscustomobject]@{ Name = 'SailfoldGateway' } }
    function Stop-Service { $global:SailfoldStubEvents.Add('stop gateway') }
    function Start-Sleep { }

    try {
        $null = & $copy -LogDir ([IO.Path]::GetTempPath()) @Arguments 6>&1
        return [pscustomobject]@{ Events = @($global:SailfoldStubEvents); InstallerArguments = @($global:SailfoldStubInstallerArguments) }
    } finally {
        Remove-Item -Recurse -Force (Split-Path -Parent (Split-Path -Parent $copy)) -ErrorAction SilentlyContinue
        Remove-Variable -Name SailfoldStubEvents, SailfoldStubInstallerArguments -Scope Global
    }
}

function Invoke-StubbedInstallerDryRun {
    <#
    .SYNOPSIS
      Runs install-gateway-service.ps1 -DryRun with every script it loads stood in for. Windows only: the installer reads the
      Windows identity.
    .OUTPUTS
      The parameters the installer passed to New-GatewayServiceSettings.
    #>
    param([hashtable]$Arguments = @{})
    $copy = New-StubbedScriptFolder -Script 'install-gateway-service.ps1' -Stubs @{
        'retired-gateway.ps1'        = 'function Assert-RetiredGatewayServiceRemoved([switch]$Uninstall) { }'
        'set-private-folder-acl.ps1' = ''
        'gateway-bws-token.ps1'      = ''
        'host-bws-token.ps1'         = ''
        'gateway-document-acl.ps1'   = 'function Get-GatewayLogFolder($LogDir) { $LogDir }'
        'postgres-service.ps1'       = ''
        'elevation.ps1'              = 'function Test-SailfoldAdmin { $false }'
        'gateway-install-steps.ps1'  = ''
        'gateway-settings.ps1'       = @'
function Read-GatewayServiceSecrets($Dotnet, $Project) { @{} }
function Get-GatewayAdminConnection($Secrets, $Dotnet, $RepoRoot) { [pscustomobject]@{ Host = 'localhost'; Port = 5432; Database = 'synthetic' } }
function New-GatewayServiceSettings {
    param($Secrets, $Connection, $DbRole, $LogDir, $DocumentRoot, [switch]$DocumentRootGiven, $AttachmentRoot,
        [switch]$AttachmentRootGiven, [securestring]$GatewayBwsAccessToken, [switch]$UseHostBwsToken)
    $global:SailfoldStubBuilderArguments = @{} + $PSBoundParameters
    [pscustomobject]@{ Settings = @{}; Password = 'synthetic'; DocumentRoot = $DocumentRoot; AttachmentRoot = $AttachmentRoot; HealthSystemsOn = $false }
}
function Write-GatewaySettingsPreview { }
'@
    }
    try {
        $null = & $copy -DryRun -LogDir ([IO.Path]::GetTempPath()) @Arguments 6>&1
        return $global:SailfoldStubBuilderArguments
    } finally {
        Remove-Item -Recurse -Force (Split-Path -Parent (Split-Path -Parent $copy)) -ErrorAction SilentlyContinue
        Remove-Variable -Name SailfoldStubBuilderArguments -Scope Global -ErrorAction SilentlyContinue
    }
}
