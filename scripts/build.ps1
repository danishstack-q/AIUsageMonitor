param(
    [string]$Configuration = "Release",
    [string]$OutputDir = "dist",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $RepoRoot
try {
    dotnet restore AIUsageMonitor.sln
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    if (-not $SkipTests) {
        dotnet test AIUsageMonitor.sln -c $Configuration --no-restore
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }

    dotnet publish AIUsageMonitor.csproj -c $Configuration -o $OutputDir --no-restore
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $exePath = Join-Path (Join-Path $RepoRoot $OutputDir) "AIUsageMonitor.exe"
    Write-Host "Published single-file executable to $exePath"
}
finally {
    Pop-Location
}
