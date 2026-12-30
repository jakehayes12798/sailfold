<#
.SYNOPSIS
  Builds the 'dotnet test' arguments for a local Sailfold test run. Dot-source this file; it runs nothing itself.

.DESCRIPTION
  A full database-backed run takes about 12 minutes. With the default console output 'dotnet test' prints only the test
  host's server logs until each test project finishes, so the run looks hung for minutes at a time. The console logger at
  normal verbosity prints a line as each test finishes and a final summary with total, failed and skipped counts.
  The output contains test names and results only; the connection string stays in an environment variable.
#>

. (Join-Path $PSScriptRoot 'sailfold-console.ps1')
function Get-SailfoldTestRunArguments {
    <#
    .SYNOPSIS
      Returns the argument list to pass to 'dotnet' for a local run of the given test project.
    .PARAMETER TestProject
      Path to the test project folder or project file.
    #>
    [CmdletBinding()]
    [OutputType([string[]])]
    param([Parameter(Mandatory)][string]$TestProject)
    if ([string]::IsNullOrWhiteSpace($TestProject)) {
        throw 'No test project path was given to Get-SailfoldTestRunArguments. Pass the Sailfold.Tests folder or project file.'
    }
    return @('test', $TestProject, '--logger', 'console;verbosity=normal')
}

. (Join-Path $PSScriptRoot 'sailfold-secret-helpers.ps1')
. (Join-Path $PSScriptRoot 'database-locale.ps1')

function Get-SailfoldTestConnection {
    <#
    .SYNOPSIS
      Reads the application's connection string the way a connection-string parser does, and builds the test one.
    .DESCRIPTION
      Splitting on ';' keeps quotes and spaces as part of a value, which would let a quoted database name slip past
      Assert-SailfoldScratchDatabaseName.
    .PARAMETER ConnectionString
      The application's connection string.
    .PARAMETER TestDb
      The scratch database that the test connection string points at.
    .PARAMETER Username
      When given with Password, the test connection string signs in as this role instead of the application's.
    .PARAMETER Password
      The password of Username.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$ConnectionString,
        [Parameter(Mandatory)][AllowEmptyString()][string]$TestDb,
        [string]$Username,
        [string]$Password
    )
    # The set_/get_ calls are deliberate: PowerShell treats property syntax on this type as a key lookup.
    $builder = New-Object System.Data.Common.DbConnectionStringBuilder
    try { $builder.set_ConnectionString($ConnectionString) }
    catch { throw "The application's connection string could not be parsed, so its database name cannot be checked. Nothing was changed. Correct the quoting in the stored connection string, then run the script again." }

    $database = $null
    foreach ($key in 'Database', 'DB', 'Initial Catalog') {
        if ($builder.ContainsKey($key)) {
            $database = ([string]$builder[$key]).Trim()
            [void]$builder.Remove($key)
        }
    }
    $user = if ($builder.ContainsKey('Username')) { [string]$builder['Username'] } else { $null }
    $builder['Database'] = $TestDb
    if ($Username) {
        # Every spelling Npgsql accepts, so none of the application's sign-in survives beside the test role's.
        foreach ($key in 'Username', 'User Name', 'UserName', 'User Id', 'UserId', 'UID', 'Password', 'PWD', 'PSW', 'Passfile') { [void]$builder.Remove($key) }
        $builder['Username'] = $Username
        $builder['Password'] = $Password
    }
    [pscustomobject]@{ Username = $user; Database = $database; TestConnectionString = $builder.get_ConnectionString() }
}

function Assert-SailfoldScratchDatabaseName {
    <#
    .SYNOPSIS
      Refuses a database name that the test run must not create or drop.
    .PARAMETER TestDb
      The scratch database name. It must contain 'test' and be a plain lower-case PostgreSQL identifier, because it goes into SQL.
    .PARAMETER RealDatabase
      The database named by the application's connection string. It is never accepted, whatever it is called.
    .PARAMETER ParameterName
      The caller's parameter for the scratch name, named in the messages.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$TestDb,
        [string]$RealDatabase,
        [string]$ParameterName = '-TestDb'
    )
    if ($TestDb -cnotmatch '^[a-z_][a-z0-9_]{0,62}$') {
        throw "Refusing the database name '$TestDb': it must be 1 to 63 characters of lower-case letters, digits and underscores, not starting with a digit. Nothing was changed. Pass a name such as $ParameterName sailfold_test."
    }
    if ($TestDb -notlike '*test*') {
        throw "Refusing the database name '$TestDb': a test run drops and recreates its database, so the name must contain 'test'. Nothing was changed. Pass a name such as $ParameterName sailfold_test."
    }
    if ($RealDatabase -and $TestDb -eq $RealDatabase) {
        throw "Refusing the database name '$TestDb': the application's connection string uses that database. Nothing was changed. Pass a different scratch name with $ParameterName."
    }
}

