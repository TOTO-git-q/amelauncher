param([string]$Dist=(Join-Path (Split-Path $PSScriptRoot -Parent) 'dist'))
$ErrorActionPreference='Stop'
$base=Split-Path $PSScriptRoot -Parent
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$root=Join-Path $PSScriptRoot ("ame-host-"+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($root)
Push-Location -LiteralPath $root
try {
  foreach ($file in 'Ame.Api','Ame.Api.Unity','AmeRuntime','0Harmony','MonoMod.RuntimeDetour','MonoMod.Utils','Mono.Cecil','SinMod.Api'){
    Copy-Item -LiteralPath "$dist\runtime\$file.dll" -Destination .
  }
  foreach ($file in 'UnityEngine','UnityEngine.CoreModule','UnityEngine.IMGUIModule','UnityEngine.UI','Assembly-CSharp','Assembly-CSharp-firstpass'){
    Copy-Item -LiteralPath "$base\refs\unity\$file.dll" -Destination .
  }
  function Add-Probe([string]$Name,[hashtable]$Extra=@{},[string]$DirectoryName=$Name) {
    $folder="mods\$DirectoryName"
    [void][IO.Directory]::CreateDirectory((Join-Path $root "$folder\content"))
    [IO.File]::WriteAllText((Join-Path $root "$folder\content\hello.txt"),$Name)
    $spec=@{id=$Name;version='1.2';contract='Ame.Api';entryDll="$Name.dll";entryType='Probe';apiVersion='1.0';settings=@(@{key='color';default='blue'});hotToggle=$true}
    foreach ($k in $Extra.Keys){ $spec[$k]=$Extra[$k] }
    $spec | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$folder\plugin.json" -Encoding UTF8
    if ($spec.entryType -eq 'LegacyProbe'){
      & $csc /nologo /t:library "/out:$folder\$Name.dll" /r:SinMod.Api.dll /r:0Harmony.dll /r:UnityEngine.CoreModule.dll "$PSScriptRoot\mods\LegacyProbe.cs.txt"
    } elseif ($Name -in 'good','off','pinned','load','start','child','bad') {
      & $csc /nologo /t:library "/out:$folder\$Name.dll" /r:Ame.Api.dll "$PSScriptRoot\mods\Probe.cs.txt"
    } else {
      Copy-Item -LiteralPath 'mods\good\good.dll' -Destination "$folder\$Name.dll"
    }
    if($LASTEXITCODE){throw "compile $Name"}
  }
  Add-Probe good
  Add-Probe old @{contract='SinMod.Api';entryType='LegacyProbe'}
  Add-Probe bad @{loadOrder=200}
  Add-Probe child @{loadOrder=10;requires=@('bad@>=1.2.0')}
  Add-Probe pinned @{requires=@('good');hotToggle=$false}
  Add-Probe load
  Add-Probe start
  Add-Probe startchild @{requires=@('start')}
  Add-Probe off
  Add-Probe disabled @{settings=@(@{key='enable';default='0'})}
  Add-Probe missing @{requires=@('absent')}
  Add-Probe version @{requires=@('good@>=1.2.1')}
  Add-Probe cycle1 @{requires=@('cycle2');conflicts=@('good')}
  Add-Probe cycle2 @{requires=@('cycle1')}
  Add-Probe dup @{} 'duplicate1'
  Add-Probe dup @{} 'duplicate2'
  Add-Probe left @{conflicts=@('right')}
  Add-Probe right
  & $csc /nologo /t:exe /out:checks.exe /r:AmeRuntime.dll /r:Ame.Api.dll /r:SinMod.Api.dll /r:0Harmony.dll "$PSScriptRoot\mods\HostChecks.cs.txt"
  if($LASTEXITCODE){throw "compile fixture"}
  & .\checks.exe
  if($LASTEXITCODE){throw "host checks failed"}
}
finally {
  Pop-Location
  if ((Split-Path $root -Leaf) -match '^ame-host-[0-9a-f]{32}$' -and
      ([IO.Path]::GetFullPath($root)).StartsWith([IO.Path]::GetFullPath($PSScriptRoot+"\"),[StringComparison]::OrdinalIgnoreCase)) {
    Remove-Item -LiteralPath $root -Force -Recurse
  }
}
