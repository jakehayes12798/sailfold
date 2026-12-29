# The steps that keep a failed gateway install from leaving the service stopped with a changed database password. Dot-sourced by
# install-gateway-service.ps1 (Windows) and linux/install-gateway-service.ps1, and by the tests. Nothing here prints a secret.

function Invoke-SailfoldInstallSql {
    <#
    .SYNOPSIS
      Pipes SQL to psql and returns what it prints. A failure carries PostgreSQL's own message, with the role password hidden.
    .PARAMETER Sql
      The SQL, sent through stdin so that no secret reaches a command line.
    .PARAMETER Command
      The program and its arguments, such as psql, or sudo -u postgres psql. It should pass -b so the failed statement is printed.
    .PARAMETER Failure
      The start of the error message: what could not be done.
    .PARAMETER NextStep
      The end of the error message: what to do about it.
    .PARAMETER Secret
      Values that must not appear in the error message.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Sql,
        [Parameter(Mandatory)][string[]]$Command,
        [Parameter(Mandatory)][string]$Failure,
        [Parameter(Mandatory)][string]$NextStep,
        [string[]]$Secret = @()
    )

    # Windows PowerShell turns redirected native stderr into a terminating error under 'Stop', which would lose the cause.
    $ErrorActionPreference = 'Continue'
    $program = $Command[0]
    $arguments = @($Command | Select-Object -Skip 1)
    # From a folder every account can read: the postgres user cannot read yours.
    Push-Location -LiteralPath ([IO.Path]::GetPathRoot($PSScriptRoot))
    try { $all = @($Sql | & $program @arguments 2>&1); $exit = $LASTEXITCODE } finally { Pop-Location }
    if ($exit -ne 0) {
        $said = (@($all | ForEach-Object { "$_" }) -join "`n").Trim()
        foreach ($value in $Secret) { if ($value) { $said = $said.Replace($value, '(hidden)') } }
        # PostgreSQL can quote part of a statement, so a cut-off password is hidden too.
        $said = $said -replace "(?i)(PASSWORD\s+')[^'\r\n]*", '$1(hidden)' -replace '[0-9a-fA-F]{16,}', '(hidden)'
        if ($said.Length -gt 3000) { $said = $said.Substring(0, 3000) + ' (cut short)' }
        if (-not $said) { $said = '(nothing)' }
        throw "$Failure (psql exit code $exit). PostgreSQL said:`n$said`n$NextStep"
    }
    return @($all | Where-Object { $_ -isnot [Management.Automation.ErrorRecord] } | ForEach-Object { "$_" })
}

function Invoke-SailfoldRoleSql {
    # Applies the role script. It runs in one transaction, so a failing statement changes neither the password nor a grant.
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Sql,
        [Parameter(Mandatory)][string[]]$Command,
        [Parameter(Mandatory)][string]$Role,
        [Parameter(Mandatory)][string]$Password,
        [Parameter(Mandatory)][string]$Database
    )

    $null = Invoke-SailfoldInstallSql -Sql $Sql -Command $Command -Secret $Password `
        -Failure "Could not create or update the role '$Role' in database '$Database'. The role script was rolled back, so the role's password and grants are unchanged" `
        -NextStep 'Fix the statement PostgreSQL names above (a missing table usually means a migration has not run), then run the installer again.'
}

# Which schema holds each project's migration history. Two projects can use the same migration id, so an id alone says nothing.
$script:SailfoldMigrationSchemas = @{
    'Sailfold.Data' = 'core'; 'Sailfold.Lens.Pets' = 'pets'; 'Sailfold.Lens.Health' = 'health'; 'Sailfold.Lens.Finance' = 'finance'
    'Sailfold.Lens.Bills.History' = 'bills'; 'Sailfold.Lens.SmartHome' = 'smarthome'; 'Sailfold.Lens.Vehicles' = 'vehicles'; 'Sailfold.Lens.Wellness' = 'wellness'
}

