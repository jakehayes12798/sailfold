# Self-test for host-always-on-settings.ps1. Needs no elevation and changes nothing: every system command it would use
# (powercfg, sc.exe, tailscale, the service and registry cmdlets) is replaced by a stand-in over a pretend PC.
# Run: powershell -NoProfile -File Sailfold.Tests\HostAlwaysOn.Tests.ps1   (and again with pwsh)
$scripts = (Resolve-Path (Join-Path $PSScriptRoot '../scripts')).Path
. (Join-Path $scripts 'sailfold-console.ps1')
$ErrorActionPreference = 'Stop'
. (Join-Path $scripts 'host-always-on-settings.ps1')

function Assert-True([bool]$Condition, [string]$Message) { if (-not $Condition) { throw "Assertion failed: $Message" } }

function New-FailureActions([int[]]$Types) {
    $bytes = New-Object Collections.Generic.List[byte]
    foreach ($number in @(86400, 0, 0, $Types.Count, 20)) { $bytes.AddRange([BitConverter]::GetBytes([uint32]$number)) }
    foreach ($type in $Types) { $bytes.AddRange([BitConverter]::GetBytes([uint32]$type)); $bytes.AddRange([BitConverter]::GetBytes([uint32]5000)) }
    , $bytes.ToArray()
}

# A PC with everything wrong, or with everything right. One table, changed in place, so the stand-ins also find it when the
# script under test runs in a scope of its own.
$pc = @{}
function Reset-Pc([switch]$Right) {
    $pc.changes = New-Object Collections.Generic.List[string]
    $pc.power = @{ STANDBYIDLE = 1800; HIBERNATEIDLE = 3600 }
    $pc.services = @{}
    foreach ($name in 'postgresql-x64-17', 'postgresql-x64-18', 'Tailscale', 'SailfoldGateway') {
        $pc.services[$name] = [pscustomobject]@{ Name = $name; StartType = 'Manual'; Status = 'Stopped'; ServicesDependedOn = @() }
    }
    $pc.services.SailfoldGateway.ServicesDependedOn = @([pscustomobject]@{ Name = 'postgresql-x64-18' })
    $pc.registry = @{}
    $pc.prefs = '{"WantRunning":true,"Config":{"UserProfile":{"LoginName":"synthetic@example.invalid"}}}'
    $pc.failing = @()
    if ($Right) {
        $pc.power.STANDBYIDLE = 0; $pc.power.HIBERNATEIDLE = 0
        foreach ($service in $pc.services.Values) {
            $service.StartType = 'Automatic'; $service.Status = 'Running'
            $pc.registry["HKLM:\SYSTEM\CurrentControlSet\Services\$($service.Name)|FailureActions"] = New-FailureActions 1, 1, 1
        }
        $pc.prefs = '{"WantRunning":true,"ForceDaemon":true}'
        $ux = 'HKLM:\SOFTWARE\Microsoft\WindowsUpdate\UX\Settings'
        $pc.registry["$ux|ActiveHoursStart"] = 6; $pc.registry["$ux|ActiveHoursEnd"] = 0; $pc.registry["$ux|SmartActiveHoursState"] = 0
    }
}

# --== Stand-ins ==-- #
function Test-SailfoldAdmin { $pc.elevated }
function powercfg {
    if ($args[0] -eq '/qh') {
        '    Minimum Possible Setting: 0x00000000'; '      Maximum Possible Setting: 0xffffffff'; '      Possible Settings increment: 0x00000001'
        "    Current AC Power Setting Index: 0x{0:x8}" -f $pc.power[$args[3]]
        '    Current DC Power Setting Index: 0x00000384'
    } else {
        $pc.changes.Add("powercfg $($args -join ' ')")
        if ('powercfg' -notin $pc.failing) { $pc.power[$(if ($args[1] -eq 'standby-timeout-ac') { 'STANDBYIDLE' } else { 'HIBERNATEIDLE' })] = 0 }
    }
    $global:LASTEXITCODE = if ($args[0] -ne '/qh' -and 'powercfg' -in $pc.failing) { 1 } else { 0 }
}
function sc.exe {
    $pc.changes.Add("sc.exe $($args -join ' ')")
    $pc.registry["HKLM:\SYSTEM\CurrentControlSet\Services\$($args[1])|FailureActions"] = New-FailureActions 1, 1, 1
    $global:LASTEXITCODE = 0
}
function tailscale {
    if ($args[0] -eq 'set') { $pc.changes.Add("tailscale $($args -join ' ')"); $pc.prefs = '{"WantRunning":true,"ForceDaemon":true}' } else { $pc.prefs }
    $global:LASTEXITCODE = 0
}
function Get-Service {
    param([string]$Name)
    @($pc.services.Values | Where-Object { $_.Name -like $Name } | Sort-Object Name)
}
function Set-Service { param([string]$Name, [string]$StartupType) $pc.changes.Add("Set-Service $Name $StartupType"); $pc.services[$Name].StartType = $StartupType }
function Start-Service { param([string]$Name) $pc.changes.Add("Start-Service $Name"); $pc.services[$Name].Status = 'Running' }
function Get-ItemProperty {
    param([string]$Path, [string]$Name)
    if ($pc.registry.ContainsKey("$Path|$Name")) { [pscustomobject]@{ $Name = $pc.registry["$Path|$Name"] } }
}
function Set-ItemProperty { param([string]$Path, [string]$Name, $Value, [string]$Type) $pc.changes.Add("Set-ItemProperty $Name $Value $Type"); $pc.registry["$Path|$Name"] = $Value }

