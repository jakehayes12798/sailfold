# Checks scripts/set-gateway-address.ps1 against synthetic User Secrets and Tailscale status. Changes nothing on this computer.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../scripts/set-gateway-address.ps1')

$old = 'https://old.tail-one.ts.net'
$new = 'https://new.tail-two.ts.net'
$script:node = 'new.tail-two.ts.net'
$script:secrets = @{}
$script:writes = [Collections.Generic.List[string]]::new()
$script:commands = [Collections.Generic.List[string]]::new()
$script:installs = 0
$script:installed = $old
$script:web = [ordered]@{}
$script:funnel = [ordered]@{}
$script:output = [Collections.Generic.List[string]]::new()

function Reset-Scenario {
    $script:writes.Clear(); $script:commands.Clear(); $script:installs = 0; $script:installed = $old
    $script:secrets = @{
        'Sailfold.Gateway' = [ordered]@{
            'Gateway:PublicUrl' = $old
            'Gateway:Audience' = "$old/mcp"
            'Gateway:Admin:ListenUrl' = 'http://127.0.0.1:5181'
            'Gateway:Admin:PublicUrl' = "${old}:8443"
            'Gateway:Web:ClientId' = 'synthetic-client'
            'Sailfold:HealthSystems:RedirectUri' = "$old/health-systems/callback"
            'Sailfold:SmartHome:AllowedOrigins:0' = 'http://hub.tail-one.ts.net:8123'
        }
        'Sailfold.Lens.Health' = [ordered]@{ 'Sailfold:HealthSystems:RedirectUri' = "$old/health-systems/callback" }
    }
    $script:web = [ordered]@{}
    $script:funnel = [ordered]@{}
    foreach ($item in @(443, 'http://127.0.0.1:5180', $true), @(8443, 'http://127.0.0.1:5181', $false), @(10000, 'http://127.0.0.1:9000', $false)) {
        $script:web["old.tail-one.ts.net:$($item[0])"] = @{ Handlers = @{ '/' = @{ Proxy = $item[1] } } }
        if ($item[2]) { $script:funnel["old.tail-one.ts.net:$($item[0])"] = $true }
    }
}

function dotnet {
    $global:LASTEXITCODE = 0
    $project = Split-Path -Leaf $args[[Array]::IndexOf($args, '--project') + 1]
    if ($args[1] -eq 'list') {
        if ($script:secrets[$project]) { foreach ($item in $script:secrets[$project].GetEnumerator()) { "$($item.Key) = $($item.Value)" } }
    } elseif ($args[1] -eq 'set') {
        $script:secrets[$project][$args[2]] = $args[3]
        $script:writes.Add("$project $($args[2])")
    } else { throw 'Test refused to run an unexpected dotnet command.' }
}

function tailscale {
    $global:LASTEXITCODE = 0
    if ($args[0] -eq 'status') { return (@{ Self = @{ DNSName = "$script:node." } } | ConvertTo-Json) }
    if ($args[1] -eq 'status') { return (@{ Web = $script:web; AllowFunnel = $script:funnel } | ConvertTo-Json -Depth 6) }
    $script:commands.Add($args -join ' ')
    $key = "$($script:node):$($args[2] -replace '^--https=', '')"
    $script:web[$key] = @{ Handlers = @{ '/' = @{ Proxy = $args[3] } } }
    if ($args[0] -eq 'funnel') { $script:funnel[$key] = $true }
}
function sudo { $command, $rest = $args; & $command @rest }

# The installer and the installed settings file are replaced; the real ones need elevation.
function Invoke-GatewayInstall($Arguments) { $script:installs++; $script:installed = $script:secrets['Sailfold.Gateway']['Gateway:PublicUrl'] }
function Get-InstalledPublicUrl($ConfigFile) { $script:installed }
function Write-Host { $script:output.Add(($args -join ' ')) }

