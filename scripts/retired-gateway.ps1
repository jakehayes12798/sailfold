# What both gateway installers refuse from before the Sailfold rename. Dot-sourced by install-gateway-service.ps1 and
# gateway-settings.ps1, and by the tests. Nothing here changes anything or prints a setting's value.

# Compatibility: the settings from before the rename are not copied to the service, so an install that went on would drop
# them silently. Losing the document encryption key setting would start a service that stores new files unencrypted.
function Assert-NoRetiredSetting([hashtable]$Secrets) {
    $retired = @($Secrets.Keys | Where-Object { $_ -like 'GuardianEye:*' } | Sort-Object)
    if ($retired.Count) {
        throw "Gateway User Secrets still use names from before the rename, which the service would not receive: $($retired -join ', '). Nothing was changed. Rename each 'GuardianEye:' key to 'Sailfold:' and keep its value, except the database secret id, which you remove (docs/rename-to-sailfold.md), then run this again."
    }
}

# Compatibility: the service from before the rename listens on the same port and would answer the health check of a new install.
function Assert-RetiredGatewayServiceRemoved([switch]$Uninstall) {
    if ($Uninstall) { return }
    if (Get-Service 'GuardianEyeGateway' -ErrorAction SilentlyContinue) {
        throw "The old 'GuardianEyeGateway' service is still installed, and it uses the same port as 'SailfoldGateway'. Nothing was changed. Remove it with 'sc.exe stop GuardianEyeGateway' and 'sc.exe delete GuardianEyeGateway' from an elevated window (docs/rename-to-sailfold.md), then run this again."
    }
}
