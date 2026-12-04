# Register shortcuts in this PowerShell session; no profile or PATH changes.
$starToursResetScript = Join-Path $PSScriptRoot 'reset-universe.ps1'
$starToursResetFunction = {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory, Position = 0)]
        [ValidateSet(250, 1000, 10000)]
        [int]$SectorCount,
        [string]$Database
    )
    & $starToursResetScript -SectorCount $SectorCount -Database $Database
}.GetNewClosure()
Set-Item -Path Function:\global:reset-universe -Value $starToursResetFunction
