<#
.SYNOPSIS
  Points the gateway at a new public address: User Secrets, the installed service and the Tailscale mappings.
.DESCRIPTION
  Run on the host after renaming the machine or the tailnet (or choosing another address), from an elevated PowerShell on Windows
  or as your own user with pwsh on Linux. It:
    1. Rewrites every User Secret of this repository's projects whose value is a URL on the old host. Gateway:PublicUrl is written
       last, so a run that stops half way can simply be run again.
    2. Re-runs the service installer with -SkipPublish when the installed settings do not hold the new address.
    3. Adds the Tailscale Funnel and serve mappings under the new name.
    4. Lists the changes that no script can make (sign-in provider, outside registrations, clients).
  Running it again with the same address changes nothing and prints the list again.
.PARAMETER Address
  The new address, such as https://host.example.ts.net. Default: the name Tailscale reports for this machine.
.PARAMETER OldAddress
  The address being replaced. Default: the current Gateway:PublicUrl.
.PARAMETER DryRun
  Shows what would change and changes nothing.
.PARAMETER SkipInstall
  Leaves the installed service alone.
.PARAMETER InstallArguments
  Extra arguments for the installer, such as @{ LogDir = 'D:\logs' }, when the service was installed with other folders.
.PARAMETER ConfigDir
  The folder holding the installed gateway.settings.json. Default: the installer's default for this system.
#>
[CmdletBinding()]
param(
    [string]$Address,
    [string]$OldAddress,
    [switch]$DryRun,
    [switch]$SkipInstall,
    [hashtable]$InstallArguments = @{},
    [string]$ConfigDir
)

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')

# The projects whose User Secrets can hold an address. The Gateway is last: its PublicUrl names the old address until the end.
$script:AddressProjects = 'Sailfold.Lens.Pets', 'Sailfold.Lens.Health', 'Sailfold.Lens.Finance', 'Sailfold.Lens.Bills', 'Sailfold.Gateway'

function ConvertTo-GatewayOrigin {
    # Returns the address as https://host, or throws naming why it was rejected.
    [CmdletBinding()]
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Value)

    $example = 'Give the address as https://host.example.ts.net.'
    $uri = $null
    if (-not [Uri]::TryCreate($Value.Trim(), [UriKind]::Absolute, [ref]$uri) -or -not $uri.Host) {
        throw "The address '$Value' is not a full URL. $example"
    }
    if ($uri.Scheme -ne 'https') { throw "The address '$Value' uses $($uri.Scheme), but the gateway is only published over HTTPS. $example" }
    if ($uri.UserInfo) { throw "The address holds a user name or password before the host. Remove it. $example" }
    if ($uri.AbsolutePath -ne '/' -or $uri.Query -or $uri.Fragment) {
        throw "The address '$Value' has a path, query or fragment. Give only the scheme and host. $example"
    }
    if (-not $uri.IsDefaultPort) { throw "The address '$Value' names port $($uri.Port). The public gateway uses port 443, so leave the port out. $example" }
    if ($uri.IsLoopback) { throw "The address '$Value' is this computer only, so no other device could reach it. $example" }
    if ($uri.HostNameType -ne [UriHostNameType]::Dns) { throw "The address '$Value' is an IP address, which has no HTTPS certificate here. $example" }
    "https://$($uri.IdnHost.ToLowerInvariant())"
}

function Get-TailscaleName {
    # This machine's Tailscale name, or $null when Tailscale cannot say.
    if (-not (Get-Command tailscale -ErrorAction SilentlyContinue)) { return $null }
    $PSNativeCommandUseErrorActionPreference = $false
    $json = & tailscale status --json 2>$null | Out-String
    if ($LASTEXITCODE -ne 0 -or -not $json.Trim()) { return $null }
    $name = ($json | ConvertFrom-Json).Self.DNSName
    if ($name) { $name.TrimEnd('.').ToLowerInvariant() }
}

function Read-ProjectSecrets([string]$Project) {
    $secrets = [ordered]@{}
    $lines = & dotnet user-secrets list --project $Project
    if ($LASTEXITCODE -ne 0) { throw "Could not read the User Secrets of '$Project'. Check that the .NET SDK is installed and that you are the user who set them." }
    foreach ($line in $lines) {
        if ($line -match '^(?<k>.+?) = (?<v>.*)$') { $secrets[$Matches.k] = $Matches.v }
    }
    $secrets
}

