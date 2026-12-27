# Shared by the Linux host scripts in this folder. Verified by Sailfold.Tests/LinuxHost.Tests.ps1, not yet on a real Linux host.

function Assert-SailfoldLinux {
    # The tests set $global:GuardianEyeLinuxTestHost and replace sudo, so the scripts can run on any operating system without changing it.
    if ($IsLinux -or $global:GuardianEyeLinuxTestHost) {
        if ([Environment]::UserName -ceq 'root') { throw 'Run this as your own user, not root or with sudo: your User Secrets and Bitwarden token are read from your account. The script calls sudo itself where it needs to.' }
        return
    }
    throw 'This script is for an Ubuntu Server LTS host with systemd. On Windows, follow docs/quickstart.md.'
}

function Assert-SailfoldLinuxPath {
    # Rejects a folder that a systemd unit file could not hold or that the gateway service could not reach.
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][string]$Path)

    if ($Path -cnotmatch '^(/[A-Za-z0-9._-]+){2,}/?$' -or ($Path -split '/') -contains '..') {
        throw "-$Name '$Path' must be an absolute path at least two folders deep, using only letters, digits, '.', '_', '-' and '/' (for example /srv/guardianeye/documents). Choose another folder."
    }
    if ($Path -cmatch '^/(home|root)(/|$)') {
        throw "-$Name '$Path' is inside a user's home folder, which the gateway service cannot read (ProtectHome). Choose a folder such as /srv/guardianeye or /opt/guardianeye."
    }
}

function Invoke-SailfoldRoot {
    # Runs one command through sudo and stops with the command's name when it fails. Never pass a secret as an argument: use a file or stdin.
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Purpose, [Parameter(Mandatory)][string[]]$Command)

    & sudo @Command
    if ($LASTEXITCODE -ne 0) { throw "Could not $Purpose ('sudo $($Command[0])' exited with code $LASTEXITCODE). Read the message above, fix the cause and run this script again; it is safe to re-run." }
}

function Invoke-SailfoldPostgresSql {
    # Runs SQL as the postgres operating-system user (Ubuntu's local peer authentication, so no superuser password). The SQL goes through stdin.
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Sql,
        [Parameter(Mandatory)][string]$Purpose,
        [string]$Database = 'postgres',
        [string]$Port = '5432'
    )

    Push-Location -LiteralPath ([IO.Path]::GetPathRoot($PSScriptRoot))
    try { $output = $Sql | & sudo -u postgres psql -p $Port -d $Database -v ON_ERROR_STOP=1 -q -tA -f - }
    finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) { throw "Could not $Purpose (psql exited with code $LASTEXITCODE). Read the PostgreSQL message above, check 'systemctl status postgresql', and run this script again." }
    return $output
}

function Expand-SailfoldUnit {
    # Fills a unit template from this folder. Every __NAME__ must be given a value, and no value may add a line.
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Template, [Parameter(Mandatory)][hashtable]$Values)

    $text = Get-Content -LiteralPath (Join-Path $PSScriptRoot $Template) -Raw
    foreach ($key in $Values.Keys) {
        if ([string]$Values[$key] -match '[\r\n]') { throw "The value for __$($key)__ in $Template contains a line break. Correct that setting and run this script again." }
        $text = $text.Replace("__$($key)__", [string]$Values[$key])
    }
    if ($text -cmatch '__[A-Z_]+__') { throw "$Template still contains '$($Matches[0])' after filling it. This is a bug in the calling script." }
    return $text
}

function Install-SailfoldRootFile {
    # Writes text to a root-owned file with the given group and mode. The text passes through a temporary folder only this user can open.
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Content,
        [Parameter(Mandatory)][string]$Destination,
        [string]$Group = 'root',
        [string]$Mode = '0644'
    )

    $temp = [IO.Directory]::CreateTempSubdirectory('guardianeye-')
    try {
        $file = Join-Path $temp.FullName 'content'
        [IO.File]::WriteAllText($file, $Content.Replace("`r`n", "`n"))
        Invoke-SailfoldRoot -Purpose "write $Destination" -Command 'install', '-o', 'root', '-g', $Group, '-m', $Mode, $file, $Destination
    } finally { Remove-Item -LiteralPath $temp.FullName -Recurse -Force -ErrorAction SilentlyContinue }
}
