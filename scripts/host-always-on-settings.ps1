# The always-on settings of a Windows host. Dot-sourced by set-host-always-on.ps1 and its test, which have already
# dot-sourced sailfold-console.ps1. It dot-sources the other helpers it needs.

. (Join-Path $PSScriptRoot 'elevation.ps1')
. (Join-Path $PSScriptRoot 'postgres-service.ps1')

$script:SailfoldUpdateUx = 'HKLM:\SOFTWARE\Microsoft\WindowsUpdate\UX\Settings'
$script:SailfoldUpdatePolicy = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate'
$script:SailfoldTailscalePolicy = 'HKLM:\SOFTWARE\Policies\Tailscale'

function Get-SailfoldRegistryValue([string]$Path, [string]$Name) {
    <#
    .SYNOPSIS
      Returns a registry value, or $null when the key or value does not exist.
    #>
    $key = Get-ItemProperty -Path $Path -Name $Name -ErrorAction SilentlyContinue
    if ($key) { $key.$Name }
}

function Get-SailfoldAcTimeout([string]$Setting) {
    <#
    .SYNOPSIS
      Returns the active power plan's timeout on AC power, in seconds, for STANDBYIDLE or HIBERNATEIDLE.
    #>
    $output = @(powercfg /qh SCHEME_CURRENT SUB_SLEEP $Setting)
    # powercfg's labels are translated, but the current AC and DC values are always the last two hex numbers.
    $values = @([regex]::Matches(($output -join "`n"), '0x[0-9a-fA-F]{8}') | ForEach-Object { $_.Value })
    if ($LASTEXITCODE -ne 0 -or $values.Count -lt 2) {
        throw "powercfg could not read $Setting of the active power plan (exit $LASTEXITCODE). Run 'powercfg /qh SCHEME_CURRENT SUB_SLEEP $Setting' to see why."
    }
    [Convert]::ToInt64($values[$values.Count - 2], 16)
}

function Test-SailfoldRestartOnFailure([byte[]]$FailureActions) {
    <#
    .SYNOPSIS
      Returns whether a service's FailureActions registry value restarts it after its first and second failure.
    #>
    # SERVICE_FAILURE_ACTIONS as stored: reset period, two unused pointers, action count, pointer, then (type, delay) pairs.
    if (-not $FailureActions -or $FailureActions.Length -lt 28) { return $false }
    $count = [Math]::Min([BitConverter]::ToUInt32($FailureActions, 12), [Math]::Floor(($FailureActions.Length - 20) / 8))
    if ($count -lt 1) { return $false }
    # Windows repeats the last action for later failures, so a single restart action covers the second failure too.
    foreach ($index in 0, [Math]::Min(1, $count - 1)) {
        if ([BitConverter]::ToUInt32($FailureActions, 20 + 8 * $index) -ne 1) { return $false }
    }
    $true
}

function Get-SailfoldTailscale {
    <#
    .SYNOPSIS
      Returns the tailscale command: the one on PATH, or the one in its default install folder.
    #>
    $command = Get-Command tailscale -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($command) { return 'tailscale' }
    $installed = Join-Path "$env:ProgramFiles" 'Tailscale\tailscale.exe'
    if (Test-Path -LiteralPath $installed) { return $installed }
    throw 'The tailscale command was not found on PATH or in Program Files. Install Tailscale, then run this again.'
}

function Invoke-SailfoldSetting {
    <#
    .SYNOPSIS
      Checks one setting, applies it when asked and possible, checks it again, and returns the result.
    .PARAMETER Item
      The name of the setting in the report.
    .PARAMETER Probe
      Returns nothing when the setting is right, and otherwise a sentence saying what is wrong.
    .PARAMETER Fix
      Applies the setting. Omit it for a setting this script only reports.
    .PARAMETER NextStep
      What to do when the setting stays wrong.
    #>
    param([string]$Item, [scriptblock]$Probe, [scriptblock]$Fix, [string]$NextStep, [bool]$Apply)

    $status = 'OK'
    try {
        $problem = & $Probe
        if ($problem -and $Apply -and $Fix) {
            $null = & $Fix
            $status = 'Applied'
            $problem = & $Probe
        }
    } catch {
        $problem = $_.Exception.Message
    }
    if ($problem) { return [pscustomobject]@{ Item = $Item; Status = 'Failed'; Detail = "$problem $NextStep" } }
    [pscustomobject]@{ Item = $Item; Status = $status; Detail = '' }
}

