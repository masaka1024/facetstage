# Makes the projects with which FacetStage and MMD are compared at the end of stages 3 and 4, with FacetStage's own editing and saving, and compares what MMD has saved again.
#   powershell -ExecutionPolicy Bypass -File tools\exchange.ps1 [-Out <folder>] [-Only dance,ray_changed] [-NoBuild]    writes them, with a list of what each contains and what to do with it
#   powershell -ExecutionPolicy Bypass -File tools\exchange.ps1 -Compare [-Out <folder>] [-Only ...] [-NoBuild]          compares <Out>\name.pmm and .emm with those of the same name in <Out>\MMD
# What was seen before (tools\exchange\KnownDifferences.cs) is told apart from what is new. The projects of stage 4 are backdrop, backdrop_hidden, effects and emd.
# Of emd it also asks that MME has taken over what the .emd beside the model says, and for the .emd that MME itself has saved into the folder MMD.
# Says so when a file of MMD is older than ours, as after writing the projects again.
# MMD is not started. Whoever works it opens each project and saves it under the same name into the folder MMD, as the list says.
# Ends with 0 when all is well, 1 when something new differs or could not be made, 2 when files of MMD are still missing.
param([string]$Out, [string[]]$Only, [switch]$Compare, [switch]$NoBuild)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$root = Split-Path $PSScriptRoot
if (-not $Out) { $Out = Join-Path $root 'out\exchange' }
if ($Only) { $Only = $Only -split ',' } # As one text when called with -File.
$tool = Join-Path $root 'tools\exchange\bin\Release\net10.0\FacetStage.Exchange.exe'
if (-not $NoBuild) {
    dotnet build (Join-Path $root 'tools\exchange') -c Release -v quiet -nologo
    if ($LASTEXITCODE -ne 0) { exit 1 }
}

if (-not $Compare) {
    $arguments = @('write', $Out) + $(if ($Only) { '--only', ($Only -join ',') })
    & $tool $arguments
    exit $LASTEXITCODE
}

$differs = $false
$missing = $false
# The _before ones are where a motion is still to be read.
$projects = @(Get-ChildItem $Out -Filter *.pmm | Where-Object { $_.BaseName -notlike '*_before' -and (-not $Only -or $Only -contains $_.BaseName) } | Sort-Object Name)
if (-not $projects) { Write-Output "Nothing to compare in $Out"; exit 1 }
foreach ($project in $projects) {
    $saved = Join-Path $Out "MMD\$($project.Name)"
    if (-not (Test-Path -LiteralPath $saved)) {
        Write-Output "-- $($project.Name): not saved by MMD yet"
        $missing = $true
        continue
    }

    Write-Output "== $($project.Name)"
    & $tool compare $project.FullName $saved
    if ($LASTEXITCODE -ne 0) { $differs = $true }
}

exit $(if ($differs) { 1 } elseif ($missing) { 2 } else { 0 })
