$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../scripts/sailfold-test-run.ps1')

$failures = [System.Collections.Generic.List[string]]::new()
function Assert-That([bool]$Condition, [string]$Message) { if (-not $Condition) { $failures.Add($Message) } }

# Runs the helper against a fake psql that records each statement. No PostgreSQL is needed.
function Invoke-Reset([hashtable]$Options) {
    $statements = [System.Collections.Generic.List[string]]::new()
    $exists = [bool]$Options.Exists
    $failOn = [string]$Options.FailOn
    $psql = {
        param($Sql)
        $statements.Add($Sql)
        if ($failOn -and $Sql -like "$failOn*") { return [pscustomobject]@{ ExitCode = 1; Output = 'ERROR: synthetic database is being accessed by other users.' } }
        $output = if ($Sql -like 'select*' -and $exists) { '1' } else { '' }
        [pscustomobject]@{ ExitCode = 0; Output = $output }
    }.GetNewClosure()
    $name = if ($Options.ContainsKey('TestDb')) { $Options.TestDb } else { 'synthetic_test' }
    $message = $null
    try {
        Initialize-SailfoldTestDatabase -TestDb $name -Owner 'synthetic_app' -Psql $psql -Recreate:([bool]$Options.Recreate) -RealDatabase $Options.RealDatabase 6>$null
    } catch { $message = $_.Exception.Message }
    [pscustomobject]@{ Statements = @($statements); Message = $message }
}

# A default run drops the existing database and creates it again.
$result = Invoke-Reset @{ Exists = $true; Recreate = $true }
Assert-That (-not $result.Message) "Recreating failed: $($result.Message)"
Assert-That ($result.Statements.Count -eq 3 -and $result.Statements[1] -eq 'drop database synthetic_test' -and $result.Statements[2] -eq "create database synthetic_test owner synthetic_app $SailfoldDatabaseLocale") 'An existing database was not dropped and then recreated.'

# Reuse keeps it: nothing is dropped or created.
$result = Invoke-Reset @{ Exists = $true; Recreate = $false }
Assert-That (-not $result.Message -and $result.Statements.Count -eq 1) 'Reusing an existing database ran more than the existence check.'

# A missing database is created, with nothing to drop.
foreach ($recreate in $true, $false) {
    $result = Invoke-Reset @{ Exists = $false; Recreate = $recreate }
    Assert-That (-not $result.Message -and $result.Statements.Count -eq 2 -and $result.Statements[1] -like 'create database*') "A missing database was not simply created (Recreate=$recreate)."
}

# Names the run must not touch are refused before any statement runs.
foreach ($name in 'sailfold', '', 'Synthetic_Test', 'test; drop database sailfold', '1test', ('test' + 'x' * 60)) {
    $result = Invoke-Reset @{ TestDb = $name; Exists = $true; Recreate = $true }
    Assert-That ($result.Statements.Count -eq 0 -and $result.Message -like '*Nothing was changed*-TestDb*') "The name '$name' was not refused with a next step before touching the database."
}
$result = Invoke-Reset @{ TestDb = 'synthetic_test'; RealDatabase = 'synthetic_test'; Exists = $true; Recreate = $true }
Assert-That ($result.Statements.Count -eq 0 -and $result.Message -like "*application's connection string uses that database*") "The application's own database was not refused."

# A quoted, padded or aliased database name is read as the parser reads it, so the guard still refuses it.
foreach ($setting in 'Database="synthetic_test"', "Database='synthetic_test'", 'Database= synthetic_test ', 'DB=synthetic_test', 'database="synthetic_test"') {
    $connection = Get-SailfoldTestConnection -ConnectionString "Host=localhost;Username=synthetic_app;$setting" -TestDb 'synthetic_test'
    Assert-That ($connection.Database -ceq 'synthetic_test') "The database name was not read from '$setting'."
    $result = Invoke-Reset @{ TestDb = 'synthetic_test'; RealDatabase = $connection.Database; Exists = $true; Recreate = $true }
    Assert-That ($result.Statements.Count -eq 0) "The application's own database written as '$setting' was not refused."
}
# The test connection string keeps a value containing ';' intact and names only the scratch database.
$connection = Get-SailfoldTestConnection -ConnectionString 'Host=localhost;DB=synthetic_app_db;Password="a;b"' -TestDb 'synthetic_test'
$check = New-Object System.Data.Common.DbConnectionStringBuilder
$check.set_ConnectionString($connection.TestConnectionString)
Assert-That ($check['Password'] -ceq 'a;b' -and $check['Database'] -ceq 'synthetic_test' -and -not $check.ContainsKey('DB')) 'The test connection string was not rebuilt correctly.'
$message = $null
try { Get-SailfoldTestConnection -ConnectionString 'Host="unterminated' -TestDb 'synthetic_test' } catch { $message = $_.Exception.Message }
Assert-That ($message -like '*could not be parsed*Nothing was changed*') 'An unparseable connection string was not refused with a next step.'

