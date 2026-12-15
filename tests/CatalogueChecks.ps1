# Compare canonical game models after reading the same cosmetic records both ways.
# Run in a new Windows PowerShell process. Never starts a player or a launcher.
param([Parameter(Mandatory=$true)][string]$Package,[string]$Root,[switch]$All)
if(!$Root){ $Root=Split-Path -Parent $PSScriptRoot }
$ErrorActionPreference="Stop"
$base=Join-Path $Package 'Sinmai_Data'
$runtime=Join-Path $Root 'dist\runtime'
$game=[Reflection.Assembly]::LoadFrom((Join-Path $base 'Managed\Assembly-CSharp.dll'))
if ($game.ManifestModule.ModuleVersionId -ne [guid]'24f6a64f-2eeb-42d4-b6f9-ae17d637d569') {throw "Unknown build"}
$null=[Reflection.Assembly]::LoadFrom((Join-Path $runtime '0Harmony.dll'))
$rt=[Reflection.Assembly]::LoadFrom((Join-Path $runtime 'AmeRuntime.dll'))
$static=[Reflection.BindingFlags]'Static,Public,NonPublic'
$original=$game.GetType('Manager.DataManager',$true).GetMethod("Deserialize",$static)
$reader=$rt.GetType('AmeRuntime.Patches.CatalogueXml+Record`1',$true)
$packs=@(Get-ChildItem -LiteralPath (Join-Path $base 'StreamingAssets') -Directory)
$option=Join-Path $Package 'option'
if(Test-Path -LiteralPath $option){$packs+=Get-ChildItem -LiteralPath $option -Directory}
function Get-CanonicalXml($serializer,$value) {
    $writer=New-Object System.IO.StringWriter
    try { $serializer.Serialize($writer,$value);return $writer.ToString() }
    finally { $writer.Dispose() }
}
[int]$total=0
foreach($name in 'Title','Plate','Icon','Frame') {
    $type=$game.GetType("Manager.MaiStudio.Serialize."+ $name +"Data",$true)
    $serializer=New-Object System.Xml.Serialization.XmlSerializer $type
    $slow=$original.MakeGenericMethod($type)
    $fast=$reader.MakeGenericType($type).GetMethod('Read',$static)
    $count=0
    foreach ($pack in $packs) {
        $dir=Join-Path $pack.FullName $name.ToLowerInvariant()
        if (!(Test-Path -LiteralPath $dir -PathType Container)) {continue}
        $files=[IO.Directory]::GetFiles($dir,"$name.xml",[IO.SearchOption]::AllDirectories)
        foreach ($file in $files) {
            $a=[object[]]@($file,$null); $b=[object[]]@($file,$null)
            $ok=$slow.Invoke($null,$a)
            if($ok -ne $fast.Invoke($null,$b)){throw "Read status changed for $file"}
            if(!$ok){throw "Unexpected invalid fixture $file"}
            if(!(Get-CanonicalXml $serializer $a[1]).Equals((Get-CanonicalXml $serializer $b[1]),[StringComparison]::Ordinal)){throw "Game model changed for $file"}
            $count++; $total++
            if(!$All){break}
        }
    }
    if($count -lt 1){throw "Missing $name records"}
    Write-Output "$name checked $count"
}
Write-Output "PASS $total cosmetic XML records"
