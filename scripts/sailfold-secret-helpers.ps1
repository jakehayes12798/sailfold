# Dot-sourced by the database setup, restore and secret scripts, and their tests.
function New-SailfoldDatabasePassword {
    $bytes = New-Object byte[] 24
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    [Convert]::ToBase64String($bytes).Replace('+', 'A').Replace('/', 'B').Replace('=', '')
}

function New-SailfoldHexPassword([int]$ByteCount) {
    $bytes = New-Object byte[] $ByteCount
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($bytes) } finally { $random.Dispose() }
    -join ($bytes | ForEach-Object { $_.ToString('x2') })
}

function ConvertTo-SailfoldPlainText([System.Security.SecureString]$Value) {
    $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Value)
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
}

function Test-SailfoldSecretId([string]$SecretId) {
    $SecretId -match '^[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}$'
}

# The only place scripts run 'bws secret get'. Returns ExitCode, Errors (stderr) and Response (stdout); callers word their own errors.
function Invoke-SailfoldVaultRead([string]$SecretId) {
    # Windows PowerShell turns redirected native stderr into terminating errors under 'Stop', which would lose the cause.
    $ErrorActionPreference = 'Continue'
    $output = & bws secret get $SecretId 2>&1
    $exitCode = $LASTEXITCODE
    $errors = (@($output | Where-Object { $_ -is [Management.Automation.ErrorRecord] }) | ForEach-Object { "$_" }) -join ' '
    # Callers put this text in their failure messages, so the access token must not come with it.
    if ($env:BWS_ACCESS_TOKEN) { $errors = $errors.Replace($env:BWS_ACCESS_TOKEN, '[redacted]') }
    [pscustomobject]@{
        ExitCode = $exitCode
        Errors   = $errors
        Response = (@($output | Where-Object { $_ -isnot [Management.Automation.ErrorRecord] }) | ForEach-Object { "$_" }) -join "`n"
    }
}

function Get-SailfoldVaultValue([string]$SecretId) {
    $read = Invoke-SailfoldVaultRead $SecretId
    $exit, $errors, $response = $read.ExitCode, $read.Errors, $read.Response
    if ($exit -ne 0) { throw "Could not retrieve secret '$SecretId' from Bitwarden Secrets Manager (bws exit $exit): $errors Check the secret id and that BWS_ACCESS_TOKEN can read its project." }
    try { $value = ($response | ConvertFrom-Json).value } catch { throw "Bitwarden returned an unreadable response for secret '$SecretId'. Check the installed bws version, then try again." }
    if (-not $value) { throw "Bitwarden secret '$SecretId' has no value. Set it in Bitwarden Secrets Manager, then try again." }
    return [string]$value
}

# Clipboard data that asks Windows to keep it out of clipboard history, cloud clipboard and clipboard monitors.
function New-SailfoldSecretClipboardData([string]$Value) {
    Add-Type -AssemblyName System.Windows.Forms
    $data = New-Object System.Windows.Forms.DataObject
    $data.SetText($Value)
    foreach ($format in 'ExcludeClipboardContentFromMonitorProcessing', 'CanIncludeInClipboardHistory', 'CanUploadToCloudClipboard') {
        $data.SetData($format, (New-Object IO.MemoryStream(, [BitConverter]::GetBytes([int]0))))
    }
    return $data
}

function Set-SailfoldSecretClipboard([string]$Value) {
    $data = New-SailfoldSecretClipboardData $Value
    try { [System.Windows.Forms.Clipboard]::SetDataObject($data, $true) }
    catch { throw "Could not put the value on the clipboard: $($_.Exception.Message) Close any program that is holding the clipboard, run this from a normal Windows PowerShell or pwsh window, then run the script again." }
}
