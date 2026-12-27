<#
.SYNOPSIS
  Fails when Tailscale Funnel maps the admin database explorer's port (ADR-0006). Funnel is public, so it must never reach it.
.PARAMETER AdminPort
  The port of Gateway:Admin:ListenUrl.
.PARAMETER ServeStatusJson
  The output of 'tailscale serve status --json'. Read from Tailscale when omitted.
#>
[CmdletBinding()]
param(
    [ValidateRange(1, 65535)][int]$AdminPort = 5181,
    [string]$ServeStatusJson
)

$ErrorActionPreference = 'Stop'

if (-not $PSBoundParameters.ContainsKey('ServeStatusJson')) {
    if (-not (Get-Command tailscale -ErrorAction SilentlyContinue)) { throw 'tailscale was not found on PATH, so Funnel could not be checked. Run this on the Gateway host with Tailscale installed.' }
    $ServeStatusJson = & tailscale serve status --json | Out-String
    if ($LASTEXITCODE -ne 0) { throw "'tailscale serve status --json' failed with exit code $LASTEXITCODE, so Funnel could not be checked. Check the Tailscale service." }
}
if (-not $ServeStatusJson.Trim()) { return }
try { $status = $ServeStatusJson | ConvertFrom-Json } catch { throw 'Tailscale returned serve status that is not JSON, so Funnel could not be checked. Run tailscale serve status --json.' }

# Foreground sessions carry their own copy of the same settings.
$configs = @($status) + @($status.Foreground.PSObject.Properties.Value)
foreach ($config in $configs) {
    $public = @($config.AllowFunnel.PSObject.Properties | Where-Object Value | ForEach-Object Name)
    foreach ($hostPort in $public) {
        $port = ($hostPort -split ':')[-1]
        $targets = @($config.Web.$hostPort.Handlers.PSObject.Properties.Value.Proxy) + @($config.TCP.$port.TCPForward)
        foreach ($target in $targets | Where-Object { $_ }) {
            if ($target -match ":$AdminPort(/|$)" -or $target -eq "$AdminPort") {
                throw "Tailscale Funnel exposes the admin explorer: public port $port forwards to local port $AdminPort. Turn that mapping off with 'tailscale funnel --https=$port off', then serve it to the tailnet only with 'tailscale serve --bg --https=8443 $AdminPort'."
            }
        }
    }
}
