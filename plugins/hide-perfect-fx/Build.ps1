param(
    [string]$Runtime=(Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'dist\runtime'),
    [string]$Output=(Join-Path $PSScriptRoot 'bin\hide-perfect-fx')
)
$ErrorActionPreference='Stop'
$api=Join-Path $Runtime 'Ame.Api.dll'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $api -PathType Leaf)) { throw 'Build Ame.Api first' }
[void][IO.Directory]::CreateDirectory($Output)
& $compiler /nologo /t:library /optimize+ /codepage:65001 "/r:$api" "/out:$Output\HidePerfectFx.dll" "$PSScriptRoot\HidePerfectFx.cs"
if ($LASTEXITCODE) { throw 'Plugin compilation failed' }
Copy-Item -LiteralPath "$PSScriptRoot\plugin.json" -Destination "$Output\plugin.json" -Force
$plugin=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$Output\HidePerfectFx.dll"))
$bad=$plugin.GetReferencedAssemblies() | Where-Object {$_.Name -notin 'mscorlib','System','Ame.Api'}
if ($bad) { throw 'Unexpected direct game or patch dependency' }
Write-Output ("Built hide-perfect-fx 1.2.0 with "+($plugin.GetReferencedAssemblies().Name -join ', '))