# A database in use is left alone, and the message names the cause and the ways forward.
$result = Invoke-Reset @{ Exists = $true; Recreate = $true; FailOn = 'drop database' }
Assert-That ($result.Message -like '*being accessed by other users*close the other*-Reuse*-TestDb*') 'An in-use database was not refused with the cause and next step.'
Assert-That (-not ($result.Statements -like 'create database*')) 'A create was attempted after the drop failed.'
Assert-That (-not ($result.Statements -match 'force')) 'The drop tried to force connections closed.'

# Failures say what state the database is in.
$result = Invoke-Reset @{ Exists = $true; Recreate = $true; FailOn = 'create database' }
Assert-That ($result.Message -like '*already dropped*run the script again*') 'A failed create after a drop did not say the old database is gone.'
$result = Invoke-Reset @{ Exists = $true; Recreate = $true; FailOn = 'select' }
Assert-That ($result.Statements.Count -eq 1 -and $result.Message -like '*Could not connect*Nothing was changed*') 'A failed connection was not reported before any change.'

# The script recreates only for a test run that did not ask to reuse, and checks the name before asking for a password.
$script = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '../scripts/create-test-database.ps1')
Assert-That ($script -match [regex]::Escape('-Recreate:($Run -and -not $Reuse)')) 'create-test-database.ps1 does not recreate by default on -Run, or ignores -Reuse.'
$check = $script.IndexOf('Assert-SailfoldScratchDatabaseName')
Assert-That ($check -ge 0 -and $check -lt $script.IndexOf('Read-Host')) 'create-test-database.ps1 does not check the database name before asking for the password.'

# SQL reaches psql on stdin, so a password in it never appears on a command line.
$folder = Join-Path ([IO.Path]::GetTempPath()) "sailfold-psql-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $folder | Out-Null
try {
    $fake = Join-Path $folder 'fake-psql.ps1'
    Set-Content -LiteralPath $fake -Value '"$args" | Set-Content "$PSScriptRoot/args.txt"; @($input) | Set-Content "$PSScriptRoot/stdin.txt"; ''synthetic row''; exit 0'
    $result = Invoke-SailfoldTestSql -PsqlPath $fake -Username 'postgres' -Sql "alter role synthetic_test_runner password 'syntheticpassword1'"
    Assert-That ($result.ExitCode -eq 0 -and $result.Output -ceq 'synthetic row') 'The result of psql was not returned.'
    Assert-That ((Get-Content -Raw (Join-Path $folder 'args.txt')) -notmatch 'syntheticpassword1|alter role') 'The SQL was passed on the command line.'
    Assert-That ((Get-Content -Raw (Join-Path $folder 'stdin.txt')) -match 'syntheticpassword1') 'The SQL did not reach psql on stdin.'
} finally { Remove-Item -LiteralPath $folder -Recurse -Force }
Assert-That ($script -match 'Invoke-SailfoldTestSql' -and $script -notmatch '-tAc') 'create-test-database.ps1 does not send its SQL through Invoke-SailfoldTestSql.'

# The test role: named after the scratch database, created once, never a superuser, and its password set and cleared.
$role = Get-SailfoldTestRoleName 'synthetic_test'
Assert-That ($role -ceq 'synthetic_test_runner') 'The test role is not named after the scratch database.'
Assert-That ((Get-SailfoldTestRoleName ('test' + 'x' * 59)).Length -le 63) 'A long database name gave a role name PostgreSQL would cut.'

function Invoke-Role([scriptblock]$Action, [string]$Found = '', [string]$FailOn = '') {
    $statements = [System.Collections.Generic.List[string]]::new()
    $psql = {
        param($Sql)
        $statements.Add($Sql)
        if ($FailOn -and $Sql -like "$FailOn*") { return [pscustomobject]@{ ExitCode = 1; Output = 'ERROR: synthetic failure.' } }
        [pscustomobject]@{ ExitCode = 0; Output = $(if ($Sql -like 'select*') { $Found } else { '' }) }
    }.GetNewClosure()
    $message = $null
    try { & $Action $psql } catch { $message = $_.Exception.Message }
    [pscustomobject]@{ Statements = @($statements); Message = $message }
}