function Invoke-SailfoldServiceSettings([string]$Name, [bool]$Apply, [bool]$CanFix, [string]$NextStep) {
    <#
    .SYNOPSIS
      Returns the results for a service: it starts automatically, restarts after a failure and is running.
    #>
    $find = {
        $service = Get-Service -Name $Name -ErrorAction SilentlyContinue
        if (-not $service) { throw "The service '$Name' is not installed." }
        $service
    }
    $settings = @(
        @{
            Item = "$Name starts automatically"
            Probe = { $type = "$((& $find).StartType)"; if ($type -ne 'Automatic') { "Its start type is $type." } }
            Fix = { Set-Service -Name $Name -StartupType Automatic -ErrorAction Stop }
        }
        @{
            Item = "$Name restarts after a failure"
            Probe = {
                $null = & $find
                $actions = Get-SailfoldRegistryValue "HKLM:\SYSTEM\CurrentControlSet\Services\$Name" 'FailureActions'
                if (-not (Test-SailfoldRestartOnFailure $actions)) { 'It does not restart after both its first and second failure.' }
            }
            Fix = {
                sc.exe failure $Name reset= 86400 actions= restart/5000/restart/5000/restart/60000 | Out-Null
                if ($LASTEXITCODE -ne 0) { throw "sc.exe could not set the failure actions of '$Name' (exit $LASTEXITCODE)." }
            }
        }
        @{
            Item = "$Name is running"
            Probe = { $state = "$((& $find).Status)"; if ($state -ne 'Running') { "It is $state." } }
            Fix = { Start-Service -Name $Name -ErrorAction Stop }
        }
    )
    foreach ($setting in $settings) {
        $fix = if ($CanFix) { $setting.Fix }
        Invoke-SailfoldSetting -Item $setting.Item -Probe $setting.Probe -Fix $fix -NextStep $NextStep -Apply $Apply
    }
}