function Get-Result($Results, [string]$Item) {
    $match = @($Results | Where-Object Item -like $Item)
    Assert-True ($match.Count -eq 1) "exactly one result for '$Item', got $($match.Count): $($Results.Item -join '; ')"
    $match[0]
}

# --== Check only: everything wrong is reported and nothing is changed ==-- #
$pc.elevated = $false
Reset-Pc
$results = @(Invoke-SailfoldAlwaysOn)
Assert-True ($pc.changes.Count -eq 0) "checking changes nothing: $($pc.changes -join '; ')"
Assert-True ($results.Count -eq 13 -and @($results | Where-Object Status -ne 'Failed').Count -eq 0) "all 13 items fail: $($results | Out-String)"
Assert-True ((Get-Result $results 'No sleep on AC power').Detail -like '*1800 seconds*powercfg /change standby-timeout-ac 0') 'the sleep failure names the value and the command'
Assert-True ((Get-Result $results 'Tailscale runs unattended').Detail -like '*nobody is signed in*--unattended=true*') 'an absent ForceDaemon means unattended is off'
Assert-True (($results.Detail -join ' ') -notlike '*synthetic@example.invalid*') 'the Tailscale preferences are never shown'
Assert-True (-not @($results | Where-Object Item -like 'postgresql-x64-17*')) 'the PostgreSQL service the gateway depends on is the one checked'

# --== Apply needs elevation ==-- #
$failure = $null
try { Invoke-SailfoldAlwaysOn -Apply } catch { $failure = $_.Exception.Message }
Assert-True ($failure -like '*elevated*-Apply*' -and $pc.changes.Count -eq 0) "an unelevated apply is refused before any change: $failure"

# --== Apply sets what is wrong, except the gateway service; a second run changes nothing ==-- #
$pc.elevated = $true
$results = @(Invoke-SailfoldAlwaysOn -Apply)
Assert-True (@($results | Where-Object Status -eq 'Applied').Count -eq 10) "ten items are applied: $($results | Out-String)"
Assert-True (@($results | Where-Object { $_.Status -eq 'Failed' -and $_.Item -like 'SailfoldGateway*' -and $_.Detail -like '*install-gateway-service.ps1*' }).Count -eq 3) 'the gateway service is only reported'
$expected = @(
    'powercfg /change standby-timeout-ac 0', 'powercfg /change hibernate-timeout-ac 0'
    'Set-Service postgresql-x64-18 Automatic', 'sc.exe failure postgresql-x64-18 reset= 86400 actions= restart/5000/restart/5000/restart/60000', 'Start-Service postgresql-x64-18'
    'Set-Service Tailscale Automatic', 'sc.exe failure Tailscale reset= 86400 actions= restart/5000/restart/5000/restart/60000', 'Start-Service Tailscale'
    'tailscale set --unattended=true'
    'Set-ItemProperty ActiveHoursEnd 0 DWord', 'Set-ItemProperty ActiveHoursStart 6 DWord', 'Set-ItemProperty SmartActiveHoursState 0 DWord'
)
Assert-True ((($pc.changes | Sort-Object) -join "`n") -ceq (($expected | Sort-Object) -join "`n")) "the changes were:`n$($pc.changes -join "`n")"
$pc.changes.Clear()
$null = Invoke-SailfoldAlwaysOn -Apply
Assert-True ($pc.changes.Count -eq 0) "a second apply changes nothing: $($pc.changes -join '; ')"

# --== A right PC passes, also through the script itself, which reports by exit code ==-- #
Reset-Pc -Right
$results = @(Invoke-SailfoldAlwaysOn)
Assert-True (@($results | Where-Object Status -ne 'OK').Count -eq 0) "a configured PC passes: $($results | Out-String)"
$entry = Join-Path $scripts 'set-host-always-on.ps1'
$output = @(& $entry 6>&1) -join "`n"
Assert-True ($LASTEXITCODE -eq 0 -and $output -like '*All 13 items are right*') "the script passes a configured PC (exit $LASTEXITCODE): $output"
$pc.power.STANDBYIDLE = 600
$output = @(& $entry 6>&1) -join "`n"
Assert-True ($LASTEXITCODE -eq 1 -and $output -like '*Failed: No sleep on AC power*1 of 13 items failed*') "the script fails on one wrong item (exit $LASTEXITCODE): $output"
Assert-True ($pc.changes.Count -eq 0) 'checking through the script changes nothing'

