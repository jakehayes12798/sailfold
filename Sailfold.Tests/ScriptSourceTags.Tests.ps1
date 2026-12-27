# Checks the source tags of scripts/sailfold-console.ps1, and that no script writes a message without them.
# Run with pwsh, and again with Windows PowerShell. Needs no database, bws or elevation.
$ErrorActionPreference = 'Stop'
$scripts = (Resolve-Path (Join-Path $PSScriptRoot '../scripts')).Path
$helper = Join-Path $scripts 'sailfold-console.ps1'
. $helper

function Assert-True($Condition, [string]$Message) { if (-not $Condition) { throw "Assertion failed: $Message" } }

# Returns one line of text for each message a script writes without the shared helper.
function Get-UntaggedMessage([string]$Path) {
    $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile($Path, [ref]$null, [ref]$errors)
    if ($errors) { throw "Could not parse '$Path': $($errors[0].Message) Fix the syntax error, then run this test again." }
    $name = Split-Path -Leaf $Path
    $usesHelper = $false
    $dotSourcesHelper = $false
    foreach ($node in $ast.FindAll({ param($n) $n -is [Management.Automation.Language.CommandAst] -or $n -is [Management.Automation.Language.InvokeMemberExpressionAst] }, $true)) {
        $text = $node.Extent.Text
        $bad = $false
        if ($node -is [Management.Automation.Language.CommandAst]) {
            $command = "$($node.GetCommandName())" -replace '^.*\\', ''
            if ($node.InvocationOperator -eq 'Dot' -and $text -like '*sailfold-console.ps1*') { $dotSourcesHelper = $true }
            if ($command -match '^(Write|Read|Add)-Sailfold(Host|Warning|Error|Verbose|SourceTag)$|^Get-SailfoldSourceTag$') { $usesHelper = $true }
            if ($command -in 'Write-Host', 'Write-Warning', 'Write-Error', 'Write-Verbose', 'Write-Debug', 'Write-Information', 'Out-Host') { $bad = $true }
            if ($command -eq 'Read-Host') { $bad = $text -notlike '*Add-SailfoldSourceTag*' }
            if ($command -in 'Add-Content', 'Tee-Object') { $bad = $text -notmatch '(Get|Add)-SailfoldSourceTag' }
        } else {
            $target = "$($node.Expression.Extent.Text).$($node.Member.Extent.Text)"
            if ($target -match '^\[(System\.)?Console\](::(Error|Out))?\.Write|^\$Host\.UI\.Write') { $bad = $true }
            if ($target -match '\]\.Append(AllText|AllLines)$') { $bad = $text -notmatch '(Get|Add)-SailfoldSourceTag' }
        }
        if ($bad) { "$name line $($node.Extent.StartLineNumber): $text" }
    }
    if ($usesHelper -and -not $dotSourcesHelper) { "$name uses the helper without dot-sourcing sailfold-console.ps1." }
}

# --== Every script writes its messages through the helper ==-- #
$untagged = @(Get-ChildItem $scripts -Recurse -Filter *.ps1 | Where-Object Name -ne 'sailfold-console.ps1' | ForEach-Object { Get-UntaggedMessage $_.FullName })
Assert-True (-not $untagged.Count) ("these messages have no source tag. Use the functions in scripts/sailfold-console.ps1:`n" + ($untagged -join "`n"))

