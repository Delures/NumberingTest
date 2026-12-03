param(
    [string]$RevitVersion,

    [switch]$SkipBuild,
    [switch]$Uninstall,
    [switch]$Force
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$addinManifestSrc = Join-Path $repoRoot "Manifests\NumberingPlugin.addin"

if (-not (Test-Path $addinManifestSrc)) {
    throw "Addin manifest not found: $addinManifestSrc"
}

$knownVersions = @("2021", "2022", "2023", "2024", "2025")

# No version specified -> install/uninstall for every supported Revit version.
if ([string]::IsNullOrWhiteSpace($RevitVersion)) {
    $versions = $knownVersions
}
else {
    $normalized = $RevitVersion.Trim()
    if ($knownVersions -notcontains $normalized) {
        $allowed = $knownVersions -join ", "
        throw "Unknown Revit version '$RevitVersion'. Expected one of: $allowed (or omit the version for all)."
    }

    $versions = @($normalized)
}

# Revit locks plugin DLLs while it runs, so a live install would fail halfway.
if (-not $Uninstall -and -not $Force) {
    $runningRevit = Get-Process -Name "Revit" -ErrorAction SilentlyContinue
    if ($runningRevit) {
        throw "Revit is running. Close it before installing, or pass -Force to ignore (DLLs may be locked)."
    }
}

foreach ($ver in $versions) {
    $configuration = "R$ver"
    $addinsRoot = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$ver"
    $pluginTargetDir = Join-Path $addinsRoot "NumberingPlugin"
    $addinManifestDst = Join-Path $addinsRoot "NumberingPlugin.addin"

    if ($Uninstall) {
        if (Test-Path $addinManifestDst) { Remove-Item $addinManifestDst -Force }
        if (Test-Path $pluginTargetDir) { Remove-Item $pluginTargetDir -Recurse -Force }
        Write-Host "Uninstalled from: $addinsRoot" -ForegroundColor Yellow
        continue
    }

    if (-not $SkipBuild) {
        Write-Host "Building solution for Revit $ver ($configuration)..." -ForegroundColor Cyan
        dotnet build (Join-Path $repoRoot "NumberingPlugin.sln") -c $configuration
        if ($LASTEXITCODE -ne 0) {
            throw "Build failed for $configuration."
        }
    }

    $buildOut = Join-Path $repoRoot "src\NumberingPlugin.Revit\bin\$configuration"
    if (-not (Test-Path $buildOut)) {
        throw "Build output not found: $buildOut. Run without -SkipBuild first."
    }

    # Idempotent install: wipe the previous plugin folder so stale DLLs never linger.
    if (Test-Path $pluginTargetDir) { Remove-Item $pluginTargetDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $pluginTargetDir | Out-Null
    Copy-Item -Path (Join-Path $buildOut "*") -Destination $pluginTargetDir -Recurse -Force
    Copy-Item -Path $addinManifestSrc -Destination $addinManifestDst -Force

    Write-Host "Installed Revit $ver -> $addinsRoot" -ForegroundColor Green
}
