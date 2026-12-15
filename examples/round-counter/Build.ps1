param([string]$Api=(Join-Path $PSScriptRoot 'Ame.Api.dll'),[string]$Out=(Join-Path $PSScriptRoot 'round-counter.amemod'))
$ErrorActionPreference='Stop'
if(!(Test-Path -LiteralPath $Api) -and !$PSBoundParameters.ContainsKey('Api')){
    $Api=Join-Path $PSScriptRoot '..\..\dist\runtime\Ame.Api.dll'
}
$apiFile=(Resolve-Path -LiteralPath $Api).Path
$csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$folder=Join-Path $PSScriptRoot ('build-'+[guid]::NewGuid().ToString('N'))
$target=[IO.Path]::GetFullPath($Out)
$temp=$target+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
[void][IO.Directory]::CreateDirectory("$folder\content")
try {
    & $csc /nologo /t:library /codepage:65001 "/r:$apiFile" "/out:$folder\Ame.RoundCounter.dll" "$PSScriptRoot\RoundCounter.cs"
    if ($LASTEXITCODE) {throw 'Compilation failed'}
    [IO.File]::Copy("$PSScriptRoot\plugin.json","$folder\plugin.json")
    [IO.File]::Copy("$PSScriptRoot\content\welcome.txt","$folder\content\welcome.txt")
    [IO.Compression.ZipFile]::CreateFromDirectory($folder,$temp)
    if ([IO.File]::Exists($target)){[IO.File]::Replace($temp,$target,[NullString]::Value)} else {[IO.File]::Move($temp,$target)}
    Write-Output $target
}
finally {
    if ([IO.File]::Exists($temp)){[IO.File]::Delete($temp)}
    foreach($file in 'Ame.RoundCounter.dll','plugin.json','content\welcome.txt'){[IO.File]::Delete("$folder\$file")}
    [IO.Directory]::Delete("$folder\content",$false)
    [IO.Directory]::Delete($folder,$false)
}