function Assert-Address($Condition, $Message) { if (-not $Condition) { throw "$Message`n$($script:output -join "`n")" } }

# --== A dry run changes nothing ==-- #
Reset-Scenario
Invoke-SetGatewayAddress -Address $new -DryRun
Assert-Address (-not $script:writes.Count -and -not $script:commands.Count -and -not $script:installs) 'A dry run changed something.'

# --== A changed address ==-- #
$script:output.Clear()
Invoke-SetGatewayAddress -WarningVariable warnings -WarningAction SilentlyContinue
$gateway = $script:secrets['Sailfold.Gateway']
Assert-Address ($gateway['Gateway:PublicUrl'] -ceq $new) 'PublicUrl was not changed.'
Assert-Address ($gateway['Gateway:Audience'] -ceq "$new/mcp") 'Audience was not changed.'
Assert-Address ($gateway['Gateway:Admin:PublicUrl'] -ceq "${new}:8443") 'The admin address lost its port.'
Assert-Address ($gateway['Sailfold:HealthSystems:RedirectUri'] -ceq "$new/health-systems/callback") 'The redirect path was not kept.'
Assert-Address ($script:secrets['Sailfold.Lens.Health']['Sailfold:HealthSystems:RedirectUri'] -ceq "$new/health-systems/callback") 'A Lens setting kept the old address.'
Assert-Address ($script:writes[-1] -ceq 'Sailfold.Gateway Gateway:PublicUrl') 'PublicUrl must be written last, so a partial run can be repeated.'
Assert-Address ($gateway['Sailfold:SmartHome:AllowedOrigins:0'] -ceq 'http://hub.tail-one.ts.net:8123') 'Another machine was rewritten.'
Assert-Address ("$warnings" -like '*SmartHome:AllowedOrigins:0*old tailnet*') 'Another machine on the old tailnet was not reported.'
Assert-Address ($script:installs -eq 1) 'The service was not updated.'
Assert-Address (($script:commands -join ';') -ceq 'funnel --bg --https=443 http://127.0.0.1:5180;serve --bg --https=8443 http://127.0.0.1:5181;serve --bg --https=10000 http://127.0.0.1:9000') "Unexpected mappings: $($script:commands -join ';')"
$printed = $script:output -join "`n"
foreach ($expected in "$new/mcp", "$new/web/signin-callback", 'Server address', 'redirect URI registered') {
    Assert-Address ($printed.Contains($expected)) "The list of outside changes does not mention '$expected'."
}

# --== A repeated run changes nothing ==-- #
$script:writes.Clear(); $script:commands.Clear(); $script:installs = 0
Invoke-SetGatewayAddress -Address $new
Assert-Address (-not $script:writes.Count -and -not $script:commands.Count -and -not $script:installs) 'A repeated run changed something.'

# --== A run that stopped before PublicUrl finishes on the next run ==-- #
Reset-Scenario
$script:secrets['Sailfold.Gateway']['Gateway:Audience'] = "$new/mcp"
Invoke-SetGatewayAddress -Address $new -WarningAction SilentlyContinue
Assert-Address ($script:secrets['Sailfold.Gateway']['Gateway:PublicUrl'] -ceq $new) 'The repeated run did not finish.'

# --== A fixed audience is left alone ==-- #
Reset-Scenario
$script:secrets['Sailfold.Gateway']['Gateway:Audience'] = 'guardianeye-mcp'
$script:output.Clear()
Invoke-SetGatewayAddress -Address $new -WarningAction SilentlyContinue
Assert-Address ($script:secrets['Sailfold.Gateway']['Gateway:Audience'] -ceq 'guardianeye-mcp') 'A fixed audience was rewritten.'
Assert-Address (($script:output -join "`n").Contains('was left as it is')) 'The fixed audience was not explained.'
Assert-Address (($script:output -join "`n").Contains('build and install the app again')) 'A fixed audience did not say the app needs a new build.'

# --== A failed mapping says how to finish ==-- #
Reset-Scenario
function Set-TailscaleMapping($Mapping) { throw 'Synthetic Funnel refusal.' }
$message = try { Invoke-SetGatewayAddress -Address $new -WarningAction SilentlyContinue; '' } catch { $_.Exception.Message }
Assert-Address ($message -like "Synthetic Funnel refusal.*-OldAddress $old*") "A failed mapping gave '$message'."

# --== The admin port is never published ==-- #
$plan = @(Get-MappingPlan -OldHost 'old.tail-one.ts.net' -NewHost 'new.tail-two.ts.net' -Settings @{ 'Gateway:Admin:ListenUrl' = 'http://127.0.0.1:5181' } -ServeStatusJson (
    @{ Web = @{ 'old.tail-one.ts.net:10000' = @{ Handlers = @{ '/' = @{ Proxy = 'http://127.0.0.1:5181' } } } }; AllowFunnel = @{ 'old.tail-one.ts.net:10000' = $true } } | ConvertTo-Json -Depth 6))
Assert-Address (-not ($plan | Where-Object Port -eq 10000).Funnel) 'A Funnel mapping to the admin port was copied.'

# --== Each rejected address, with its message ==-- #
Reset-Scenario
foreach ($case in @(
        @('new.tail-two.ts.net', '*not a full URL*'),
        @('http://new.tail-two.ts.net', '*only published over HTTPS*'),
        @('https://someone@new.tail-two.ts.net', '*user name or password*'),
        @('https://new.tail-two.ts.net/mcp', '*path, query or fragment*'),
        @('https://new.tail-two.ts.net?x=1', '*path, query or fragment*'),
        @('https://new.tail-two.ts.net:8443', '*port 8443*'),
        @('https://localhost', '*this computer only*'),
        @('https://192.0.2.10', '*IP address*'),
        @('https://other.tail-two.ts.net', "*calls this machine 'new.tail-two.ts.net'*"))) {
    $message = try { Invoke-SetGatewayAddress -Address $case[0]; '' } catch { $_.Exception.Message }
    Assert-Address ($message -like $case[1]) "'$($case[0])' gave '$message' instead of $($case[1])."
}
Assert-Address (-not $script:writes.Count -and -not $script:commands.Count) 'A rejected address still changed something.'

'Gateway address script checks passed.' | Out-Default
