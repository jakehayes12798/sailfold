# Checks the helpers the host scripts share, and that no script copies them again.
# Needs no database, bws, secrets or elevation.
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

# --== No script copies a shared helper ==-- #
$copies = @{
    'splits a connection string on ;; use connection-string.ps1' = "-split\s+';'\)\s*\{\s*if"
    'reads a SecureString itself; use ConvertTo-SailfoldPlainText' = 'SecureStringToBSTR'
    'searches for psql itself; use postgres-bin.ps1 -Psql' = 'PostgreSQL\\\*\\bin'
    'checks elevation itself; use Test-SailfoldAdmin' = 'WindowsBuiltInRole'
    'lists User Secrets itself; use Read-SailfoldUserSecrets' = 'user-secrets list --project'
}
$owners = 'sailfold-secret-helpers.ps1', 'elevation.ps1', 'user-secrets.ps1'
$found = foreach ($file in Get-ChildItem $scripts -Recurse -Filter *.ps1 | Where-Object { $_.Name -notin $owners -and $_.Name -notlike 'test-*' }) {
    $text = Get-Content -LiteralPath $file.FullName -Raw
    foreach ($copy in $copies.GetEnumerator()) { if ($text -match $copy.Value) { "$($file.Name) $($copy.Key)" } }
}
Assert-True (-not $found) ("shared helpers were copied:`n" + ($found -join "`n"))

Write-Output "Script helper checks passed under PowerShell $($PSVersionTable.PSVersion)."
exit 0
