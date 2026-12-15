$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dist = Join-Path $root "dist"
$fpo  = "$env:USERPROFILE\.nuget\packages\microsoft.netframework.referenceassemblies.net472\1.0.3\build\.NETFramework\v4.7.2"
$dotnet = "E:\dev\dotnet\dotnet.exe"

Write-Host "=== [1/5] Building AME-ZERO v7.0 native ame_kernel.dll (692 exports) & ame_watchdog.exe ==="
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root "native\build_native.ps1")
if ($LASTEXITCODE -ne 0) { throw "Native build failed" }

Write-Host "=== [2/5] Building AmeRuntime.dll ==="
& $dotnet build (Join-Path $root "runtime\AmeRuntime.csproj") -c Release -p:FrameworkPathOverride="$fpo" -p:NuGetAudit=false -nodeReuse:false -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw "AmeRuntime build failed" }
New-Item -ItemType Directory -Force -Path (Join-Path $dist "runtime") | Out-Null
Copy-Item (Join-Path $root "runtime\bin\Release\net472\AmeRuntime.dll") (Join-Path $dist "runtime\AmeRuntime.dll") -Force
Copy-Item (Join-Path $root "runtime\bin\Release\net472\Ame.Api.dll") (Join-Path $dist "runtime\Ame.Api.dll") -Force
Copy-Item (Join-Path $root "runtime\bin\Release\net472\Ame.Api.Unity.dll") (Join-Path $dist "runtime\Ame.Api.Unity.dll") -Force
# AmeRuntime's managed closure that Sinmai_Data\Managed lacks. HarmonyX 2.10 and MonoMod 22 are
# compiled against Mono.Cecil 0.10.4.0, so exactly that build ships (ame_mono.h preloads the same names).
foreach ($dep in "0Harmony", "MonoMod.RuntimeDetour", "MonoMod.Utils", "Mono.Cecil", "SinMod.Api") {
    Copy-Item (Join-Path $root "refs\harmony\$dep.dll") (Join-Path $dist "runtime\$dep.dll") -Force
}

Write-Host "=== [3/5] Building AmeLauncher.exe ==="
& $dotnet build (Join-Path $root "launcher\AmeLauncher.csproj") -c Release -p:FrameworkPathOverride="$fpo" -p:NuGetAudit=false -nodeReuse:false -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw "AmeLauncher build failed" }

Write-Host "=== [4/5] Building native Ame.Api plugins ==="
foreach ($pluginId in "hide-perfect-fx", "ame-hud", "ame-stats") {
    $pluginBuild = Join-Path $root "plugins\$pluginId\Build.ps1"
    $pluginStage = Join-Path $dist "mods\$pluginId"
    if (Test-Path -LiteralPath $pluginBuild) {
        & powershell -NoProfile -ExecutionPolicy Bypass -File $pluginBuild -Output $pluginStage
        if ($LASTEXITCODE -ne 0) { throw "Native plugin build failed: $pluginId" }
    }
}

Write-Host "=== [5/5] Staging ultra-clean dist\ bundle ==="
$out = Join-Path $root "launcher\bin\Release\net472"
Copy-Item "$out\AmeLauncher.exe" "$dist\AmeLauncher.exe" -Force
Copy-Item "$out\SinChart.dll", "$out\SinMod.Core.dll" "$dist\" -Force
Copy-Item "$out\Microsoft.Web.WebView2.*.dll" "$dist\" -Force
Copy-Item "$out\WebView2Loader.dll" "$dist\WebView2Loader.dll" -Force
New-Item -ItemType Directory -Force -Path "$dist\ui" | Out-Null
Copy-Item "$out\ui\*" "$dist\ui\" -Recurse -Force

$theme = Join-Path $dist 'themes\tideline'
New-Item -ItemType Directory -Force -Path $theme | Out-Null
Copy-Item -LiteralPath (Join-Path $root 'themes\tideline\theme.json') -Destination $theme -Force

Write-Host "=== AME-ZERO P8 FULL BUILD OK ==="