function Get-AddressChange {
    # Each setting that is on the old host, with its new value, plus the settings elsewhere on the old tailnet to check by hand.
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$RepoRoot, [Parameter(Mandatory)][string]$OldHost, [Parameter(Mandatory)][string]$NewHost)

    $pattern = '^(?i)(https?://)' + [regex]::Escape($OldHost) + '(?=[:/?#]|$)'
    $tailnet = if ($OldHost -like '*.*.ts.net') { $OldHost.Substring($OldHost.IndexOf('.')) }
    foreach ($name in $script:AddressProjects) {
        $project = Join-Path $RepoRoot $name
        $secrets = Read-ProjectSecrets $project
        foreach ($key in @($secrets.Keys | Sort-Object { $_ -eq 'Gateway:PublicUrl' }, { $_ })) {
            $value = $secrets[$key]
            if ($OldHost -ne $NewHost -and $value -match $pattern) {
                [pscustomobject]@{ Project = $project; Name = $name; Key = $key; Value = ($value -replace $pattern, ('${1}' + $NewHost)); Manual = $false }
            } elseif ($tailnet -and $OldHost -ne $NewHost -and -not $NewHost.EndsWith($tailnet) -and $value -like "*$tailnet*") {
                [pscustomobject]@{ Project = $project; Name = $name; Key = $key; Value = $null; Manual = $true }
            }
        }
    }
}

function Get-MappingPlan {
    # The Tailscale mappings the new name needs. Each has Port, Target, Funnel and Present.
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$ServeStatusJson,
        [Parameter(Mandatory)][System.Collections.IDictionary]$Settings,
        [Parameter(Mandatory)][string]$OldHost,
        [Parameter(Mandatory)][string]$NewHost
    )

    $status = if ($ServeStatusJson.Trim()) { $ServeStatusJson | ConvertFrom-Json }
    $listen = if ($Settings['Gateway:ListenUrl']) { ($Settings['Gateway:ListenUrl'] -split ';')[0] } else { 'http://127.0.0.1:5180' }
    $admin = $Settings['Gateway:Admin:ListenUrl']
    $adminPort = if ($admin) { ([Uri]$admin).Port }

    $wanted = [ordered]@{ 443 = [pscustomobject]@{ Port = 443; Target = $listen.TrimEnd('/'); Funnel = $true; Present = $false } }
    if ($admin -and $Settings['Gateway:Admin:PublicUrl']) {
        $port = ([Uri]$Settings['Gateway:Admin:PublicUrl']).Port
        $wanted[[object]$port] = [pscustomobject]@{ Port = $port; Target = $admin.TrimEnd('/'); Funnel = $false; Present = $false }
    }
    # Anything else the old name served, such as other apps on this machine, moves to the new name as it was.
    if ($status.Web) {
        foreach ($entry in $status.Web.PSObject.Properties) {
            $hostName, $port = $entry.Name -split ':(?=\d+$)'
            $port = [int]$port
            $target = $entry.Value.Handlers.'/'.Proxy
            if ($hostName -ne $OldHost -or $wanted.Contains([object]$port) -or -not $target) { continue }
            # The admin explorer is never published, whatever the old mapping said.
            $public = [bool]$status.AllowFunnel.($entry.Name) -and -not ($adminPort -and $target -match ":$adminPort/?$")
            $wanted[[object]$port] = [pscustomobject]@{ Port = $port; Target = $target.TrimEnd('/'); Funnel = $public; Present = $false }
        }
    }
    foreach ($mapping in $wanted.Values) {
        $key = "${NewHost}:$($mapping.Port)"
        $target = $status.Web.$key.Handlers.'/'.Proxy
        $mapping.Present = [bool]($target -and $target.TrimEnd('/') -eq $mapping.Target -and [bool]$status.AllowFunnel.$key -eq $mapping.Funnel)
        $mapping
    }
}

function Set-TailscaleMapping($Mapping) {
    $verb = if ($Mapping.Funnel) { 'funnel' } else { 'serve' }
    $arguments = $verb, '--bg', "--https=$($Mapping.Port)", $Mapping.Target
    if ($IsLinux) { & sudo tailscale @arguments | Out-Null } else { & tailscale @arguments | Out-Null }
    if ($LASTEXITCODE -ne 0) {
        throw "'tailscale $($arguments -join ' ')' exited with code $LASTEXITCODE. Read the message above (Funnel and HTTPS certificates must be enabled for the tailnet)."
    }
}

