param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path,
    [string]$DotnetExe = ""
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($DotnetExe)) {
    $userDotnet = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
    if (Test-Path $userDotnet) {
        $DotnetExe = $userDotnet
    } else {
        $DotnetExe = "dotnet"
    }
}

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "  Lumia Studio Full Local Verification Suite" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan

Write-Host "`n[1/4] Verifying Shaders, FXC Safety & Bundle Sync..." -ForegroundColor Yellow
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $RepoRoot "Tools\verify_shaders.ps1") -RepoRoot $RepoRoot
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "`n[2/4] Building Native C++ ReShade 6 Bridge..." -ForegroundColor Yellow
& cmd /c (Join-Path $RepoRoot "Bridge\build_bridge.bat")
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "`n[3/4] Building & Running C# Unit + ABI Tests..." -ForegroundColor Yellow
$testProj = Join-Path $RepoRoot "Tests\LumiaStudio.Tests\LumiaStudio.Tests.csproj"
& $DotnetExe build $testProj -c Release --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& (Join-Path $RepoRoot "Tests\LumiaStudio.Tests\bin\Release\LumiaStudio.Tests.exe")
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "`n[4/4] Building Dalamud Plugin (LumiaStudio.csproj)..." -ForegroundColor Yellow
$pluginProj = Join-Path $RepoRoot "LumiaStudio\LumiaStudio.csproj"
$pluginOut  = Join-Path $RepoRoot "LumiaStudio\out"
& $DotnetExe build $pluginProj -c Release --no-restore -o $pluginOut
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "`n============================================================" -ForegroundColor Green
Write-Host "  ALL 4 VERIFICATION STAGES PASSED!" -ForegroundColor Green
Write-Host "============================================================" -ForegroundColor Green
exit 0
