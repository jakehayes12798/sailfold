# Checks the helpers the host scripts share, and that no script copies them again.
# Needs no database, bws, secrets or elevation: stand-ins take their place.
$ErrorActionPreference = 'Stop'
$scripts = (Resolve-Path (Join-Path $PSScriptRoot '../scripts')).Path
. (Join-Path $scripts 'connection-string.ps1')
. (Join-Path $scripts 'sailfold-secret-helpers.ps1')

function Assert-True($Condition, [string]$Message) { if (-not $Condition) { throw "Assertion failed: $Message" } }

# --== Connection strings ==-- #
$parts = ConvertFrom-SailfoldConnectionString "Host=localhost;Port=5432;Database=sailfold;Username=sailfold;Password='synthetic;pass=word'"
Assert-True ($parts['password'] -ceq 'synthetic;pass=word') 'a quoted password that holds ; and = stays whole'
Assert-True ($parts['Host'] -eq 'localhost' -and $parts['Port'] -eq '5432' -and $parts['Database'] -eq 'sailfold' -and $parts['Username'] -eq 'sailfold') 'the other settings are read, whatever their casing'
$failure = $null
try { ConvertFrom-SailfoldConnectionString "Password='synthetic-unterminated" } catch { $failure = $_.Exception.Message }
Assert-True ($failure -like '*could not be parsed*' -and $failure -notlike '*synthetic-unterminated*') "an unreadable string is refused without its text: $failure"

# --== Passwords and secure strings ==-- #
Assert-True ((New-SailfoldHexPassword -ByteCount 32) -cmatch '^[0-9a-f]{64}$') 'a hex password has two characters per byte'
$secure = New-Object Security.SecureString
'synthetic-value'.ToCharArray() | ForEach-Object { $secure.AppendChar($_) }
Assert-True ((ConvertTo-SailfoldPlainText $secure) -ceq 'synthetic-value') 'a secure string is read back'

# --== Finding psql ==-- #
$exeSuffix = if (Get-Variable -Name IsLinux -ValueOnly -ErrorAction SilentlyContinue) { '' } else { '.exe' }
$finder = Join-Path $scripts 'postgres-bin.ps1'
$root = Join-Path ([IO.Path]::GetTempPath()) ('ge-psql-' + [guid]::NewGuid().ToString('N'))
$savedPath = $env:PATH
try {
    $env:PATH = $root
    Assert-True (-not (& $finder -Psql -Root $root)) 'with no psql anywhere, nothing is returned'
    foreach ($version in '17', '18', '9') {
        New-Item -ItemType Directory -Force (Join-Path $root "$version/bin") | Out-Null
        if ($version -ne '18') { New-Item -ItemType File (Join-Path $root "$version/bin/psql$exeSuffix") | Out-Null }
    }
    Assert-True ((& $finder -Psql -Root $root) -eq (Join-Path (Join-Path (Join-Path $root '17') 'bin') "psql$exeSuffix")) '17 is used when 18 has no psql, and an older version never is'
    New-Item -ItemType File (Join-Path $root "18/bin/psql$exeSuffix") | Out-Null
    Assert-True ((& $finder -Psql -Root $root) -eq (Join-Path (Join-Path (Join-Path $root '18') 'bin') "psql$exeSuffix")) '18 wins over 17'
} finally {
    $env:PATH = $savedPath
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}

# --== Unreadable User Secrets ==-- #
# Stand-ins for dotnet, bws, psql and the prompts, so no real secret, vault or database is touched.
. (Join-Path $scripts 'guardianeye-database-secret.ps1')
function Get-SailfoldSecretIdVariable { }
$secretId = '00000000-0000-0000-0000-000000000001'
$global:geReadable = @()
$global:geBwsCalls = [Collections.Generic.List[string]]::new()
function global:dotnet {
    $project = "$($args[-1])"
    if ($project -in $global:geReadable) {
        'Sailfold:Database:ConnectionStringSecretId = 00000000-0000-0000-0000-000000000001'
        $global:LASTEXITCODE = 0
        return
    }
    'Sailfold:Database:ConnectionString = synthetic-secret-value'
    "synthetic diagnostic for $(Split-Path -Leaf $project)"
    $global:LASTEXITCODE = 1
}
function global:bws {
    $global:geBwsCalls.Add($args -join ' ')
    '{"value":"synthetic-connection-string"}'
    $global:LASTEXITCODE = 0
}
function global:Read-Host { New-Object Security.SecureString }

