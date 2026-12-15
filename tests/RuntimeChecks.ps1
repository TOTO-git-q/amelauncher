# Pure policies built from the same sources as the player. No game process,
# registry or device access. Runs with a .NET SDK and Windows .NET Framework.
param([string]$Root=(Split-Path -Parent $PSScriptRoot),[string]$DotNet='dotnet.exe')
$ErrorActionPreference='Stop'
$entry=(Get-Command $DotNet).Source
$line=@(& $entry --list-sdks)[-1]
if($line -notmatch '^(\S+) \[(.+)\]$'){throw 'A .NET SDK is required'}
$csc=Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$temp=Join-Path ([IO.Path]::GetTempPath()) ('ame-flow-'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $temp
try{
    $api=Join-Path $temp 'SinMod.Api.dll'
    Copy-Item -LiteralPath "$Root\dist\runtime\SinMod.Api.dll" -Destination $api
    $files=@("$Root\runtime\PageFlow.cs","$Root\shared\MemoryHeadroom.cs",
        "$Root\runtime\Patches\ResidentImages.cs","$Root\runtime\Patches\CleanupPlan.cs",
        "$Root\runtime\Patches\JacketIndex.cs","$Root\runtime\Patches\JacketReadAhead.cs",
        "$Root\runtime\Patches\CategoryPress.cs",
        "$Root\runtime\Patches\FrameDistribution.cs","$Root\tests\mods\RuntimeChecks.cs.txt")
    & $entry $csc /nologo /langversion:latest /nostdlib+ /optimize+ /warnaserror+ /t:exe "/out:$temp\checks.exe" "/r:$framework\mscorlib.dll" "/r:$framework\System.dll" "/r:$framework\System.Core.dll" "/r:$api" @files
    if($LASTEXITCODE){throw 'Compile failed'}
    & "$temp\checks.exe"
    if($LASTEXITCODE){throw 'Runtime policy failed'}
}
finally {
    foreach($leaf in 'SinMod.Api.dll','checks.exe'){
        $file=Join-Path $temp $leaf
        if(Test-Path -LiteralPath $file -PathType Leaf){Remove-Item -LiteralPath $file}
    }
    if(!(Get-ChildItem -LiteralPath $temp -Force)){[IO.Directory]::Delete($temp,$false)}
}
