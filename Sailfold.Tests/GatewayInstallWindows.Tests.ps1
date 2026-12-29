# Runs a copy of scripts/install-gateway-service.ps1 in a temporary folder, with stand-ins for elevation, folder permissions, the
# service commands, dotnet, psql and bws, so no service, User Secrets or database on this machine is touched. Windows only.
$ErrorActionPreference = 'Stop'
function Assert-True($Condition, [string]$Message) { if (-not $Condition) { throw "Assertion failed: $Message" } }

$temp = Join-Path ([IO.Path]::GetTempPath()) ('sailfold-install-test-' + [guid]::NewGuid().ToString('N'))
$repo = Join-Path $temp 'repo'
$scripts = Join-Path $repo 'scripts'
$install = Join-Path $temp 'install'
$config = Join-Path $temp 'config'
$saved = $env:PATH, $env:BWS_ACCESS_TOKEN, $env:SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN, $env:Sailfold__Database__ConnectionStringSecretId
try {
    New-Item -ItemType Directory -Force $scripts, (Join-Path $repo 'Sailfold.Gateway'), (Join-Path $repo 'Sailfold.Data/Migrations'), (Join-Path $temp 'bin'), $install | Out-Null
    Copy-Item -Path (Join-Path $PSScriptRoot '../scripts/*') -Destination $scripts -Recurse
    Set-Content "$scripts/elevation.ps1" 'function Test-SailfoldAdmin { $true }'
    Set-Content "$scripts/set-private-folder-acl.ps1" @'
function Assert-SailfoldTrustedOwner { param($Path, $InteractiveAccount) }
function Assert-SailfoldTrustedTreeOwner { param($Path, $InteractiveAccount) }
function Protect-SailfoldFolderPath { param($Path, $InteractiveAccount) }
function Set-SailfoldPrivateFolderAcl { param($Path, $InteractiveAccount, $InteractiveAccess, $ServiceAccount, $ServiceAccess) }
'@
    Set-Content "$scripts/gateway-document-acl.ps1" @'
function Get-GatewayLogFolder { param($LogDir) Join-Path $LogDir 'gateway' }
function Set-GatewayLogFolderAcl { param($LogDir, $InteractiveAccount, $ServiceAccount) }
function Set-GatewayDocumentFolderAcl { param($DocumentRoot, $InteractiveAccount, $ServiceAccount) }
function Set-GatewayAttachmentFolderAcl { param($AttachmentRoot, $InteractiveAccount, $ServiceAccount) }
'@
    Set-Content "$scripts/postgres-bin.ps1" "param([switch]`$Psql) 'synthetic-psql'"
    Set-Content "$scripts/build-web-app.ps1" 'function Build-SailfoldWebApp { param($RepoRoot) }'
    Set-Content "$scripts/watch-host.ps1" ''
    foreach ($id in '20000101000000_First', '20000102000000_Second') { Set-Content "$repo/Sailfold.Data/Migrations/$id.cs" "[Migration(`"$id`")]" }
    Set-Content (Join-Path $temp 'bin/dotnet.ps1') @'
$global:LASTEXITCODE = 0
if ($args[0] -eq 'user-secrets') { return $global:gwSecrets }
$global:gwCalls.Add('publish')
if ($global:gwPublishFails) { $global:LASTEXITCODE = 8; return }
Set-Content (Join-Path $args[[Array]::IndexOf($args, '-o') + 1] 'Sailfold.Gateway.exe') 'new build'
'@

    $global:gwCalls = New-Object Collections.Generic.List[string]
    function global:synthetic-psql {
        $text = $input | Out-String
        $global:LASTEXITCODE = 0
        if ($text -like '*query_to_xml*') { $global:gwApplied }
        elseif ($text -like '*server_version_num*') { '180000' }
        else {
            $global:gwCalls.Add('role')
            if ($global:gwRoleFails) {
                Write-Error "psql:<stdin>:9: ERROR:  synthetic failure`nSTATEMENT:  GRANT SELECT ON missing TO sailfold_gateway;"
                $global:LASTEXITCODE = 3
            }
        }
    }
    function global:Get-Service { param($Name, $ErrorAction) if ($Name -eq 'SailfoldGateway') { [pscustomobject]@{ Name = $Name; Status = $global:gwStatus } } }
    function global:Stop-Service { param($Name, $ErrorAction) $global:gwCalls.Add('stop'); $global:gwStatus = 'Stopped' }
    function global:Start-Service { param($Name) $global:gwCalls.Add('start'); $global:gwStatus = 'Running' }
    function global:Get-CimInstance { }
    function global:sc.exe { $global:LASTEXITCODE = [int]$global:gwScExit }
    function global:New-ItemProperty { param($Path, $Name, $PropertyType, $Value, [switch]$Force) }
    function global:Invoke-WebRequest { param($Uri, [switch]$UseBasicParsing, $TimeoutSec) [pscustomobject]@{ StatusCode = 200 } }
    function global:Start-Sleep { }
    function global:bws { '{"value":"Host=localhost;Port=5432;Database=sailfold;Username=sailfold;Password=synthetic-app-password"}'; $global:LASTEXITCODE = 0 }

    $env:PATH = (Join-Path $temp 'bin') + [IO.Path]::PathSeparator + $env:PATH
    $env:BWS_ACCESS_TOKEN = 'synthetic-host-token'
    $env:SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN = 'synthetic-gateway-token'
    $env:Sailfold__Database__ConnectionStringSecretId = $null
    $global:gwSecrets = @(
        'Gateway:Authority = https://tenant.example.test/'
        'Gateway:Audience = https://node.example.test/mcp'
        'Gateway:PublicUrl = https://node.example.test'
        'Gateway:Users:0:Subject = https://tenant.example.test/|synthetic-user'
        'Sailfold:Database:ConnectionStringSecretId = 00000000-0000-0000-0000-000000000001'
    )
    $password = New-Object Security.SecureString
    foreach ($character in 'synthetic'.ToCharArray()) { $password.AppendChar($character) }
    $options = @{ PostgresAdminPassword = $password; InstallDir = $install; ConfigDir = $config; LogDir = (Join-Path $temp 'logs')
        DocumentRoot = (Join-Path $temp 'documents'); AttachmentRoot = (Join-Path $temp 'attachments') }

    function Invoke-Install {
        $global:gwCalls.Clear()
        Set-Content (Join-Path $install 'Sailfold.Gateway.exe') 'old build'
        Remove-Item -LiteralPath $config -Recurse -Force -ErrorAction SilentlyContinue
        try { & (Join-Path $scripts 'install-gateway-service.ps1') @options *>&1 | Out-Null } catch { return $_.Exception.Message }
    }
    function Get-Build { (Get-Content (Join-Path $install 'Sailfold.Gateway.exe') -Raw).Trim() }

    $global:gwApplied = 'core.20000101000000_First', 'core.20000102000000_Second'
    $global:gwStatus = 'Running'
    $global:gwRoleFails = $false
    $failure = Invoke-Install
    Assert-True (-not $failure) "a good install succeeds: $failure"
    Assert-True (($global:gwCalls -join ',') -eq 'publish,stop,role,start') "the build is made before the service stops: $($global:gwCalls -join ',')"
    Assert-True ((Get-Build) -eq 'new build' -and (Test-Path "$config/gateway.settings.json")) 'the new build and settings are installed'
    Assert-True (-not (Get-ChildItem $temp -Filter 'install.staging-*')) 'the temporary build folder is removed'

    $global:gwApplied = 'core.20000101000000_First'
    $failure = Invoke-Install
    Assert-True ($failure -like '*missing 1 migration(s): core.20000102000000_Second*not touched*republish-all.ps1*') "the pending migration is named with the next step: $failure"
    Assert-True ($global:gwCalls.Count -eq 0 -and (Get-Build) -eq 'old build' -and -not (Test-Path $config)) "nothing is touched: $($global:gwCalls -join ',')"

    $global:gwApplied = 'core.20000101000000_First', 'core.20000102000000_Second'
    $global:gwRoleFails = $true
    foreach ($was in 'Running', 'Stopped') {
        $global:gwStatus = $was
        $failure = Invoke-Install
        Assert-True ($failure -like '*rolled back*synthetic failure*STATEMENT:  GRANT SELECT ON missing*run the installer again*') "the failed statement is named: $failure"
        $want = if ($was -eq 'Running') { 'publish,stop,role,start' } else { 'publish,stop,role' }
        Assert-True (($global:gwCalls -join ',') -eq $want -and $global:gwStatus -eq $was) "a $was service ends $was`: $($global:gwCalls -join ',')"
        Assert-True ((Get-Build) -eq 'old build' -and -not (Test-Path "$config/gateway.settings.json")) 'the previous build and settings stay'
        Assert-True (-not (Get-ChildItem $temp -Filter 'install.staging-*')) 'the temporary build folder is removed after a failure'
    }
    $global:gwRoleFails = $false
    $global:gwStatus = 'Running'
    $global:gwPublishFails = $true
    $failure = Invoke-Install
    Assert-True ($failure -like '*Publishing * failed (exit 8)*not touched*fix it and run the installer again*') "a failed publish is named with the next step: $failure"
    $global:gwPublishFails = $false
    $global:gwScExit = 1072
    $failure = Invoke-Install
    Assert-True ($failure -like "*Could not create or configure the service 'SailfoldGateway' (sc.exe exit 1072)*elevated prompt*run the installer again*") "a failed service change is named with the next step: $failure"
    Write-Output 'Windows gateway install checks passed.'
} finally {
    $env:PATH, $env:BWS_ACCESS_TOKEN, $env:SAILFOLD_GATEWAY_BWS_ACCESS_TOKEN, $env:Sailfold__Database__ConnectionStringSecretId = $saved
    Remove-Variable -Name gwCalls, gwSecrets, gwApplied, gwStatus, gwRoleFails, gwPublishFails, gwScExit -Scope Global -ErrorAction SilentlyContinue
    Remove-Item -Path Function:\synthetic-psql, Function:\Get-Service, Function:\Stop-Service, Function:\Start-Service, Function:\Get-CimInstance, Function:\sc.exe, Function:\New-ItemProperty, Function:\Invoke-WebRequest, Function:\Start-Sleep, Function:\bws -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
exit 0