foreach ($case in @(@{ Found = ''; Verb = 'create' }, @{ Found = '1'; Verb = 'alter' })) {
    $result = Invoke-Role { param($p) Initialize-SailfoldTestRole -Role $role -Psql $p } -Found $case.Found
    Assert-That (-not $result.Message -and $result.Statements[1] -ceq "$($case.Verb) role $role login createdb nosuperuser nocreaterole nobypassrls") "The test role was not set up by '$($case.Verb)' with only the right to create databases."
}
$result = Invoke-Role { param($p) Initialize-SailfoldTestRole -Role 'sailfold' -Psql $p }
Assert-That ($result.Statements.Count -eq 0 -and $result.Message -like '*Nothing was changed*') "The application's role name was not refused."

$result = Invoke-Role { param($p) Set-SailfoldTestRolePassword -Role $role -Password 'abc123' -Psql $p }
Assert-That (-not $result.Message -and $result.Statements[-1] -ceq "alter role $role password 'abc123'") 'The run password was not set.'
$result = Invoke-Role { param($p) Set-SailfoldTestRolePassword -Role $role -Password 'abc123' -Psql $p } -Found '1'
Assert-That ($result.Message -like '*in use*Wait for the other test run*' -and -not ($result.Statements -like 'alter*')) 'The password of a role another run is using was changed.'
$result = Invoke-Role { param($p) Set-SailfoldTestRolePassword -Role $role -Psql $p } -Found '1'
Assert-That (-not $result.Message -and $result.Statements[-1] -ceq "alter role $role password null") 'The password was not cleared after the run.'
$result = Invoke-Role { param($p) Set-SailfoldTestRolePassword -Role $role -Password "a'; drop role x; --" -Psql $p }
Assert-That ($result.Statements.Count -eq 0 -and $result.Message -like '*letters and digits only*') 'A password that would change the SQL was not refused.'
$first = New-SailfoldTestPassword
Assert-That ($first -cmatch '^[0-9a-f]{48}$' -and $first -cne (New-SailfoldTestPassword)) 'The run password is not random hexadecimal.'

# A kept database that another role owns is refused with the way out.
$result = Invoke-Role { param($p) Assert-SailfoldTestDatabaseOwner -TestDb 'synthetic_test' -Owner $role -Psql $p } -Found 'synthetic_app'
Assert-That ($result.Message -like "*owned by 'synthetic_app'*without -Reuse*") 'A database owned by another role was not refused with a next step.'
$result = Invoke-Role { param($p) Assert-SailfoldTestDatabaseOwner -TestDb 'synthetic_test' -Owner $role -Psql $p } -Found $role
Assert-That (-not $result.Message) "The role's own database was refused: $($result.Message)"

# The test connection signs in as the test role only, however the application spelled its own sign-in.
$connection = Get-SailfoldTestConnection -ConnectionString 'Host=localhost;Database=synthetic_app_db;User ID=synthetic_app;PWD=app-secret' -TestDb 'synthetic_test' -Username $role -Password 'abc123'
$check = New-Object System.Data.Common.DbConnectionStringBuilder
$check.set_ConnectionString($connection.TestConnectionString)
Assert-That ($check['Username'] -ceq $role -and $check['Password'] -ceq 'abc123' -and -not $check.ContainsKey('User ID') -and -not $check.ContainsKey('PWD')) "The application's sign-in survived in the test connection string."

# The restore test drops its scratch database, so it refuses the live one's name before downloading or asking for anything.
$restoreTest = Join-Path $PSScriptRoot '../scripts/restore-test.ps1'
$savedSecretId = $env:Sailfold__Database__ConnectionStringSecretId
$savedToken = $env:BWS_ACCESS_TOKEN
try {
    $env:Sailfold__Database__ConnectionStringSecretId = '00000000-0000-0000-0000-000000000001'
    $env:BWS_ACCESS_TOKEN = 'synthetic-token'
    function global:bws {
        '{"value":"Host=localhost;Username=synthetic_app;Database=synthetic_test_live"}'
        $global:LASTEXITCODE = 0
    }
    foreach ($case in @{ Scratch = 'synthetic_test_live'; Expected = '*connection string uses that database*-Scratch*' },
        @{ Scratch = 'sailfold'; Expected = "*must contain 'test'*-Scratch*" }) {
        $message = $null
        try { & $restoreTest -Scratch $case.Scratch -PgBin 'synthetic-bin' 6>$null } catch { $message = $_.Exception.Message }
        Assert-That ($message -like $case.Expected) "The restore test did not refuse the scratch name '$($case.Scratch)': $message"
    }
} finally {
    Remove-Item Function:\bws -ErrorAction SilentlyContinue
    $env:Sailfold__Database__ConnectionStringSecretId = $savedSecretId
    $env:BWS_ACCESS_TOKEN = $savedToken
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Error $_ -ErrorAction Continue }
    exit 1
}
Write-Host 'Test database reset checks passed.'
