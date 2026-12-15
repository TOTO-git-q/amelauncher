param([string]$Root=(Split-Path -Parent $PSScriptRoot),[string]$Pack)
$ErrorActionPreference='Stop'
$asm=[Reflection.Assembly]::LoadFrom((Join-Path $Root 'dist\AmeLauncher.exe'))
$schema=$asm.GetType('Ame.Packages.EffectBundles',$true)
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$writer=$schema.GetMethod('Writer',$flags)
$choose=$schema.GetMethod('Select',$flags)
$player='2018.4.7f1'
$new='2020.3.48f1'
$relative='specialeffect/animation/label/idle.ab'
$fixture=Join-Path ([IO.Path]::GetTempPath()) ('AME.effect.'+[Guid]::NewGuid().ToString('N'))
$roots=[string[]]@("$fixture\early","$fixture\late")
function Write-TestEffect([string]$Dir,[string]$Version) {
    $path=[IO.Path]::Combine($Dir,'AssetBundleImages',$relative)
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    $signature="UnityFS"+[char]0+[char]0+[char]0+[char]0+[char]6+"5.x.x"+[char]0+$Version+[char]0
    [IO.File]::WriteAllBytes($path,[Text.Encoding]::ASCII.GetBytes($signature))
    [IO.Path]::GetFullPath($path)
}
function Resolve-TestEffect([string]$Key,[string]$File,[string]$Target) {
    $arguments=New-Object object[] 4
    $arguments[0]=$Key
    $arguments[1]=$File
    $arguments[2]=$Target
    $arguments[3]=$roots
    $choose.Invoke($null,$arguments)
}
try {
    $pathB=Write-TestEffect $roots[1] $new
    $hash=(Get-FileHash -LiteralPath $pathB).Hash
    if($null -ne (Resolve-TestEffect $relative $pathB $player)){throw 'incompatible effect scheduled'}
    if($pathB -cne (Resolve-TestEffect 'music/jacket.ab' $pathB $player)){throw 'unrelated asset affected'}
    if($pathB -cne (Resolve-TestEffect $relative $pathB $new)){throw 'compatible file dropped'}
    if($pathB -cne (Resolve-TestEffect 'specialeffect/../test.ab' $pathB $player)){throw 'unexpected path evaluated'}
    $pathA=Write-TestEffect $roots[0] $player
    if($pathA -cne (Resolve-TestEffect $relative $pathB $player)){throw 'did not choose same key'}
    if($pathA -cne (Resolve-TestEffect $relative $pathA $player)){throw 'did not preserve stock choice'}
    [IO.File]::WriteAllBytes($pathA,[byte[]]@(0,1,2,3,4))
    if($null -ne (Resolve-TestEffect $relative $pathB $player)){throw 'substituted broken file'}
    if($null -ne $writer.Invoke($null,@($pathA))){throw 'accepted short header'}
    if((Get-FileHash -LiteralPath $pathB).Hash -cne $hash){throw 'changed original'}
    'OK - compatibility, exact match, fallback, missing, broken, non-effect, original unchanged'
    if($Pack) {
        $files=Get-ChildItem -LiteralPath (Join-Path $Pack 'AssetBundleImages\specialeffect') -Recurse -File -Filter '*.ab'
        $versions=@($files|ForEach-Object {$writer.Invoke($null,@($_.FullName))})
        $mismatch=@($versions|Where-Object {$_ -ceq $new}).Count
        $ok=@($versions|Where-Object {$_ -ceq $player}).Count
        "pack effects total=$($files.Count) matched=$ok incompatible=$mismatch"
    }
} finally {
    foreach($f in @($pathA,$pathB)){
        if($f -and ([IO.Path]::GetFullPath($f)).StartsWith($fixture+'\',[StringComparison]::OrdinalIgnoreCase)){
            [IO.File]::Delete($f)
        }
    }
    foreach($r in $roots){
        foreach($rel in 'AssetBundleImages\specialeffect\animation\label','AssetBundleImages\specialeffect\animation','AssetBundleImages\specialeffect','AssetBundleImages',''){
            $candidate=[IO.Path]::Combine($r,$rel)
            if([IO.Directory]::Exists($candidate)){[IO.Directory]::Delete($candidate,$false)}
        }
    }
    if([IO.Directory]::Exists($fixture)){[IO.Directory]::Delete($fixture,$false)}
}
