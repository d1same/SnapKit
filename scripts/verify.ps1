$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
    Write-Host "=== 1/3 Release Build (0 warnings, 0 errors) ==="
    dotnet build SnapKit.csproj -c Release --no-restore -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Release build failed with exit code $LASTEXITCODE."
        exit $LASTEXITCODE
    }

    Write-Host ""
    Write-Host "=== 2/3 Core Unit Tests ==="
    $env:DOTNET_ROLL_FORWARD = "Major"
    dotnet test tests/SnapKit.Core.Tests/SnapKit.Core.Tests.csproj -c Release --no-restore -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Core unit tests failed with exit code $LASTEXITCODE."
        exit $LASTEXITCODE
    }

    Write-Host ""
    Write-Host "=== 3/3 FEATURES.md Path Integrity ==="
    if (-not (Test-Path "FEATURES.md")) {
        Write-Error "FEATURES.md is missing from repository root."
        exit 1
    }
    $paths = Select-String -Path "FEATURES.md" -Pattern '`(app/[^`]+|core/[^`]+|\.github/[^`]+|scripts/[^`]+)`' -AllMatches |
        ForEach-Object { $_.Matches } |
        ForEach-Object { $_.Groups[1].Value } |
        Sort-Object -Unique
    $missing = @($paths | Where-Object { -not (Test-Path (Join-Path $repoRoot $_)) })
    Write-Host "Checked $($paths.Count) paths in FEATURES.md. Missing: $($missing.Count)"
    if ($missing.Count -gt 0) {
        $missing | ForEach-Object { Write-Host "  MISSING: $_" }
        exit 1
    }

    Write-Host ""
    Write-Host "ALL CHECKS PASSED."
}
finally {
    Pop-Location
}