$savedEnv = $env:BWS_ACCESS_TOKEN, $env:Sailfold__Database__ConnectionStringSecretId, $env:PATH
$stubs = Join-Path ([IO.Path]::GetTempPath()) ('ge-stubs-' + [guid]::NewGuid().ToString('N'))
try {
    $env:BWS_ACCESS_TOKEN = 'synthetic-token'
    $env:Sailfold__Database__ConnectionStringSecretId = $null

    $global:geReadable = @('second-project')
    $value = Get-SailfoldDatabaseConnectionString @('first-project', 'second-project')
    Assert-True ($value -ceq 'synthetic-connection-string') 'a later project supplies the id when the first cannot be read'
    Assert-True (($global:geBwsCalls -join '|') -ceq "secret get $secretId") 'the id from the second project is the one fetched'

    $global:geReadable = @()
    $global:geBwsCalls.Clear()
    $failure = $null
    try { Get-SailfoldDatabaseConnectionString @('first-project', 'second-project') } catch { $failure = $_.Exception.Message }
    Assert-True ($failure -like '*No database secret id found*set the Sailfold__Database__ConnectionStringSecretId*') "the next step is named: $failure"
    Assert-True ($failure -like '*dotnet exit code 1*first-project*dotnet exit code 1*second-project*Next: verify the .NET SDK*') "each cause is named: $failure"
    Assert-True ($failure -notlike '*synthetic-secret-value*') 'no secret value is in the message'
    Assert-True ($global:geBwsCalls.Count -eq 0) 'the vault is not read without an id'

    # The Pets database setup stops at the failed read, before it runs psql.
    New-Item -ItemType Directory -Force $stubs | Out-Null
    $psqlRan = Join-Path $stubs 'psql-ran'
    Set-Content -LiteralPath (Join-Path $stubs 'psql.ps1') -Value "New-Item -ItemType File -Path '$psqlRan' | Out-Null"
    $env:PATH = $stubs + [IO.Path]::PathSeparator + $env:PATH
    $failure = $null
    try { & (Join-Path $scripts 'setup-pets-database.ps1') } catch { $failure = $_.Exception.Message }
    Assert-True ($failure -like '*Could not read User Secrets*Next:*' -and $failure -notlike '*synthetic-secret-value*') "the Pets setup reports the failed read: $failure"
    Assert-True (-not (Test-Path -LiteralPath $psqlRan)) 'the Pets setup runs no SQL after a failed read'
} finally {
    $env:BWS_ACCESS_TOKEN, $env:Sailfold__Database__ConnectionStringSecretId, $env:PATH = $savedEnv
    Remove-Item -Path Function:\dotnet, Function:\bws, Function:\Read-Host -ErrorAction SilentlyContinue
    Remove-Variable -Name geReadable, geBwsCalls -Scope Global -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $stubs -Recurse -Force -ErrorAction SilentlyContinue
}

# --== No script copies a shared helper ==-- #
$copies = @{
    'splits a connection string on ;; use connection-string.ps1' = "-split\s+';'\)\s*\{\s*if"
    'reads a SecureString itself; use ConvertTo-SailfoldPlainText' = 'SecureStringToBSTR'
    'searches for psql itself; use postgres-bin.ps1 -Psql' = 'PostgreSQL\\\*\\bin'
    'checks elevation itself; use Test-SailfoldAdmin' = 'WindowsBuiltInRole'
    'lists User Secrets itself; use Read-SailfoldUserSecrets' = 'user-secrets list --project'
    'calls bws secret get itself; use Invoke-SailfoldVaultRead' = '&\s*bws\s+secret\s+get'
}
$owners = 'sailfold-secret-helpers.ps1', 'elevation.ps1', 'user-secrets.ps1'
$found = foreach ($file in Get-ChildItem $scripts -Recurse -Filter *.ps1 | Where-Object { $_.Name -notin $owners -and $_.Name -notlike 'test-*' }) {
    $text = Get-Content -LiteralPath $file.FullName -Raw
    foreach ($copy in $copies.GetEnumerator()) { if ($text -match $copy.Value) { "$($file.Name) $($copy.Key)" } }
}
Assert-True (-not $found) ("shared helpers were copied:`n" + ($found -join "`n"))

Write-Output "Script helper checks passed under PowerShell $($PSVersionTable.PSVersion)."
exit 0
