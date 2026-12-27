# Builds the web app (web/) so the next Gateway publish includes it. Dot-sourced by the Windows and Linux Gateway installers and by
# republish-all.ps1, before they stop anything.

function Build-SailfoldWebApp {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$RepoRoot)

    $web = Join-Path $RepoRoot 'web'
    $npm = Get-Command npm -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $npm) { throw "npm was not found on PATH, so the web app cannot be built. Install Node.js (the version in web/.node-version or later), open a new prompt and run this again. Nothing was changed." }
    foreach ($step in @(@('ci', '--no-fund', '--no-audit'), @('run', 'build'))) {
        & $npm.Source --prefix $web @step
        if ($LASTEXITCODE -ne 0) { throw "'npm $($step -join ' ')' failed in '$web' with exit code $LASTEXITCODE. Fix the error above and run this again. Nothing was changed." }
    }
}
