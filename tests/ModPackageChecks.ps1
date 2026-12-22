param([string]$Dist=(Join-Path (Split-Path $PSScriptRoot -Parent) 'dist'))
$ErrorActionPreference='Stop'
$base=Split-Path $PSScriptRoot -Parent
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot ("ame-pack-"+[guid]::NewGuid().ToString('N'))))
function Remove-FixtureTree([string]$Folder) {
  $path=[IO.Path]::GetFullPath($Folder)
  if ($path -ne $root -and !$path.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)) {throw 'outside test root'}
  if ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) {
    [IO.Directory]::Delete($path,$false)
    return
  }
  foreach($sub in [IO.Directory]::GetDirectories($path)){Remove-FixtureTree $sub}
  foreach($file in [IO.Directory]::GetFiles($path)){[IO.File]::Delete($file)}
  [IO.Directory]::Delete($path,$false)
}
[void][IO.Directory]::CreateDirectory("$root\runtime")
Push-Location -LiteralPath $root
try {
  Copy-Item -LiteralPath "$dist\AmeLauncher.exe" -Destination .
  Copy-Item -LiteralPath "$dist\runtime\Ame.Api.dll" -Destination 'runtime\'
  & $csc /nologo /t:library /out:Probe.dll /r:runtime\Ame.Api.dll "$PSScriptRoot\mods\Probe.cs.txt"
  if ($LASTEXITCODE) {throw 'compile probe'}
  & $csc /nologo /platform:x64 /debug /t:exe /out:checks.exe /r:AmeLauncher.exe /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "$PSScriptRoot\mods\PackageChecks.cs.txt"
  if ($LASTEXITCODE) {throw 'compile tests'}
  & .\checks.exe
  if ($LASTEXITCODE) {throw 'package checks failed'}
}
finally {
  Pop-Location
  if ((Split-Path $root -Leaf) -match '^ame-pack-[0-9a-f]{32}$' -and (Split-Path $root -Parent) -eq $PSScriptRoot) {
    Remove-FixtureTree $root
  }
}
