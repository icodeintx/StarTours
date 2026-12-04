param([switch]$SkipClientBuild, [string]$SavePath)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'commands.ps1')
Push-Location $projectRoot
try {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_CLI_HOME = Join-Path $projectRoot '.local\dotnet'
    if (-not $SkipClientBuild) {
        Push-Location 'src\StarTours.Client'
        try {
            if (-not (Test-Path 'node_modules\@angular\build') -or -not (Test-Path 'node_modules\@microsoft\signalr')) {
                if (Test-Path 'package-lock.json') { npm ci } else { npm install }
                if ($LASTEXITCODE -ne 0) { throw 'Frontend dependency installation failed.' }
            }
            npm run build
            if ($LASTEXITCODE -ne 0) { throw 'Frontend build failed.' }
        } finally { Pop-Location }
    }
    if (-not (Test-Path 'src\StarTours.Web\wwwroot\index.html')) { throw 'Build the Angular client before starting.' }
    if ($SavePath) { $env:Game__SavePath = [System.IO.Path]::GetFullPath($SavePath) }
    dotnet build src\StarTours.Web --disable-build-servers -m:1 -nr:false
    if ($LASTEXITCODE -ne 0) { throw 'Backend restore/build failed. See the NuGet or compiler errors above.' }
    dotnet run --project src\StarTours.Web --no-build --no-restore --launch-profile StarTours
    if ($LASTEXITCODE -ne 0) { throw 'The game server exited with an error.' }
} finally { Pop-Location }
