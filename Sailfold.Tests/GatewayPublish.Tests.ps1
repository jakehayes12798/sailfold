# Publishes the Gateway and fails when the output carries Playwright or the Bills Lens, which holds the bill sources and
# provider logins. The Gateway references Sailfold.Lens.Bills.History only. Needs the .NET SDK; no database.
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../Sailfold.Gateway/Sailfold.Gateway.csproj'
$output = Join-Path ([IO.Path]::GetTempPath()) ('ge-gateway-publish-' + [guid]::NewGuid().ToString('N'))
try {
    & dotnet publish $project -c Release -o $output --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish of '$project' failed with exit code $LASTEXITCODE. Fix the build error above, then run this test again." }

    # Guards against a check that passes because nothing was published where it looked.
    foreach ($required in 'GuardianEye.Gateway.dll', 'GuardianEye.Gateway.deps.json', 'Sailfold.Lens.Bills.History.dll') {
        if (-not (Test-Path (Join-Path $output $required))) { throw "The Gateway publish output has no '$required'. Check the project references in Sailfold.Gateway.csproj." }
    }

    $forbidden = @(Get-ChildItem -LiteralPath $output -Recurse -Force |
        Where-Object { $_.Name -match 'playwright' -or $_.Name -match '^GuardianEye\.Lens\.Bills\.(dll|exe)$' } |
        ForEach-Object { [IO.Path]::GetRelativePath($output, $_.FullName) })
    if ((Get-Content -LiteralPath (Join-Path $output 'GuardianEye.Gateway.deps.json') -Raw) -match 'playwright|"GuardianEye\.Lens\.Bills/') {
        $forbidden += 'GuardianEye.Gateway.deps.json names Playwright or Sailfold.Lens.Bills'
    }
    if ($forbidden.Count) {
        throw "The Gateway publish output must not contain Playwright or the Bills Lens, but has:`n$(($forbidden | Select-Object -First 10) -join "`n")`nMove what the Gateway needs into Sailfold.Lens.Bills.History and remove the project or package reference that brought these in (dotnet nuget why $project Microsoft.Playwright shows the path)."
    }
} finally {
    Remove-Item -LiteralPath $output -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host 'Gateway publish has no Playwright or Bills Lens: passed'
