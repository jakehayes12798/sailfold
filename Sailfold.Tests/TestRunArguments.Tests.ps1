$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../scripts/sailfold-test-run.ps1')

$failures = [System.Collections.Generic.List[string]]::new()
function Assert-That([bool]$Condition, [string]$Message) { if (-not $Condition) { $failures.Add($Message) } }

# The run prints each test as it finishes, so a long run does not look hung.
$arguments = Get-SailfoldTestRunArguments -TestProject 'Synthetic.Tests'
Assert-That ($arguments[0] -eq 'test') 'The first argument is not the dotnet test command.'
Assert-That ($arguments[1] -eq 'Synthetic.Tests') 'The test project path was not passed through.'
$loggerAt = [array]::IndexOf($arguments, '--logger')
Assert-That ($loggerAt -ge 0 -and $arguments[$loggerAt + 1] -eq 'console;verbosity=normal') 'The console logger at normal verbosity is missing, so progress is not printed per test.'

# A path with spaces stays one argument.
Assert-That ((Get-SailfoldTestRunArguments -TestProject 'C:\Synthetic Path\Tests')[1] -eq 'C:\Synthetic Path\Tests') 'A path with spaces was split or altered.'

# A blank path is refused with a message that names the next step.
$message = $null
try { Get-SailfoldTestRunArguments -TestProject ' ' | Out-Null } catch { $message = $_.Exception.Message }
Assert-That ($message -like '*Pass the Sailfold.Tests folder*') 'A blank test project path was not refused with an actionable message.'

# The scratch-database script uses the shared helper instead of its own dotnet test call.
$script = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '../scripts/create-test-database.ps1')
Assert-That ($script -match 'Get-SailfoldTestRunArguments') 'create-test-database.ps1 does not use Get-SailfoldTestRunArguments.'
Assert-That ($script -notmatch '&\s*dotnet\s+test') 'create-test-database.ps1 still calls dotnet test directly, bypassing the progress logger.'

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Error $_ -ErrorAction Continue }
    exit 1
}
Write-Host 'Test run argument checks passed.'