function Get-InstalledPublicUrl([string]$ConfigFile) {
    # The address the installed service runs with, or $null when there is no readable settings file.
    $PSNativeCommandUseErrorActionPreference = $false
    try {
        $json = if ($IsLinux) { & sudo cat $ConfigFile 2>$null | Out-String } else { Get-Content -LiteralPath $ConfigFile -Raw -ErrorAction Stop }
        if ($json) { ($json | ConvertFrom-Json).Gateway.PublicUrl }
    } catch { $null }
}

function Invoke-GatewayInstall([hashtable]$Arguments) {
    $installer = if ($IsLinux) { 'linux/install-gateway-service.ps1' } else { 'install-gateway-service.ps1' }
    $global:LASTEXITCODE = 0
    & (Join-Path $PSScriptRoot $installer) -SkipPublish @Arguments
    if ($LASTEXITCODE -ne 0) { throw "scripts/$installer failed with exit code $LASTEXITCODE. Read its message above and fix the cause." }
}

function Get-OutsideChange {
    # The changes only a person can make, for the settings this household actually has.
    [CmdletBinding()]
    param([Parameter(Mandatory)][System.Collections.IDictionary]$Settings, [Parameter(Mandatory)][string]$Old, [Parameter(Mandatory)][string]$New)

    $has = { param($prefix) @($Settings.Keys | Where-Object { $_ -like "$prefix*" }).Count -gt 0 }
    if ($Settings['Gateway:Audience'] -eq "$New/mcp") {
        "Auth0, APIs: create an API with the identifier $New/mcp (an identifier cannot be edited), RS256, with offline access and the guardianeye:read and guardianeye:write permissions, and authorize the same applications as the old one. Delete the old API after sign-in works."
    } else {
        "Auth0, APIs: Gateway:Audience is not $New/mcp, so it was left as it is. MCP clients name $New/mcp when they sign in, so check that an API with that identifier exists."
    }
    if ($Settings['Gateway:Web:ClientId']) {
        "Auth0, web application: set the callback URL $New/web/signin-callback and the logout URL $New/ (docs/web-app.md)."
    }
    "MCP clients (Claude and others): remove the connector and add $New/mcp, then sign in."
    "Android app: under 'Server address' on the sign-in screen, enter $New and sign in. Set GATEWAY_ORIGIN and GATEWAY_AUDIENCE in mobile/.env before the next build."
    if (& $has 'GuardianEye:Google:') { "Google Cloud: set the OAuth redirect URI to the new GuardianEye:Google:RedirectUri value." }
    if (& $has 'GuardianEye:HealthSystems:') { "Health systems: change the redirect URI registered with each portal to the new GuardianEye:HealthSystems:RedirectUri value. Some portals need days to approve it." }
    if (& $has 'GuardianEye:Plaid:') { "Plaid: banks already linked keep the old webhook address, and Sailfold has no step that updates it. Remove and link them again. Update any redirect URI in the Plaid dashboard." }
    if (& $has 'GuardianEye:WebPush:') { "Web notifications: each member turns them on again in the web app at the new address." }
    "Webhook senders: replace the address in every inbound webhook URL (docs/webhooks.md)."
    "Links already sent (pet care shares, attachment links) keep the old address. Create them again."
    "Anything else that names the old address: bookmarks, scheduled health checks (-PublicHealthUrl), other apps' own settings on this machine (their .env files), and domain redirects to $Old."
}

