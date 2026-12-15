# Windows PowerShell, no running game or personal files required.
param([string]$Root=(Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
[void][Reflection.Assembly]::LoadFrom((Join-Path $Root 'refs\unity\UnityEngine.CoreModule.dll'))
$asm=[Reflection.Assembly]::LoadFrom((Join-Path $Root 'dist\runtime\AmeRuntime.dll'))
$index=$asm.GetType('AmeRuntime.Patches.JacketIndex',$true)
$flags=[Reflection.BindingFlags]'NonPublic,Instance,Public'
$static=[Reflection.BindingFlags]'NonPublic,Static,Public'
$source=$index.GetNestedType('Source',[Reflection.BindingFlags]'NonPublic')
$other=$source.GetField('Other',$flags)
$image=$source.GetField('Image',$flags)
$bundle=$source.GetField('Bundle',$flags)
$map=[Activator]::CreateInstance($index,$true)
$find=$index.GetMethod('Find',$flags)
$add=$index.GetMethod('AddPack',$flags)
$bounded=$index.GetMethod('ReadBoundedImage',$static)
$video=$asm.GetType('AmeRuntime.Patches.TrackBackground',$true).GetMethod('HasVideo',$static)
$readCount=$index.GetProperty('Count',$flags)
$script:passed=0
function Assert-Art([bool]$condition,[string]$reason) {
    if (!$condition) {throw $reason}
    $script:passed++
}
function Confirm-Rejected([string]$name) {
    $bad=$false
    try { $null=$bounded.Invoke($null,@($name)) }
    catch { $bad=$_.Exception.GetBaseException() -is [IO.InvalidDataException] }
    Assert-Art $bad "Invalid image accepted $name"
}
$work=[IO.Path]::Combine([IO.Path]::GetTempPath(), ('ame-jackets-'+[guid]::NewGuid().ToString('N')))
$art="$work\AssetBundleImages"
$large="$art\jacket"
$small="$art\jacket_s"
$folders=@($large,$small,$art,$work)
[void][IO.Directory]::CreateDirectory($large)
[void][IO.Directory]::CreateDirectory($small)
try {
    $png="$large\ui_jacket_002087.png"
    $jpg="$large\ui_jacket_002087.jpg"
    $jpeg="$small\UI_JACKET_005001_S.JPEG"
    $bitmap=New-Object Drawing.Bitmap 400,400
    try {
        $bitmap.Save($png,[Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Save($jpg,[Drawing.Imaging.ImageFormat]::Jpeg)
        $bitmap.Save($jpeg,[Drawing.Imaging.ImageFormat]::Jpeg)
    } finally { $bitmap.Dispose() }
    foreach($name in 'ui_jacket_002101.ab','ui_jacket_00210.png','ui_jacket_+02103.ab',
        'ui_jacket_000000.png','ui_jacket_002102_s.png','ui_jacket_001234.tmp') {
        [IO.File]::WriteAllText("$large\$name",'file')
    }
    $add.Invoke($map,@($work))
    Assert-Art ($readCount.GetValue($map,$null) -eq 0) 'Pack without ownership marker was indexed'
    [IO.File]::WriteAllText("$work\.ame-library",'1')
    $add.Invoke($map,@($work))
    $add.Invoke($map,@($work))
    Assert-Art ($readCount.GetValue($map,$null) -eq 3) 'Count, duplicate handling or validation'
    $full=$find.Invoke($map,@('jacket\UI_JACKET_002087.PNG'))
    $thumb=$find.Invoke($map,@('jacket_s/ui_jacket_002087_s.png'))
    Assert-Art ($image.GetValue($full) -eq $png) 'PNG should win over JPEG'
    Assert-Art ([object]::ReferenceEquals($other.GetValue($thumb),$full)) 'Missing thumbnail fallback'
    Assert-Art ([object]::ReferenceEquals($other.GetValue($full),$thumb)) 'Bidirectional pairing'
    $full=$find.Invoke($map,@('jacket/ui_jacket_005001.png'))
    Assert-Art ($image.GetValue($other.GetValue($full)) -eq $jpeg) 'Thumbnail-only JPEG fallback'
    $thumb=$find.Invoke($map,@('jacket_s/ui_jacket_002101_s.png'))
    Assert-Art ($bundle.GetValue($other.GetValue($thumb)) -eq 'jacket/ui_jacket_002101.ab') 'Keep bundle mapping'
    Assert-Art ($null -eq $find.Invoke($map,@('../jacket/ui_jacket_002087.png'))) 'Do not resolve paths'
    foreach($file in @($png,$jpg,$jpeg)) {
        Assert-Art ($bounded.Invoke($null,@($file)).Length -eq (Get-Item -LiteralPath $file).Length) 'Real image rejected'
    }
    $invalid="$work\bad.png"
    $bytes=[IO.File]::ReadAllBytes($png)
    $bytes[18]=17
    [IO.File]::WriteAllBytes($invalid,$bytes)
    Confirm-Rejected $invalid
    [IO.File]::WriteAllText($invalid,'partial')
    Confirm-Rejected $invalid
    [IO.File]::WriteAllBytes($invalid,(New-Object byte[] 30))
    Confirm-Rejected $invalid
    $f=[IO.File]::Create($invalid)
    try {$f.SetLength(8*1024*1024+1)} finally {$f.Dispose()}
    Confirm-Rejected $invalid
    $dummy="$work\dummy"
    $movie="$work\002025"
    [IO.File]::WriteAllText($dummy+'.dat','placeholder')
    Assert-Art (!$video.Invoke($null,@($dummy,$dummy))) 'Dummy path cannot be a real background'
    Assert-Art (!$video.Invoke($null,@($dummy.ToUpperInvariant().Replace('\','/'),$dummy))) 'Dummy slash/case aliases'
    Assert-Art (!$video.Invoke($null,@($movie,$dummy))) 'Missing file'
    [IO.File]::WriteAllText($movie+'.dat','')
    Assert-Art (!$video.Invoke($null,@($movie,$dummy))) 'Empty movie'
    [IO.File]::WriteAllText($movie+'.dat','fixture')
    Assert-Art ($video.Invoke($null,@($movie,$dummy))) 'Protect a real movie'
    "Artwork checks=$script:passed"
} finally {
    foreach($dir in $folders) {
        if ([IO.File]::GetAttributes($dir) -band [IO.FileAttributes]::ReparsePoint) {throw 'Unexpected link'}
        foreach($file in [IO.Directory]::GetFiles($dir)) { [IO.File]::Delete($file) }
        [IO.Directory]::Delete($dir,$false)
    }
}
