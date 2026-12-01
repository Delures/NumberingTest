param(
    [ValidateSet("2021", "2022", "2023", "2024", "2025")]
    [string]$RevitVersion = "2024"
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$configuration = "R$RevitVersion"

Write-Host "Building solution for Revit $RevitVersion ($configuration)..." -ForegroundColor Cyan
dotnet build "$repoRoot\NumberingPlugin.sln" -c $configuration
if ($LASTEXITCODE -ne 0) {
    throw "Build failed for $configuration."
}

$buildOut = Join-Path $repoRoot "src\NumberingPlugin.Revit\bin\$configuration"
$addinsRoot = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$RevitVersion"
$pluginTargetDir = Join-Path $addinsRoot "NumberingPlugin"
$addinManifestSrc = Join-Path $repoRoot "Manifests\NumberingPlugin.addin"
$addinManifestDst = Join-Path $addinsRoot "NumberingPlugin.addin"

New-Item -ItemType Directory -Force -Path $pluginTargetDir | Out-Null
Copy-Item -Path (Join-Path $buildOut "*") -Destination $pluginTargetDir -Recurse -Force
Copy-Item -Path $addinManifestSrc -Destination $addinManifestDst -Force

Write-Host "Installed successfully into: $addinsRoot" -ForegroundColor Green