function Get-SailfoldExpectedMigration {
    # Every migration in this checkout as schema.id, which is what the role script and a new build expect the database to have.
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$RepoRoot)

    $files = @(Get-ChildItem -Path (Join-Path $RepoRoot 'Sailfold.*/Migrations/*.cs') -File -ErrorAction SilentlyContinue)
    $ids = @(foreach ($match in ($files | Select-String -Pattern '\[Migration\("([^"]+)"\)\]')) {
            $project = Split-Path -Leaf (Split-Path -Parent (Split-Path -Parent $match.Path))
            $schema = $script:SailfoldMigrationSchemas[$project]
            if (-not $schema) { throw "The project '$project' has migrations, but scripts/gateway-install-steps.ps1 does not say which schema records them. Nothing was changed. Add it to `$script:SailfoldMigrationSchemas." }
            "$schema.$($match.Matches[0].Groups[1].Value)"
        })
    if (-not $ids.Count) { throw "No migrations were found under '$RepoRoot', so the database cannot be checked. Nothing was changed. Run this from a complete Sailfold checkout." }
    return @($ids | Sort-Object)
}

function Get-SailfoldAppliedMigrationSql {
    # One query over every schema's migration history, whichever schemas exist, returning schema.id.
    @'
SELECT unnest(xpath('/table/row/id/text()', query_to_xml(format('SELECT %L || "MigrationId" AS id FROM %I.__ef_migrations_history', schemaname || '.', schemaname), false, false, '')))::text
FROM pg_tables WHERE tablename = '__ef_migrations_history';
'@
}

function Assert-SailfoldMigrationsApplied {
    <#
    .SYNOPSIS
      Stops the install, before anything is touched, when the database is missing a migration that this checkout has.
    .PARAMETER Command
      How to run psql against the gateway's database, returning unaligned rows only (-tA).
    .PARAMETER HowToMigrate
      The next step for this operating system.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$RepoRoot,
        [Parameter(Mandatory)][string[]]$Command,
        [Parameter(Mandatory)][string]$Database,
        [Parameter(Mandatory)][string]$HowToMigrate
    )

    $expected = Get-SailfoldExpectedMigration -RepoRoot $RepoRoot
    $applied = Invoke-SailfoldInstallSql -Sql (Get-SailfoldAppliedMigrationSql) -Command $Command `
        -Failure "Could not read which migrations database '$Database' has. Nothing was changed" `
        -NextStep 'Check that PostgreSQL is running and the password is right, then run the installer again.'
    $pending = @($expected | Where-Object { $applied -cnotcontains $_ })
    if ($pending.Count) {
        throw "Database '$Database' is missing $($pending.Count) migration(s): $($pending -join ', '). Nothing was changed and the gateway was not touched. $HowToMigrate"
    }
}

function Invoke-SailfoldGuardedRoleStep {
    <#
    .SYNOPSIS
      Runs the step that changes the database role while the service is stopped, and starts the previous service again if it fails.
    .PARAMETER Step
      Stops the service and applies the role script. It must not replace the installed files or settings.
    .PARAMETER Restart
      Starts the previous service and throws when it does not stay up.
    .PARAMETER WasRunning
      Whether the service was running before Step. A service that was not running is left stopped.
    .PARAMETER StartCommand
      What to run by hand if the restart fails.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][scriptblock]$Step,
        [Parameter(Mandatory)][scriptblock]$Restart,
        [Parameter(Mandatory)][bool]$WasRunning,
        [Parameter(Mandatory)][string]$StartCommand
    )

    try { & $Step }
    catch {
        $cause = $_.Exception.Message
        if (-not $WasRunning) { throw "$cause`nThe gateway service was not running before this install, so it was not started." }
        try { & $Restart | Out-Null }
        catch { throw "$cause`nStarting the previous gateway service again also failed: $($_.Exception.Message) Read the gateway log, then run: $StartCommand" }
        throw "$cause`nThe previous gateway service was started again with its earlier files and settings."
    }
}