function Invoke-SetGatewayAddress {
    [CmdletBinding()]
    param([string]$Address, [string]$OldAddress, [switch]$DryRun, [switch]$SkipInstall, [hashtable]$InstallArguments = @{}, [string]$ConfigDir)

    $ErrorActionPreference = 'Stop'
    $repo = Split-Path -Parent $PSScriptRoot
    $gateway = Join-Path $repo 'Sailfold.Gateway'
    if (-not $ConfigDir) { $ConfigDir = if ($IsLinux) { '/etc/guardianeye' } else { 'C:\ProgramData\GuardianEye' } }

    $node = Get-TailscaleName
    if (-not $Address) {
        if (-not $node) { throw 'No -Address was given and Tailscale did not report a name for this machine. Check that Tailscale is running and signed in, or pass -Address https://host.example.ts.net.' }
        $Address = "https://$node"
    }
    $new = ConvertTo-GatewayOrigin $Address
    $newHost = ([Uri]$new).Host
    if ($newHost.EndsWith('.ts.net') -and $node -and $newHost -ne $node) {
        throw "Tailscale calls this machine '$node', so it cannot serve '$newHost'. Rename the machine or tailnet first, or pass the matching address."
    }

    $settings = Read-ProjectSecrets $gateway
    if (-not $OldAddress) { $OldAddress = $settings['Gateway:PublicUrl'] }
    if (-not $OldAddress) { throw "Gateway:PublicUrl is not set in the Gateway's User Secrets, so there is no old address to replace. Run this as the user who set up the gateway, or finish docs/quickstart.md first." }
    $old = ConvertTo-GatewayOrigin $OldAddress
    $oldHost = ([Uri]$old).Host

    $changes = @(Get-AddressChange -RepoRoot $repo -OldHost $oldHost -NewHost $newHost)
    $writes = @($changes | Where-Object { -not $_.Manual })
    Write-SailfoldHost "==> Settings ($old to $new)"
    if (-not $writes.Count) { Write-SailfoldHost 'No setting holds another address. Nothing to write.' }
    foreach ($change in $writes) {
        Write-SailfoldHost "  $($change.Name): $($change.Key)"
        # Also updated in memory, so the plan and the list below describe the result, in a dry run too.
        if ($change.Project -eq $gateway) { $settings[$change.Key] = $change.Value }
        if ($DryRun) { continue }
        & dotnet user-secrets set $change.Key $change.Value --project $change.Project | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Could not save $($change.Key) for $($change.Name). Check .NET User Secrets access and run this script again; settings already written are kept." }
    }
    foreach ($change in @($changes | Where-Object Manual)) {
        Write-SailfoldWarning "$($change.Name): $($change.Key) names another machine on the old tailnet and was not changed. Correct it by hand if the tailnet was renamed."
    }

    # Once PublicUrl is written, a later run needs to be told the old address to find its mappings.
    $retry = "Then run this script again with -Address $new -OldAddress $old."

    if (-not $SkipInstall) {
        Write-SailfoldHost '==> Installed gateway service'
        $configFile = Join-Path $ConfigDir 'gateway.settings.json'
        if ((Get-InstalledPublicUrl $configFile) -eq $settings['Gateway:PublicUrl']) {
            Write-SailfoldHost 'Already uses the new address.'
        } elseif ($DryRun) {
            Write-SailfoldHost 'Would re-run the installer with -SkipPublish.'
        } else {
            $arguments = @{} + $InstallArguments
            if ($PSBoundParameters.ContainsKey('ConfigDir')) { $arguments.ConfigDir = $ConfigDir }
            try { Invoke-GatewayInstall $arguments } catch { throw "$($_.Exception.Message) $retry" }
        }
    }

    Write-SailfoldHost '==> Tailscale mappings'
    if (-not (Get-Command tailscale -ErrorAction SilentlyContinue)) { throw 'tailscale was not found on PATH, so the mappings were not changed. Install or start Tailscale and run this script again.' }
    $serve = & tailscale serve status --json | Out-String
    if ($LASTEXITCODE -ne 0) { throw "'tailscale serve status --json' failed with exit code $LASTEXITCODE. Check the Tailscale service and run this script again." }
    foreach ($mapping in @(Get-MappingPlan -ServeStatusJson $serve -Settings $settings -OldHost $oldHost -NewHost $newHost)) {
        $kind = if ($mapping.Funnel) { 'public (Funnel)' } else { 'tailnet only (serve)' }
        $line = "  port $($mapping.Port) to $($mapping.Target), $kind"
        if ($mapping.Present) { Write-SailfoldHost "$line`: already set" ; continue }
        if ($DryRun) { Write-SailfoldHost "$line`: would be set"; continue }
        try { Set-TailscaleMapping $mapping } catch { throw "$($_.Exception.Message) $retry" }
        Write-SailfoldHost "$line`: set"
    }

    Write-SailfoldHost '==> Do these yourself; no script can'
    foreach ($line in Get-OutsideChange -Settings $settings -Old $old -New $new) { Write-SailfoldHost "  - $line" }
    if ($DryRun) { Write-SailfoldHost 'Dry run: nothing was changed.' }
}

if ($MyInvocation.InvocationName -ne '.') { Invoke-SetGatewayAddress @PSBoundParameters }
