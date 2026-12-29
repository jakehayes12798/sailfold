# Checks the https preflight for Home Assistant addresses, and that a release runs it before stopping anything. Changes nothing.
$ErrorActionPreference = 'Stop'
$scripts = Join-Path $PSScriptRoot '../scripts'
. (Join-Path $scripts 'gateway-secret-prompts.ps1')

function Get-Failure([hashtable]$Secrets) {
    try { Assert-SmartHomeOriginsAreHttps -Secrets $Secrets } catch { return $_.Exception.Message }
}

$name = 'Sailfold__SmartHome__AllowedOrigins__7'
$saved = [Environment]::GetEnvironmentVariable($name)
try {
    [Environment]::SetEnvironmentVariable($name, $null)
    foreach ($accepted in @{}, @{ 'Sailfold:SmartHome:AllowedOrigins:0' = 'https://hub.example.test' }, @{ 'Gateway:PublicUrl' = 'http://node.example.test' }) {
        $failure = Get-Failure $accepted
        if ($failure) { throw "Expected these settings to pass but received '$failure'." }
    }

    $failure = Get-Failure @{ 'Sailfold:SmartHome:AllowedOrigins:0' = 'https://hub.example.test'; 'Sailfold:SmartHome:AllowedOrigins:1' = ' HTTP://hub.example.test:8123' }
    if ($failure -notlike '*AllowedOrigins:1 = HTTP://hub.example.test:8123*docs/smart-home.md*Nothing was stopped.*') { throw "The http user secret was not refused clearly: '$failure'." }

    [Environment]::SetEnvironmentVariable($name, 'http://env.example.test:8123')
    $failure = Get-Failure @{}
    if ($failure -notlike "*environment variable $name = http://env.example.test:8123*") { throw "The http environment variable was not refused clearly: '$failure'." }
} finally {
    [Environment]::SetEnvironmentVariable($name, $saved)
}

$release = Get-Content -LiteralPath (Join-Path $scripts 'republish-all.ps1') -Raw
$check = $release.IndexOf('Assert-SmartHomeOriginsAreHttps')
$stop = [regex]::Match($release, 'Stop-(Process|Service)').Index
if ($check -lt 0 -or $stop -le 0 -or $check -ge $stop) { throw 'republish-all.ps1 must check the Home Assistant addresses before it stops anything.' }
$settings = Get-Content -LiteralPath (Join-Path $scripts 'gateway-settings.ps1') -Raw
if ($settings -notmatch 'Assert-SmartHomeOriginsAreHttps') { throw 'gateway-settings.ps1 must check the Home Assistant addresses for both installers.' }
Write-Output 'Home Assistant https preflight checks passed.'