$temp = Join-Path ([IO.Path]::GetTempPath()) ('ge-tags-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $temp | Out-Null
$savedPassword = $env:PGPASSWORD
$savedNoColor = $env:NO_COLOR
try {
    # The check itself must notice an untagged message of each kind.
    $offender = Join-Path $temp 'offender.ps1'
    Set-Content -LiteralPath $offender -Value @'
Write-Host 'x'
Write-Warning 'x'
Read-Host 'x'
Add-Content -Path log -Value 'x'
[Console]::Error.WriteLine('x')
[IO.File]::AppendAllText('log', 'x')
Write-SailfoldHost 'x'
'@
    $found = @(Get-UntaggedMessage $offender)
    Assert-True ($found.Count -eq 7) "the check must report all 7 offences, got: $($found -join '; ')"

    # --== Tags, streams and pipeline output ==-- #
    $sample = Join-Path $temp 'sample.ps1'
    Set-Content -LiteralPath $sample -Value @"
param([switch]`$Color)
. '$helper'
if (`$Color) { function Test-SailfoldColor { `$true } } else { function Test-SailfoldColor { `$false } }
function Write-Step(`$text) { Write-SailfoldHost "==> `$text" -Depth 1 }
function Invoke-Dump {
    Write-SailfoldHost 'first' -ForegroundColor Green # marker-first
    Write-Step 'step' # marker-step
    Write-SailfoldWarning 'careful' # marker-warning
    Write-SailfoldHost ''
    'returned value'
}
function Invoke-Failure { throw 'synthetic failure' } # marker-throw
Invoke-Dump
Write-SailfoldHost 'top level' # marker-top
try { Invoke-Failure } catch { Write-SailfoldHost 'caught' -ErrorRecord `$_ }
Add-SailfoldSourceTag 'prompt' # marker-prompt
"@
    $source = Get-Content -LiteralPath $sample
    function Get-Line([string]$Marker) { 1 + [Array]::FindIndex([string[]]$source, [Predicate[string]] { param($l) $l.EndsWith("# $Marker") }) }

    $records = @(& $sample *>&1)
    $messages = @($records | Where-Object { $_ -is [Management.Automation.InformationRecord] } | ForEach-Object { "$($_.MessageData.Message)" })
    $warnings = @($records | Where-Object { $_ -is [Management.Automation.WarningRecord] } | ForEach-Object { $_.Message })
    $output = @($records | Where-Object { $_ -is [string] })
    $expected = @(
        "[sample.ps1:$(Get-Line 'marker-first') Invoke-Dump] first"
        "[sample.ps1:$(Get-Line 'marker-step') Invoke-Dump] ==> step"
        ''
        "[sample.ps1:$(Get-Line 'marker-top')] top level"
        "[sample.ps1:$(Get-Line 'marker-throw') Invoke-Failure] caught"
    )
    Assert-True (($messages -join "`n") -ceq ($expected -join "`n")) "host messages were:`n$($messages -join "`n")"
    Assert-True ($warnings.Count -eq 1 -and $warnings[0] -ceq "[sample.ps1:$(Get-Line 'marker-warning') Invoke-Dump] careful") "warning was: $warnings"
    Assert-True ($output.Count -eq 2 -and $output[0] -ceq 'returned value' -and $output[1] -ceq "[sample.ps1:$(Get-Line 'marker-prompt')] prompt") "pipeline output was: $($output -join ' | ')"

    # --== Reading logs ==-- #
    $sampleLog = Join-Path $temp 'read.log'
    $lines = '[a-b.ps1:12 Invoke-Dump] tagged', '[interactive:1] typed', 'written before tags', '[2026-01-02T03:04:05.0000000+00:00] probe', 'kept [a.ps1:1] inside'
    Set-Content -LiteralPath $sampleLog -Value $lines
    $expected = 'tagged', 'typed', 'written before tags', '[2026-01-02T03:04:05.0000000+00:00] probe', 'kept [a.ps1:1] inside'
    Assert-True ((@(Read-SailfoldLogLine $sampleLog) -join "`n") -ceq ($expected -join "`n")) 'only a leading source tag is removed'

    # --== Colour ==-- #
    $records = @(& $sample -Color 6>&1 3>$null | Where-Object { $_ -is [Management.Automation.InformationRecord] })
    $tags = @($records | Where-Object { "$($_.MessageData.Message)" -like '`[sample.ps1*Invoke-Dump`] ' })
    Assert-True ($tags.Count -eq 2 -and $tags[0].MessageData.ForegroundColor -eq $tags[1].MessageData.ForegroundColor -and $tags[0].MessageData.NoNewLine) 'one function keeps one tag colour'
    Assert-True (($records | Where-Object { $_.MessageData.Message -eq 'first' }).MessageData.ForegroundColor -eq 'Green') 'the message keeps its own colour'
    $key = [pscustomobject]@{ File = 'backup-guardianeye.ps1'; Line = 1; Function = 'Invoke-Dump' }
    $color = Get-SailfoldSourceColor $key
    $key.Line = 99
    Assert-True ((Get-SailfoldSourceColor $key) -eq $color -and $color -eq 'DarkGreen') "the colour depends only on script and function and never changes between runs (got $color)"
    Assert-True (Test-SailfoldColor -NoColor '' -Redirected $false) 'colour is on for a terminal'
    Assert-True (-not (Test-SailfoldColor -NoColor '1' -Redirected $false)) 'NO_COLOR turns colour off'
    Assert-True (-not (Test-SailfoldColor -NoColor '' -Redirected $true)) 'redirected output has no colour'

    $shell = (Get-Process -Id $PID).Path
    $plain = Join-Path $temp 'plain.ps1'
    Set-Content -LiteralPath $plain -Value ". '$helper'`nWrite-SailfoldHost 'redirected' -ForegroundColor Green"
    $env:NO_COLOR = $null
    $captured = & $shell -NoProfile -ExecutionPolicy Bypass -File $plain | Out-String
    Assert-True ($captured.Trim() -ceq '[plain.ps1:2] redirected') "redirected output must be plain text, got: $captured"

    # --== A real script: the backup, failing before it reaches any database ==-- #
    $env:PGPASSWORD = 'synthetic-backup-password'
    $backup = Join-Path $scripts 'backup-guardianeye.ps1'
    $console = & $shell -NoProfile -ExecutionPolicy Bypass -File $backup -SkipUpload -PgBin (Join-Path $temp 'no-postgres') -LocalDir (Join-Path $temp 'dumps') -LogDir (Join-Path $temp 'logs') | Out-String
    Assert-True ($LASTEXITCODE -eq 1) "the backup without pg_dump must fail: $console"
    $log = (Get-Content -LiteralPath (Join-Path $temp 'logs/guardianeye-backup.log') -Raw).TrimEnd()
    Assert-True ($log -match '^\[sailfold-backup-dump\.ps1:\d+ Invoke-SailfoldDump\] \d{4}-\d\d-\d\d \d\d:\d\d:\d\dZ FAILED: ') "the log entry must start with where it failed: $log"
    $read = @(Read-SailfoldLogLine (Join-Path $temp 'logs/guardianeye-backup.log'))[0]
    Assert-True ($read -match '^\d{4}-\d\d-\d\d \d\d:\d\d:\d\dZ FAILED: ') "the reader must drop the tag: $read"
    Assert-True ($console -notmatch 'synthetic-backup-password' -and $log -notmatch 'synthetic-backup-password') 'no secret is shown or logged'

    Write-Output "Script source tag checks passed under PowerShell $($PSVersionTable.PSVersion)."
} finally {
    $env:PGPASSWORD = $savedPassword
    $env:NO_COLOR = $savedNoColor
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
exit 0