function Invoke-SailfoldAlwaysOn {
    <#
    .SYNOPSIS
      Checks the always-on settings of this Windows host and, with -Apply, sets the ones that are wrong.
    .PARAMETER Apply
      Change the settings that are wrong. Needs an elevated session.
    .PARAMETER ActiveHoursStart
      The hour (0 to 23) Windows Update active hours start.
    .PARAMETER ActiveHoursEnd
      The hour (0 to 23) they end. Active hours may span at most 18 hours and may pass midnight.
    .PARAMETER PostgresService
      The PostgreSQL service the gateway uses. Needed only when it cannot be told from the gateway service.
    .OUTPUTS
      One object per setting with Item, Status (OK, Applied or Failed) and Detail.
    #>
    [CmdletBinding()]
    param(
        [switch]$Apply,
        [int]$ActiveHoursStart = 6,
        [int]$ActiveHoursEnd = 0,
        [string]$PostgresService
    )

    $length = ($ActiveHoursEnd - $ActiveHoursStart + 24) % 24
    if ($ActiveHoursStart -lt 0 -or $ActiveHoursStart -gt 23 -or $ActiveHoursEnd -lt 0 -or $ActiveHoursEnd -gt 23 -or $length -lt 1 -or $length -gt 18) {
        throw "Active hours from $ActiveHoursStart to $ActiveHoursEnd are not allowed: each hour is 0 to 23 and Windows accepts a span of 1 to 18 hours. Pass other -ActiveHoursStart and -ActiveHoursEnd values."
    }
    if ($Apply -and -not (Test-SailfoldAdmin)) {
        throw 'Changing these settings needs an elevated (Run as administrator) PowerShell prompt. Open one and run this again, or leave out -Apply to only check.'
    }
    $change = [bool]$Apply

    foreach ($timeout in @(
            @{ Item = 'No sleep on AC power'; Setting = 'STANDBYIDLE'; Name = 'standby-timeout-ac' }
            @{ Item = 'No hibernation on AC power'; Setting = 'HIBERNATEIDLE'; Name = 'hibernate-timeout-ac' })) {
        Invoke-SailfoldSetting -Item $timeout.Item -Apply $change -NextStep "Run elevated: powercfg /change $($timeout.Name) 0" `
            -Probe { $seconds = Get-SailfoldAcTimeout $timeout.Setting; if ($seconds -ne 0) { "The active power plan does this after $seconds seconds." } } `
            -Fix {
                powercfg /change $timeout.Name 0 | Out-Null
                if ($LASTEXITCODE -ne 0) { throw "powercfg /change $($timeout.Name) 0 failed (exit $LASTEXITCODE)." }
            }
    }

    # The gateway installer makes the gateway depend on the PostgreSQL service in use, so that answer comes first.
    $postgres = $PostgresService
    if (-not $postgres) {
        $gateway = Get-Service -Name SailfoldGateway -ErrorAction SilentlyContinue
        $postgres = @($gateway.ServicesDependedOn | ForEach-Object { $_.Name } | Where-Object { $_ -like 'postgresql*' })[0]
    }
    $installed = @(Get-Service -Name 'postgresql*' -ErrorAction SilentlyContinue | ForEach-Object { $_.Name })
    if (-not $postgres) { $postgres = Select-SailfoldPostgresService -ServiceName $installed }
    if ($postgres) {
        Invoke-SailfoldServiceSettings -Name $postgres -Apply $change -CanFix $true -NextStep "Set it in services.msc on the '$postgres' service, or run this elevated with -Apply."
    } else {
        $found = if ($installed) { $installed -join ', ' } else { 'none' }
        [pscustomobject]@{ Item = 'PostgreSQL service'; Status = 'Failed'; Detail = "The PostgreSQL service in use could not be told (installed: $found). Install PostgreSQL, or pass -PostgresService with the name of the one the gateway uses." }
    }

    Invoke-SailfoldServiceSettings -Name 'Tailscale' -Apply $change -CanFix $true -NextStep "Set it in services.msc on the 'Tailscale' service, or run this elevated with -Apply."
    # The gateway installer owns this service's settings, so they are only reported.
    Invoke-SailfoldServiceSettings -Name 'SailfoldGateway' -Apply $change -CanFix $false -NextStep 'Run .\scripts\install-gateway-service.ps1 -SkipPublish from an elevated prompt.'

    $policy = Get-SailfoldRegistryValue $script:SailfoldTailscalePolicy 'UnattendedMode'
    $unattendedFix = if ($policy -ne 'never') {
        {
            $tailscale = Get-SailfoldTailscale
            & $tailscale set --unattended=true | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "'tailscale set --unattended=true' failed (exit $LASTEXITCODE). Sign in to Tailscale first." }
        }
    }
    Invoke-SailfoldSetting -Item 'Tailscale runs unattended' -Apply $change -Fix $unattendedFix `
        -NextStep "Turn on 'Run unattended' in the Tailscale tray menu under Preferences, or run: tailscale set --unattended=true" `
        -Probe {
            if ($policy -eq 'always') { return }
            if ($policy -eq 'never') { return "The policy UnattendedMode under $script:SailfoldTailscalePolicy forbids it." }
            $tailscale = Get-SailfoldTailscale
            # The preferences hold account details, so their text is never shown.
            $json = @(& $tailscale debug prefs) -join "`n"
            if ($LASTEXITCODE -ne 0) { throw "'tailscale debug prefs' failed (exit $LASTEXITCODE), so this could not be checked." }
            try { $prefs = $json | ConvertFrom-Json } catch { throw "'tailscale debug prefs' did not return JSON, so this could not be checked." }
            # Tailscale leaves ForceDaemon out when it is off. WantRunning is always there, which shows these are preferences.
            if (-not $prefs.PSObject.Properties['WantRunning']) { throw "'tailscale debug prefs' returned no preferences, so this could not be checked." }
            if (-not $prefs.ForceDaemon) { 'It disconnects when nobody is signed in to Windows.' }
        }

    $hours = "Windows Update active hours are $('{0:00}:00 to {1:00}:00' -f $ActiveHoursStart, $ActiveHoursEnd)"
    if ((Get-SailfoldRegistryValue $script:SailfoldUpdatePolicy 'SetActiveHours') -eq 1) {
        Invoke-SailfoldSetting -Item $hours -Apply $change -NextStep "A policy sets active hours on this PC, so change it in Group Policy, or pass its hours as -ActiveHoursStart and -ActiveHoursEnd." `
            -Probe {
                $start = Get-SailfoldRegistryValue $script:SailfoldUpdatePolicy 'ActiveHoursStart'
                $end = Get-SailfoldRegistryValue $script:SailfoldUpdatePolicy 'ActiveHoursEnd'
                if ($start -ne $ActiveHoursStart -or $end -ne $ActiveHoursEnd) { "The policy sets them from '$start' to '$end'." }
            }
        return
    }
    Invoke-SailfoldSetting -Item $hours -Apply $change -NextStep 'Set them in Settings, Windows Update, Advanced options, Active hours (choose Manually).' `
        -Probe {
            $start = Get-SailfoldRegistryValue $script:SailfoldUpdateUx 'ActiveHoursStart'
            $end = Get-SailfoldRegistryValue $script:SailfoldUpdateUx 'ActiveHoursEnd'
            $smart = Get-SailfoldRegistryValue $script:SailfoldUpdateUx 'SmartActiveHoursState'
            if ($start -ne $ActiveHoursStart -or $end -ne $ActiveHoursEnd) { "They are set from '$start' to '$end'." }
            elseif ($null -eq $smart -or $smart -ne 0) { 'Windows may adjust them by itself.' }
        } `
        -Fix {
            foreach ($value in @{ ActiveHoursStart = $ActiveHoursStart; ActiveHoursEnd = $ActiveHoursEnd; SmartActiveHoursState = 0 }.GetEnumerator()) {
                Set-ItemProperty -Path $script:SailfoldUpdateUx -Name $value.Key -Value $value.Value -Type DWord -ErrorAction Stop
            }
        }
}
