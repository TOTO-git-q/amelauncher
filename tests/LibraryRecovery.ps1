# Does not run the game. The probe uses two disposable packages and creates
# junctions only within the fixture. No personal settings or charts are used.
param([string]$Dist=(Join-Path (Split-Path -Parent $PSScriptRoot) 'dist'))
$ErrorActionPreference='Stop'
$temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$root=[IO.Path]::GetFullPath((Join-Path $temp ('ame-lib-'+[guid]::NewGuid().ToString('N'))))
if (!$root.StartsWith($temp,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $root)) {throw 'Bad test directory'}
[void][IO.Directory]::CreateDirectory($root)
try {
    Copy-Item -LiteralPath "$Dist\AmeLauncher.exe" -Destination $root
    @'
using System;
using System.IO;
using System.Reflection;
using AmeLauncher;
class LibraryRecovery {
    static readonly string root=AppDomain.CurrentDomain.BaseDirectory;
    static readonly string pkg=Path.Combine(root,"Package");
    static readonly string pack=Path.Combine(root,@"charts\Sinmai_Data\StreamingAssets\A950");
    static readonly MethodInfo prepare=typeof(CartridgeSlot).GetMethod("PrepareForSession", BindingFlags.NonPublic|BindingFlags.Static);
    static void Save(string path,string contents) {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path,contents);
    }
    static void ExpectFailure(string kind,string text) {
        try {prepare.Invoke(null,new object[]{pkg,true});}
        catch(TargetInvocationException e) {
            var cause=e.InnerException;
            if(cause.GetType().Name==kind && cause.Message.Contains(text)) return;
            throw;
        }
        throw new Exception("Unexpected success: "+kind);
    }
    static int Main() {
        try { Verify(); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    static void Verify() {
        Directory.CreateDirectory(Path.Combine(root,"runtime"));
        if(Path.GetFullPath(LauncherPaths.DistRoot).TrimEnd('\\')!=root.TrimEnd('\\'))throw new Exception("Not isolated");
        Save(Path.Combine(pkg,"Sinmai.exe"),"test");
        Save(Path.Combine(pkg,"UnityPlayer.dll"),"test");
        Save(Path.Combine(pack,".ame-library"),"1");
        string xml=Path.Combine(pack,@"music\music012087\Music.xml");
        Save(xml,"<MusicData>");
        ExpectFailure("ChartMountException","music012087");
        const string track="<MusicData><name><id>12087</id><str>Aleph</str></name><notesData><Notes><file><path>test.ma2</path></file></Notes></notesData></MusicData>";
        Save(xml,track);
        ExpectFailure("ChartMountException","test.ma2");
        Save(Path.Combine(pack,@"music\music012087\test.ma2"),"notes");
        ExpectFailure("ChartMountException","music002087.acb");
        Save(Path.Combine(pack,@"SoundData\music002087.acb"),"test");
        ExpectFailure("ChartMountException","music002087.awb");
        string slot=(string)prepare.Invoke(null,new object[]{pkg,false});
        if(Directory.GetDirectories(Path.Combine(slot,"option")).Length!=0 ||
           File.Exists(Path.Combine(root,@"charts\disabled")) || File.ReadAllText(xml)!=track)
            throw new Exception("One-time skip changed persistent state");
        ExpectFailure("ChartMountException","music002087.awb");
        Save(Path.Combine(pack,@"SoundData\music002087.awb"),"test");
        Save(Path.Combine(pack,@"music\music012088\Music.xml"),track);
        Save(Path.Combine(pack,@"music\music012088\test.ma2"),"notes");
        ExpectFailure("ChartMountException","Aleph");
        Directory.CreateDirectory(Path.Combine(slot,@"option\original"));
        ExpectFailure("IOException","original");
        if(!Directory.Exists(Path.Combine(slot,@"option\original"))) throw new Exception("Foreign folder removed");
        Console.WriteLine("PASS bad XML, missing chart and both media files, one-session skip, retry, duplicate IDs, protected foreign folder.");
        Directory.Delete(Path.Combine(slot,@"option\original"),false);
        File.Delete(Path.Combine(pack,@"music\music012088\Music.xml"));
        string view=Path.Combine(slot,"option");
        string n990=Path.Combine(view,"N990"), n989=Path.Combine(view,"N989");
        string basePack=Path.Combine(pkg,@"option\N990");
        Save(Path.Combine(basePack,"marker"),"real");
        Save(Path.Combine(pkg,@"Sinmai_Data\marker"),"base");
        prepare.Invoke(null,new object[]{pkg,true});
        if(File.ReadAllText(Path.Combine(n990,"marker"))!="real" || File.ReadAllText(Path.Combine(n989,".ame-library"))!="1")
            throw new Exception("A stock N990 must move the private mount to N989");
        var stamp=Directory.GetCreationTimeUtc(n989);
        var dataStamp=Directory.GetCreationTimeUtc(Path.Combine(slot,"Sinmai_Data"));
        System.Threading.Thread.Sleep(50);
        prepare.Invoke(null,new object[]{pkg,true});
        if(stamp!=Directory.GetCreationTimeUtc(n989) || dataStamp!=Directory.GetCreationTimeUtc(Path.Combine(slot,"Sinmai_Data")))
            throw new Exception("Unchanged launch links were rebuilt");
        prepare.Invoke(null,new object[]{pkg,false});
        if(Directory.Exists(n989) || !File.Exists(Path.Combine(n990,"marker")) || !File.Exists(xml))
            throw new Exception("Skipping the private pack removed unrelated data");
        prepare.Invoke(null,new object[]{pkg,true});
        if(!File.Exists(Path.Combine(n989,".ame-library"))) throw new Exception("Private pack not restored");
        // A malformed neighbor must never hide a good song or share a
        // jacket, movie or audio number. No original is edited or removed.
        string broken=Path.Combine(pack,@"music\music013098\Music.xml");
        Save(broken,"<MusicData>");
        Save(Path.Combine(pack,@"SoundData\music003098.acb"),"uncertain");
        Save(Path.Combine(pack,@"AssetBundleImages\jacket\ui_jacket_002087.png"),"jacket");
        Save(Path.Combine(pack,@"AssetBundleImages\jacket\ui_jacket_003098.png"),"bad");
        Save(Path.Combine(pack,"DataConfig.xml"),"config");
        prepare.Invoke(null,new object[]{pkg,true});
        if (!File.Exists(Path.Combine(n989,@"music\music012087\test.ma2")) ||
            !File.Exists(Path.Combine(n989,@"SoundData\music002087.awb")) ||
            !File.Exists(Path.Combine(n989,@"AssetBundleImages\jacket\ui_jacket_002087.png")) ||
            File.Exists(Path.Combine(n989,@"music\music013098\Music.xml")) ||
            File.Exists(Path.Combine(n989,@"SoundData\music003098.acb")) ||
            File.Exists(Path.Combine(n989,@"AssetBundleImages\jacket\ui_jacket_003098.png")) ||
            File.ReadAllText(xml)!=track || File.ReadAllText(broken)!="<MusicData>")
            throw new Exception("Mixed private pack was not partitioned");
        prepare.Invoke(null,new object[]{pkg,true});
        Save(broken,track.Replace("12087","13098"));
        Save(Path.Combine(pack,@"music\music013098\test.ma2"),"another");
        Save(Path.Combine(pack,@"SoundData\music003098.awb"),"another");
        prepare.Invoke(null,new object[]{pkg,true});
        if(!File.Exists(Path.Combine(n989,@"music\music013098\test.ma2")) || File.ReadAllText(xml)!=track)
            throw new Exception("Repaired song was not restored");
        string collision=Path.Combine(pkg,@"option\N990\music\music003098");
        Directory.CreateDirectory(collision);
        prepare.Invoke(null,new object[]{pkg,true});
        if(File.Exists(Path.Combine(n989,@"music\music013098\test.ma2")) ||
           !File.Exists(Path.Combine(n989,@"music\music012087\test.ma2")) || !File.Exists(broken))
            throw new Exception("Number collision reached a cartridge");
        Directory.Delete(collision,false);
        prepare.Invoke(null,new object[]{pkg,true});
        Console.WriteLine("PASS mixed pack, selective media, repaired song, cartridge change and unchanged source.");
        // One damaged neighbour forces an immutable view. Change the source
        // without changing size or mtime and then tamper with only the copy.
        string invalid=Path.Combine(pack,@"music\music012088\Music.xml");
        Save(invalid,"<MusicData>");
        const string relative=@"music\music012087\test.ma2";
        string source=Path.Combine(pack,relative);
        string shown=Path.Combine(n989,relative);
        prepare.Invoke(null,new object[]{pkg,true});
        if(File.ReadAllText(shown)!="notes" || File.Exists(Path.Combine(n989,@"music\music012088\Music.xml")))
            throw new Exception("mixed pack not filtered");
        var original=File.GetLastWriteTimeUtc(source);
        Save(source,"edit1");
        File.SetLastWriteTimeUtc(source,original);
        prepare.Invoke(null,new object[]{pkg,true});
        if(File.ReadAllText(shown)!="edit1")throw new Exception("missed same-size source edit");
        Save(shown,"wrong");
        File.SetLastWriteTimeUtc(shown,original);
        string outside=Path.Combine(n989,"unmanaged.dat");
        Save(outside,"unchanged");
        prepare.Invoke(null,new object[]{pkg,true});
        if(File.ReadAllText(shown)!="edit1" || File.Exists(outside) || File.ReadAllText(source)!="edit1")
            throw new Exception("did not rebuild corrupt derived view");
        for(int i=2;i<=6;++i)
        {
            Save(source,"edit"+i);
            File.SetLastWriteTimeUtc(source,original);
            prepare.Invoke(null,new object[]{pkg,true});
            if(File.ReadAllText(shown)!="edit"+i)throw new Exception("stale selected view");
        }
        int preserved=0;
        var views=Directory.GetDirectories(Path.Combine(root,"cache"),"charts-*");
        foreach(var path in views)
            if(File.Exists(Path.Combine(path,"unmanaged.dat")) && File.ReadAllText(Path.Combine(path,"unmanaged.dat"))=="unchanged")
                ++preserved;
        if(preserved!=1 || views.Length>3)throw new Exception("unexpected view retention "+views.Length);
        File.Delete(invalid);
        prepare.Invoke(null,new object[]{pkg,true});
        if(!File.Exists(Path.Combine(n989,@"music\music012088\test.ma2")))throw new Exception("did not remount repaired pack");
        Console.WriteLine("PASS mixed pack, same-size/time source edit, corrupt view, protected foreign content, bounded reuse, recheck.");
        string alt=Path.Combine(root,"another package");
        Save(Path.Combine(alt,"Sinmai.exe"),"test 2");
        Save(Path.Combine(alt,"UnityPlayer.dll"),"test 2");
        Save(Path.Combine(alt,@"Sinmai_Data\marker"),"alternate");
        prepare.Invoke(null,new object[]{alt,true});
        if(File.ReadAllText(Path.Combine(slot,@"Sinmai_Data\marker"))!="alternate" ||
           !File.Exists(Path.Combine(n990,".ame-library")) || Directory.Exists(n989) ||
           File.ReadAllText(Path.Combine(pkg,@"Sinmai_Data\marker"))!="base" ||
           File.ReadAllText(Path.Combine(basePack,"marker"))!="real") throw new Exception("Bad retarget");
        Console.WriteLine("PASS cold/warm slot, occupied N990, temporary unmount, remount, new package and unchanged original folders.");
    }
}
'@ | Set-Content -LiteralPath "$root\Recovery.cs" -Encoding UTF8
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 "/out:$root\Recovery.exe" "/r:$root\AmeLauncher.exe" "$root\Recovery.cs"
    if ($LASTEXITCODE -ne 0) {throw 'Could not compile probe'}
    & "$root\Recovery.exe"
    if ($LASTEXITCODE -ne 0) {throw "Recovery probe failed ($LASTEXITCODE)"}
} finally {
    # Disconnect only the exact fixture junctions, never their targets.
    foreach($name in 'slot\Sinmai_Data','slot\option\N989','slot\option\N990'){
        $link=[IO.Path]::GetFullPath((Join-Path $root $name))
        if(!$link.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Unexpected fixture link'}
        if((Test-Path -LiteralPath $link) -and ([IO.File]::GetAttributes($link) -band [IO.FileAttributes]::ReparsePoint)){
            $parent=[IO.Path]::GetDirectoryName($link)
            while($parent.Length -ge $root.Length){
                if([IO.File]::GetAttributes($parent) -band [IO.FileAttributes]::ReparsePoint){throw 'Unexpected link ancestor'}
                $parent=[IO.Path]::GetDirectoryName($parent)
            }
            [IO.Directory]::Delete($link,$false)
        }
    }
    # Only our freshly created directory and never traverse a junction.
    function Clear-Fixture([string]$path) {
        $absolute=[IO.Path]::GetFullPath($path)
        if (($absolute -ne $root -and !$absolute.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)) -or
            ([IO.File]::GetAttributes($absolute) -band [IO.FileAttributes]::ReparsePoint)) {throw "Unexpected fixture path $absolute"}
        foreach($child in [IO.Directory]::GetDirectories($absolute)){Clear-Fixture $child}
        foreach($file in [IO.Directory]::GetFiles($absolute)){[IO.File]::Delete($file)}
        [IO.Directory]::Delete($absolute,$false)
    }
    Clear-Fixture $root
}
