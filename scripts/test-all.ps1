$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    dotnet build WifiHeatMap1.sln
    if ($LASTEXITCODE -ne 0) { throw 'Solution build failed' }
    dotnet run --project tests/SmokeTests/SmokeTests.csproj
    if ($LASTEXITCODE -ne 0) { throw 'Smoke tests failed' }
} finally { Pop-Location }