function Invoke-SailfoldTestSql {
    <#
    .SYNOPSIS
      Runs one SQL statement as the superuser and returns an object with ExitCode and Output.
    .DESCRIPTION
      SQL goes through stdin so a password never appears on a command line. PGPASSWORD must already be set.
    .PARAMETER PsqlPath
      The psql program.
    .PARAMETER Username
      The PostgreSQL superuser.
    .PARAMETER Sql
      The statement, without a closing semicolon.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$PsqlPath,
        [Parameter(Mandatory)][string]$Username,
        [Parameter(Mandatory)][string]$Sql
    )
    # Windows PowerShell turns psql's error output into a terminating error under 'Stop'; keep it as text for the message.
    $ErrorActionPreference = 'Continue'
    # -q leaves out the command tags, so Output holds rows and errors only.
    $output = ($Sql | & $PsqlPath -h localhost -U $Username -d postgres -v ON_ERROR_STOP=1 -q -tA -f - 2>&1 | ForEach-Object { "$_" }) -join ' '
    [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = $output.Trim() }
}

function Initialize-SailfoldTestDatabase {
    <#
    .SYNOPSIS
      Makes the scratch database ready: creates it if missing, and drops and recreates it first when asked to.
    .PARAMETER TestDb
      The scratch database name, checked by Assert-SailfoldScratchDatabaseName.
    .PARAMETER Owner
      The role that owns a newly created database.
    .PARAMETER Psql
      Script block that runs one SQL statement as the superuser and returns an object with ExitCode and Output.
    .PARAMETER Recreate
      Drop an existing database so that the run starts empty. Connections are never forced closed.
    .PARAMETER RealDatabase
      The application's own database name, which is always refused.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][AllowEmptyString()][string]$TestDb,
        [Parameter(Mandatory)][string]$Owner,
        [Parameter(Mandatory)][scriptblock]$Psql,
        [switch]$Recreate,
        [string]$RealDatabase
    )
    Assert-SailfoldScratchDatabaseName -TestDb $TestDb -RealDatabase $RealDatabase

    $found = & $Psql "select 1 from pg_database where datname = '$TestDb'"
    if ($found.ExitCode -ne 0) {
        throw "Could not connect to PostgreSQL as the superuser: $($found.Output) Nothing was changed. Check the password, -PostgresAdmin and that the PostgreSQL service is running, then run the script again."
    }
    $exists = [bool]$found.Output
    if ($exists -and -not $Recreate) {
        Write-SailfoldHost "Scratch database '$TestDb' already exists; keeping its contents."
        return
    }
    if ($exists) {
        $dropped = & $Psql "drop database $TestDb"
        if ($dropped.ExitCode -ne 0) {
            throw "Could not drop the scratch database '$TestDb', so it was left as it was: $($dropped.Output) If it is being accessed by other users, close the other test run, psql or pgAdmin session that is connected to it and run the script again. To run against the existing contents instead, add -Reuse; to use a separate database, pass another name with -TestDb."
        }
    }
    $created = & $Psql "create database $TestDb owner $Owner $SailfoldDatabaseLocale"
    if ($created.ExitCode -ne 0) {
        $state = if ($exists) { 'The old scratch database was already dropped.' } else { 'Nothing was changed.' }
        throw "Could not create the scratch database '$TestDb': $($created.Output) $state Check that the role '$Owner' exists, then run the script again."
    }
    $verb = if ($exists) { 'Recreated' } else { 'Created' }
    Write-SailfoldHost "$verb empty scratch database '$TestDb'."
}

function Get-SailfoldTestRoleName {
    <#
    .SYNOPSIS
      Returns the name of the test-only role that owns a scratch database.
    .PARAMETER TestDb
      The scratch database name, already checked by Assert-SailfoldScratchDatabaseName.
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param([Parameter(Mandatory)][string]$TestDb)
    return $TestDb.Substring(0, [Math]::Min($TestDb.Length, 56)) + '_runner'
}

