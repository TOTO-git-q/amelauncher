param([Parameter(Mandatory=$true)][string]$Source,[Parameter(Mandatory=$true)][string]$Prepared,[Parameter(Mandatory=$true)][string]$Package)
$ErrorActionPreference='Stop'
$dist=Join-Path $Prepared 'dist'
$info=Get-Content "$Prepared\rehearsal.json" -Encoding utf8 -Raw | ConvertFrom-Json
$cue=([int]$info.song%10000).ToString('D6')
$stem="music$cue"
$audio=Join-Path $dist 'charts\Sinmai_Data\StreamingAssets\A950\SoundData'
$folder=Join-Path $Prepared ('reference-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $folder|Out-Null
foreach($a in 'SinChart.dll','SinMod.Core.dll'){Copy-Item -LiteralPath "$dist\$a" -Destination $folder}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 "/out:$folder\Reference.exe" "/r:$folder\SinMod.Core.dll" "$PSScriptRoot\mods\ReferenceRender.cs.txt"
if ($LASTEXITCODE) { throw 'reference build failed' }
$inputFile=Join-Path $folder "$stem.wav"
Copy-Item -LiteralPath "$Source\track.wav" -Destination $inputFile
$template=Join-Path $Package 'Sinmai_Data\StreamingAssets\A000\SoundData\music000834.acb'
& "$folder\Reference.exe" "$inputFile" "$template"
if($LASTEXITCODE){throw 'reference encode failed'}
foreach ($extension in 'acb','awb'){
   $file="$stem.$extension"
   $a=(Get-FileHash "$folder\$file").Hash
   $b=(Get-FileHash "$audio\$file").Hash
   if ($a -ne $b) { throw "mismatch $file" }
   "PASS $file byte identical $a"
}
