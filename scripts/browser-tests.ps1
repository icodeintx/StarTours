param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
Push-Location $projectRoot
try {
    if (-not $SkipBuild) {
        Push-Location 'src/StarTours.Client'
        try {
            npm.cmd ci --cache ../../.local/npm-cache
            if ($LASTEXITCODE -ne 0) { throw 'Client dependency installation failed.' }
            npm.cmd run build
            if ($LASTEXITCODE -ne 0) { throw 'Client build failed.' }
        } finally { Pop-Location }
        dotnet build StarTours.sln --disable-build-servers -m:1 -nr:false
        if ($LASTEXITCODE -ne 0) { throw 'Solution build failed.' }
    }
    if (-not $env:STAR_TOURS_PLAYWRIGHT_MODULE -and -not (Test-Path 'tests/browser/node_modules/playwright-core')) {
        npm.cmd install --prefix tests/browser --ignore-scripts --no-fund --cache .local/npm-cache
        if ($LASTEXITCODE -ne 0) { throw 'Browser test dependency installation failed.' }
    }
    node --test tests/browser/journeys.test.mjs
    if ($LASTEXITCODE -ne 0) { throw 'Browser journeys failed. See the test output and any failure screenshots.' }
} finally { Pop-Location }
