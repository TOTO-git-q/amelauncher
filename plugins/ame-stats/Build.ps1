param(
    [string]$Output = (Join-Path $PSScriptRoot 'bin\ame-stats')
)
$ErrorActionPreference = 'Stop'
$dotnet = 'E:\dev\dotnet\dotnet.exe'
$fpo = "$env:USERPROFILE\.nuget\packages\microsoft.netframework.referenceassemblies.net472\1.0.3\build\.NETFramework\v4.7.2"
$csproj = Join-Path $PSScriptRoot 'AmeStats.csproj'

& $dotnet build $csproj -c Release -p:FrameworkPathOverride="$fpo" -p:NuGetAudit=false -nodeReuse:false -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw 'AmeStats build failed' }

$builtDll = Join-Path $PSScriptRoot 'bin\Release\net472\AmeStats.dll'
$manifest = Join-Path $PSScriptRoot 'plugin.json'

New-Item -ItemType Directory -Force -Path $Output | Out-Null
Copy-Item -LiteralPath $builtDll -Destination (Join-Path $Output 'AmeStats.dll') -Force
Copy-Item -LiteralPath $manifest -Destination (Join-Path $Output 'plugin.json') -Force
Copy-Item -LiteralPath $manifest -Destination (Join-Path $PSScriptRoot 'bin\Release\net472\plugin.json') -Force

Write-Output "Built ame-stats -> $Output\AmeStats.dll"