function Initialize-SailfoldTestRole {
    <#
    .SYNOPSIS
      Creates the test-only role if it is missing. It may create databases, one for each test class, and nothing more.
    .DESCRIPTION
      The role is not a superuser. The application's own role is never changed.
    .PARAMETER Role
      The role name from Get-SailfoldTestRoleName.
    .PARAMETER Psql
      Script block that runs one SQL statement as the superuser and returns an object with ExitCode and Output.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Role, [Parameter(Mandatory)][scriptblock]$Psql)
    Assert-SailfoldTestRoleName $Role
    $found = & $Psql "select 1 from pg_roles where rolname = '$Role'"
    if ($found.ExitCode -ne 0) {
        throw "Could not connect to PostgreSQL as the superuser: $($found.Output) Nothing was changed. Check the password, -PostgresAdmin and that the PostgreSQL service is running, then run the script again."
    }
    $verb = if ($found.Output) { 'alter' } else { 'create' }
    $result = & $Psql "$verb role $Role login createdb nosuperuser nocreaterole nobypassrls"
    if ($result.ExitCode -ne 0) {
        throw "Could not $verb the test role '$Role': $($result.Output) Check that -PostgresAdmin names a superuser, then run the script again."
    }
}

function Set-SailfoldTestRolePassword {
    <#
    .SYNOPSIS
      Gives the test role a password for one run, or clears it afterwards so no usable sign-in is left behind.
    .PARAMETER Role
      The role name from Get-SailfoldTestRoleName.
    .PARAMETER Password
      The run's password, letters and digits only. Leave it out to clear the password.
    .PARAMETER Psql
      Script block that runs one SQL statement as the superuser and returns an object with ExitCode and Output.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Role,
        [string]$Password,
        [Parameter(Mandatory)][scriptblock]$Psql
    )
    Assert-SailfoldTestRoleName $Role
    if ($Password -and $Password -cnotmatch '^[A-Za-z0-9]+$') {
        throw "The password for the test role '$Role' must be letters and digits only, because it goes into SQL. Nothing was changed. Generate it with New-SailfoldTestPassword."
    }
    if ($Password) {
        # A new password would break the sign-ins of a run that is still going.
        $sessions = & $Psql "select 1 from pg_stat_activity where usename = '$Role' limit 1"
        if ($sessions.ExitCode -ne 0 -or $sessions.Output) {
            throw "The test role '$Role' is in use or could not be checked: $($sessions.Output) Its password was not changed. Wait for the other test run to finish, or pass another name with -TestDb, then run the script again."
        }
    }
    $value = if ($Password) { "'$Password'" } else { 'null' }
    $result = & $Psql "alter role $Role password $value"
    if ($result.ExitCode -ne 0) {
        throw "Could not set the password of the test role '$Role': $($result.Output) Check that the PostgreSQL service is running, then run the script again."
    }
}

function New-SailfoldTestPassword {
    <#
    .SYNOPSIS
      Returns a random password of 48 hexadecimal characters for one test run.
    #>
    [CmdletBinding()]
    [OutputType([string])]
    param()
    return New-SailfoldHexPassword -ByteCount 24
}

function Assert-SailfoldTestDatabaseOwner {
    <#
    .SYNOPSIS
      Refuses a kept scratch database that the test role does not own, because the tests could not write to it.
    .PARAMETER TestDb
      The scratch database name.
    .PARAMETER Owner
      The role that must own it.
    .PARAMETER Psql
      Script block that runs one SQL statement as the superuser and returns an object with ExitCode and Output.
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$TestDb,
        [Parameter(Mandatory)][string]$Owner,
        [Parameter(Mandatory)][scriptblock]$Psql
    )
    Assert-SailfoldScratchDatabaseName -TestDb $TestDb
    $found = & $Psql "select pg_get_userbyid(datdba) from pg_database where datname = '$TestDb'"
    if ($found.ExitCode -ne 0 -or $found.Output -cne $Owner) {
        throw "The scratch database '$TestDb' is owned by '$($found.Output)', not by the test role '$Owner', so it was left as it was. Run the script with -Run and without -Reuse once to recreate it."
    }
}

function Assert-SailfoldTestRoleName {
    <#
    .SYNOPSIS
      Refuses a role name this script must not change: it goes into SQL, and only a test role's password is ever set.
    .PARAMETER Role
      The role name to check.
    #>
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Role)
    if ($Role -cnotmatch '^[a-z_][a-z0-9_]{0,62}$' -or $Role -notlike '*test*_runner') {
        throw "Refusing the role name '$Role': only a test role named after a scratch database is changed. Nothing was changed. Use Get-SailfoldTestRoleName."
    }
}
