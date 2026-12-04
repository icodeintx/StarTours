[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidateSet(250, 1000, 10000)]
    [int]$SectorCount,
    [string]$Database
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$adminProject = Join-Path $projectRoot 'src\StarTours.Admin'
$buildArguments = @('build', $adminProject, '--disable-build-servers', '-m:1', '-nr:false', '-p:BaseOutputPath=.local/admin-tools/')
if (Test-Path (Join-Path $adminProject 'obj\project.assets.json')) { $buildArguments += '--no-restore' }
& dotnet @buildArguments
if ($LASTEXITCODE -ne 0) { throw 'Administrator build failed. See the compiler or dependency error above.' }
$adminDll = Join-Path $adminProject '.local\admin-tools\Debug\net10.0\StarTours.Admin.dll'
$adminArguments = @($adminDll, 'reset-universe', [string]$SectorCount)
if ($Database) { $adminArguments += @('--database', [System.IO.Path]::GetFullPath($Database)) }
& dotnet @adminArguments
if ($LASTEXITCODE -ne 0) { throw 'Universe reset failed. See the administrator or build error above.' }
