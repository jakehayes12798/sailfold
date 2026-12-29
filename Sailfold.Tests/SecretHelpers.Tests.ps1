$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../scripts/sailfold-secret-helpers.ps1')
$id = '00000000-0000-0000-0000-000000000000'

# Stands in for the Bitwarden CLI.
function bws {
    if ($script:exit -ne 0) { Write-Error 'synthetic bws failure' }
    else { $script:response }
    $global:LASTEXITCODE = $script:exit
}
function Get-ReadFailure([int]$Exit, [string]$Response) {
    $script:exit = $Exit; $script:response = $Response
    try { $null = Get-SailfoldVaultValue $id } catch { return $_.Exception.Message }
}

$script:exit = 0; $script:response = '{"value":"synthetic"}'
if ((Get-SailfoldVaultValue $id) -ne 'synthetic') { throw 'The vault value was not returned.' }
$denied = Get-ReadFailure 1 ''
if ($denied -notlike "*$id*exit 1*synthetic bws failure*BWS_ACCESS_TOKEN*") { throw "A failed read lost its cause or next step: $denied" }
if ((Get-ReadFailure 0 'not json') -notlike '*unreadable response*') { throw 'An unreadable response must be reported.' }
if ((Get-ReadFailure 0 '{"value":""}') -notlike '*has no value*') { throw 'An empty value must be reported.' }
$script:exit = 3; $script:response = ''
$read = Invoke-SailfoldVaultRead $id
if ($read.ExitCode -ne 3 -or $read.Errors -notlike '*synthetic bws failure*' -or $read.Response) { throw 'A raw vault read must return the exit code and stderr apart from the output.' }
if (-not (Test-SailfoldSecretId $id) -or (Test-SailfoldSecretId 'not-an-id')) { throw 'Secret id validation is wrong.' }
$first = New-SailfoldDatabasePassword
if ($first -notmatch '^[A-Za-z0-9]{32}$' -or $first -eq (New-SailfoldDatabasePassword)) { throw 'Passwords must be 32 safe characters and differ.' }
$secure = New-Object Security.SecureString
'synthetic'.ToCharArray() | ForEach-Object { $secure.AppendChar($_) }
if ((ConvertTo-SailfoldPlainText $secure) -ne 'synthetic') { throw 'SecureString conversion failed.' }
# Builds the clipboard data only; the real clipboard is left alone. Windows only, as is the clipboard itself.
if ($env:OS -eq 'Windows_NT') {
    $clip = New-SailfoldSecretClipboardData 'synthetic'
    if ($clip.GetText() -cne 'synthetic') { throw 'The clipboard text was not set.' }
    foreach ($format in 'ExcludeClipboardContentFromMonitorProcessing', 'CanIncludeInClipboardHistory', 'CanUploadToCloudClipboard') {
        if (-not $clip.GetDataPresent($format)) { throw "The clipboard data must carry $format." }
    }
}
Write-Output 'Secret helper checks passed.'
exit 0