# --== One failed change is reported and the rest still run ==-- #
Reset-Pc
$pc.failing = @('powercfg')
$results = @(Invoke-SailfoldAlwaysOn -Apply)
Assert-True ((Get-Result $results 'No sleep on AC power').Detail -like '*failed (exit 1)*') 'the failed command is named'
Assert-True ((Get-Result $results 'Tailscale runs unattended').Status -eq 'Applied') 'later items are still applied'

# --== Restart actions ==-- #
Assert-True (Test-SailfoldRestartOnFailure (New-FailureActions 1)) 'one restart action repeats'
Assert-True (Test-SailfoldRestartOnFailure (New-FailureActions 1, 1, 0)) 'two restarts then nothing is enough'
Assert-True (-not (Test-SailfoldRestartOnFailure (New-FailureActions 1, 0))) 'no restart on the second failure fails'
Assert-True (-not (Test-SailfoldRestartOnFailure (New-FailureActions 0, 1))) 'no restart on the first failure fails'
Assert-True (-not (Test-SailfoldRestartOnFailure $null)) 'no failure actions fail'

# --== PostgreSQL service that cannot be told apart ==-- #
Reset-Pc -Right
$pc.services.SailfoldGateway.ServicesDependedOn = @()
$results = @(Invoke-SailfoldAlwaysOn)
Assert-True ((Get-Result $results 'PostgreSQL service').Detail -like '*postgresql-x64-17, postgresql-x64-18*-PostgresService*') 'two candidates ask for -PostgresService'
$results = @(Invoke-SailfoldAlwaysOn -PostgresService 'postgresql-x64-17')
Assert-True ((Get-Result $results 'postgresql-x64-17 is running').Status -eq 'OK') '-PostgresService picks the service'
$pc.services.Remove('Tailscale')
$results = @(Invoke-SailfoldAlwaysOn -Apply -PostgresService 'postgresql-x64-17')
Assert-True ((Get-Result $results 'Tailscale is running').Detail -like "*'Tailscale' is not installed*") 'a missing service is named'

# --== Unreadable preferences and policies ==-- #
Reset-Pc -Right
$pc.prefs = 'synthetic text that is not JSON'
Assert-True ((Get-Result @(Invoke-SailfoldAlwaysOn) 'Tailscale runs unattended').Detail -like '*did not return JSON*') 'unreadable preferences are not taken as off or on'
$pc.registry['HKLM:\SOFTWARE\Policies\Tailscale|UnattendedMode'] = 'never'
$results = @(Invoke-SailfoldAlwaysOn -Apply)
Assert-True ((Get-Result $results 'Tailscale runs unattended').Detail -like '*forbids it*' -and $pc.changes.Count -eq 0) 'a policy that forbids it is not overridden'

Reset-Pc -Right
$policy = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate'
$pc.registry["$policy|SetActiveHours"] = 1; $pc.registry["$policy|ActiveHoursStart"] = 8; $pc.registry["$policy|ActiveHoursEnd"] = 17
$results = @(Invoke-SailfoldAlwaysOn -Apply)
Assert-True ((Get-Result $results '*active hours*').Detail -like "*from '8' to '17'*Group Policy*" -and $pc.changes.Count -eq 0) 'policy active hours are reported, not overwritten'
Assert-True ((Get-Result @(Invoke-SailfoldAlwaysOn -ActiveHoursStart 8 -ActiveHoursEnd 17) '*active hours*').Status -eq 'OK') 'matching policy hours pass'

# --== Active hours limits ==-- #
foreach ($bad in @(@(6, 6), @(6, 1), @(-1, 5), @(0, 24))) {
    $failure = $null
    try { Invoke-SailfoldAlwaysOn -ActiveHoursStart $bad[0] -ActiveHoursEnd $bad[1] } catch { $failure = $_.Exception.Message }
    Assert-True ($failure -like '*1 to 18 hours*') "hours $($bad -join ' to ') are refused: $failure"
}

Write-SailfoldHost "RESULT PASSED under PS $($PSVersionTable.PSVersion)"
exit 0
