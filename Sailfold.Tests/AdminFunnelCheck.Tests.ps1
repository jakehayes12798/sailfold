# Checks scripts/check-admin-funnel.ps1 against synthetic Tailscale serve status.
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '../scripts/check-admin-funnel.ps1'
$siteName = 'host.example.ts.net'

function Get-Status($funnelPort, $funnelTarget) {
    @{
        TCP         = @{ '443' = @{ HTTPS = $true }; '8443' = @{ HTTPS = $true } }
        Web         = @{
            "${siteName}:$funnelPort" = @{ Handlers = @{ '/' = @{ Proxy = $funnelTarget } } }
            "${siteName}:9443"        = @{ Handlers = @{ '/' = @{ Proxy = 'http://127.0.0.1:5181' } } }
        }
        AllowFunnel = @{ "${siteName}:$funnelPort" = $true }
    } | ConvertTo-Json -Depth 8
}

& $script -ServeStatusJson (Get-Status 443 'http://127.0.0.1:5180')
& $script -ServeStatusJson ''
foreach ($json in (Get-Status 8443 'http://127.0.0.1:5181'), (@{ Foreground = @{ one = (Get-Status 443 'http://127.0.0.1:5181' | ConvertFrom-Json) } } | ConvertTo-Json -Depth 10), 'not json') {
    $refused = $false
    try { & $script -ServeStatusJson $json } catch { $refused = $true }
    if (-not $refused) { throw 'The check accepted a Funnel mapping to the admin port, or unreadable status.' }
}
'Admin Funnel checks passed.'
