# Checks which PostgreSQL bin folder scripts/postgres-bin.ps1 gives the host scripts. Uses empty stand-in files.
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot '../scripts/postgres-bin.ps1'
$exeSuffix = if (Get-Variable -Name IsLinux -ValueOnly -ErrorAction SilentlyContinue) { '' } else { '.exe' }
$root = Join-Path ([IO.Path]::GetTempPath()) ('ge-pgbin-' + [guid]::NewGuid().ToString('N'))

function Assert-Bin([string]$Version, [string]$Case) {
    $expected = Join-Path (Join-Path $root $Version) 'bin'
    $actual = & $script -Root $root
    if ($actual -ne $expected) { throw "postgres-bin.ps1 failed '$Case': expected '$expected', got '$actual'." }
}

function New-Tools([string]$Version) {
    $bin = Join-Path (Join-Path $root $Version) 'bin'
    New-Item -ItemType Directory -Force $bin | Out-Null
    New-Item -ItemType File (Join-Path $bin "pg_dump$exeSuffix") | Out-Null
}

try {
    Assert-Bin '18' 'nothing installed names 18'
    # A leftover 18 folder without the tools must not hide a working 17.
    New-Item -ItemType Directory -Force (Join-Path $root '18/bin') | Out-Null
    New-Tools '17'
    Assert-Bin '17' 'a host that still has only 17 keeps using it'
    New-Tools '18'
    Assert-Bin '18' 'the newest installed version wins'
    . (Join-Path $PSScriptRoot '../scripts/postgres-service.ps1')
    function Assert-Service([string[]]$Installed, [string]$Version, $Expected, [string]$Case) {
        $actual = Select-SailfoldPostgresService -ServiceName $Installed -ServerVersionNum $Version
        if ($actual -ne $Expected) { throw "postgres-service.ps1 failed '$Case': expected '$Expected', got '$actual'." }
    }
    $both = 'postgresql-x64-17', 'postgresql-x64-18'
    Assert-Service $both '180007' 'postgresql-x64-18' 'during an upgrade the server in use wins over the first name'
    Assert-Service $both '170012' 'postgresql-x64-17' 'before the switch the gateway still depends on 17'
    Assert-Service 'postgresql' '180007' 'postgresql' 'a single service without a version in its name is used'
    Assert-Service $both '' $null 'two services and no version picks neither'
    Assert-Service $both '160004' $null 'two services that match no version picks neither'
    Assert-Service @() '180007' $null 'no service installed'

    'PostgresBin tests passed.'
} finally {
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}
