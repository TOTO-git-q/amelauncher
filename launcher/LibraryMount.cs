using Ame.Packages;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AmeLauncher
{
    // The original directory is always the source of truth. Re-evaluate a
    // previously rejected song on the next launch, with no persistent disable.
    internal static class LibraryMount
    {
        private const string Report="chart-check.txt";
        private const string Marker=".ame-library";
        private static readonly Regex Number=new Regex(@"^music(\d{1,6})$",RegexOptions.IgnoreCase);
        internal static int Accepted { get; private set; }
        internal static int Excluded { get; private set; }
        internal static bool Reported { get; private set; }
        internal static void Clear() { Accepted=Excluded=0; Reported=false; }
        internal static string Prepare(string pkg)
        {
            var errors=new List<string>();
            var files=new SortedSet<string>(PackagePaths.Names);
            var used=new HashSet<int>();
            var groups=new Dictionary<int,List<Track>>();
            string pack=MusicLibrary.Pack;
            PackagePaths.Under(MusicLibrary.Root,@"Sinmai_Data\StreamingAssets\A950\music");
            foreach(var root in new[]{MusicLibrary.Assets(pkg),Path.Combine(pkg,"option")})
                foreach(string path in MusicLibrary.Folders(root))
                    foreach(string dir in MusicLibrary.Folders(Path.Combine(path,"music")))
                    {
                        var m=Number.Match(Path.GetFileName(dir));
                        if (m.Success) used.Add(int.Parse(m.Groups[1].Value)%10000);
                    }

            foreach (string dir in MusicLibrary.Folders(Path.Combine(pack,"music")))
            {
                string name=Path.GetFileName(dir);
                try
                {
                    PackagePaths.Plain(dir);
                    var xml=PackagePaths.Under(dir,"Music.xml");
                    if (!File.Exists(xml)) continue;
                    Track song=MusicLibrary.Read(dir,MusicLibrary.OwnCode,true);
                    if (song==null) continue;
                    if (song.cue<=0 || song.cue!=song.id%10000 || used.Contains(song.cue))
                        throw new InvalidDataException("歌曲编号或音频编号冲突");
                    if (!groups.TryGetValue(song.cue,out var list)) groups[song.cue]=list=new List<Track>();
                    list.Add(song);
                }
                catch (Exception ex) when (LocalStore.Recoverable(ex))
                { errors.Add(name+" · "+Reason(ex)); }
            }
            foreach(var list in groups.Values)
            {
                // A conflict has no safe winner. Do not silently give someone's
                // old score or jacket to whichever directory enumerated last.
                if (list.Count>1)
                {
                    foreach(var track in list) errors.Add(Path.GetFileName(track.Folder)+" · "+track.title+" 编号重复");
                    continue;
                }
                var song=list[0];
                try
                {
                    var selected=new List<string>();
                    string name=Path.GetFileName(song.Folder);
                    void Include(string rel,bool needed)
                    {
                        string path=PackagePaths.Under(pack,rel);
                        var file=new FileInfo(path);
                        if (!file.Exists || file.Length==0)
                        {
                            if (needed) throw new InvalidDataException("缺失或空文件 "+Path.GetFileName(rel));
                            return;
                        }
                        selected.Add(rel);
                    }
                    Include(Path.Combine("music",name,"Music.xml"),true);
                    foreach(var file in LibraryFiles.Notes(song))
                        Include(Path.Combine("music",name,file),true);
                    foreach(string rel in MusicLibrary.Pairs(song.cue)) Include(rel,true);
                    foreach(string rel in MusicLibrary.Art(song.cue)) Include(rel,false);
                    if (song.MovieId==song.cue)
                        foreach(string ext in new[]{".dat",".mp4"})
                            Include(Path.Combine("MovieData",song.cue.ToString("D6")+ext),false);
                    files.UnionWith(selected);
                    Accepted++;
                }
                catch(Exception ex) when (LocalStore.Recoverable(ex))
                { errors.Add(Path.GetFileName(song.Folder)+" · "+Reason(ex)); }
            }
            Excluded=errors.Count;
            try
            {
                var report=Path.Combine(LocalStore.DirectoryFor("logs"),Report);
                if (Excluded!=0 || File.Exists(report))
                    LocalStore.Text(report,$"可用 {Accepted} 首，已隔离 {Excluded} 首。修复原文件后下次启动会重新检查。\n"+
                        string.Join("\n",errors.Select(s=>s.Replace('\r',' ').Replace('\n',' '))));
                Reported=Excluded!=0;
            }
            catch(Exception e) when (LocalStore.Recoverable(e)) { }
            if (Excluded==0) return pack;
            if (Accepted==0) throw new ChartMountException("自制谱 "+errors[0]);
            try
            {
                foreach (var file in new[]{"DataConfig.xml",Marker,@"musicGenre\musicGenre000150\MusicGenre.xml"})
                    if (File.Exists(PackagePaths.Under(pack,file))) files.Add(file);
                return ChartView.Materialize(pack,files);
            }
            catch (Exception ex) when (LocalStore.Recoverable(ex))
            { throw new ChartMountException("无法建立自制谱的临时副本，原曲包已保留。",ex); }
        }

        private static string Reason(Exception ex) => ex is InvalidDataException ? ex.Message : "无法读取歌曲信息";

    }

    // The normal fast path mounts A950 directly. When some songs fail,
    // keep immutable views of just the selected items. A view can be dropped
    // only if our complete inventory and every recorded change stamp match.
    internal static class ChartView
    {
        private const string Marker=".ready", Format="AME.chart-view/2\n";
        private static readonly Regex Owned = new Regex(@"^charts-[A-F0-9]{24}(-[0-9a-f]{32})?$");
        private static string Stamp(string root,IEnumerable<string> paths)
        {
            var data=new System.Text.StringBuilder(Format);
            foreach(string relative in paths)
            {
                var file=new FileInfo(PackagePaths.Under(root,relative));
                if(!file.Exists || file.Length==0)throw new IOException("文件缺失");
                data.Append(relative).Append('\t');
                LibraryIndex.Version(data,file,true);
            }
            return LocalStore.Hash(data.ToString());
        }

        internal static string Materialize(string pack,SortedSet<string> files)
        {
            string cache=LocalStore.DirectoryFor("cache");
            string hash=Stamp(pack,files), name="charts-"+hash.Substring(0,24);
            foreach(string existing in Directory.EnumerateDirectories(cache,name+"*"))
                if(Inventory(existing,hash,out var found) && files.SetEquals(found))return existing;
            string view=PackagePaths.Under(cache,name);
            if(File.Exists(view) || Directory.Exists(view))view+="-"+Guid.NewGuid().ToString("N");
            string temp=Path.Combine(cache,"building-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                foreach(string rel in files)
                {
                    string src=PackagePaths.Under(pack,rel),dst=PackagePaths.Under(temp,rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.Copy(src,dst,false);
                }
                if (hash!=Stamp(pack,files)) throw new IOException("复制时曲包发生改变");
                // NTFS change time on the copy is distinct from its source.
                File.WriteAllText(Path.Combine(temp,Marker),Format+hash+"\n"+Stamp(temp,files));
                Directory.Move(temp,view);
            }
            finally
            {
                if (Directory.Exists(temp)) RemoveKnown(temp,files);
            }
            return view;
        }

        private static bool Inventory(string root,string expected,out SortedSet<string> files)
        {
            files=new SortedSet<string>(PackagePaths.Names);
            if(!Owned.IsMatch(Path.GetFileName(root)))return false;
            try
            {
                string mark=PackagePaths.Under(root,Marker);
                if(!File.Exists(mark))return false;
                string text=LocalStore.ReadText(mark,256);
                if(!text.StartsWith(Format,StringComparison.Ordinal))return false;
                string[] pair=text.Substring(Format.Length).Split('\n');
                if(pair.Length!=2 || pair[0].Length!=64 || (expected!=null && expected!=pair[0]) ||
                    !Path.GetFileName(root).StartsWith("charts-"+pair[0].Substring(0,24),StringComparison.Ordinal))return false;
                var pending=new Stack<string>();
                pending.Push(root);
                int entries=0;
                while(pending.Count>0)
                {
                    string dir=pending.Pop();
                    foreach(string file in Directory.EnumerateFileSystemEntries(dir))
                    {
                        if(++entries>150000)return false;
                        string rel=PackagePaths.Relative(file.Substring(root.Length+1));
                        var flags=File.GetAttributes(file);
                        if((flags&FileAttributes.ReparsePoint)!=0)return false;
                        if((flags&FileAttributes.Directory)!=0) pending.Push(file);
                        else if(file!=mark && !files.Add(rel)) return false;
                    }
                }
                return files.Count>0 && Stamp(root,files)==pair[1];
            }
            catch (Exception ex) when (LocalStore.Recoverable(ex)) { return false; }
        }

        // Only after retargeting the slot. Keep the current view and one
        // earlier verified view. Leave changed, foreign or linked files alone.
        internal static void Collect(string active)
        {
            try
            {
                string cache=Path.Combine(LauncherPaths.DistRoot,"cache");
                if(!Directory.Exists(cache) || !MusicLibrary.Plain(cache))return;
                bool kept=false;
                foreach(string dir in Directory.EnumerateDirectories(cache,"charts-*")
                    .Where(d=>Owned.IsMatch(Path.GetFileName(d)) && MusicLibrary.Plain(d))
                    .OrderByDescending(Directory.GetCreationTimeUtc))
                {
                    if(PackagePaths.Names.Equals(dir,active))continue;
                    if(!kept) { kept=true; continue; }
                    if(Inventory(dir,null,out var files))RemoveKnown(dir,files);
                }
            }
            catch (Exception ex) when (LocalStore.Recoverable(ex)) { }
        }

        private static void RemoveKnown(string root,IEnumerable<string> files)
        {
            foreach(string rel in files.Reverse())
            {
                string path=PackagePaths.Under(root,rel);
                if (File.Exists(path)) File.Delete(path);
                for(string parent=Path.GetDirectoryName(path); parent!=null && !PackagePaths.Names.Equals(parent,root);
                    parent=Path.GetDirectoryName(parent))
                {
                    if(!parent.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("缓存路径不正确");
                    if (Directory.Exists(parent) && !Directory.EnumerateFileSystemEntries(parent).Any())
                        Directory.Delete(parent,false);
                }
            }
            string marker=PackagePaths.Under(root,Marker);
            if(File.Exists(marker))File.Delete(marker);
            if(!Directory.EnumerateFileSystemEntries(root).Any())Directory.Delete(root,false);
        }
    }

    internal static class LibraryFiles
    {
        internal static IEnumerable<string> Notes(Track track)
        {
            foreach(var level in track.levels)
                foreach(var file in Notes(track.Folder,level.FileName)) yield return file;
        }
        internal static IEnumerable<string> Notes(string folder,string name)
        {
            if (File.Exists(Path.Combine(folder,name))) yield return name;
            else
            {
                string stem=Path.GetFileNameWithoutExtension(name);
                yield return stem+"_L.ma2";
                yield return stem+"_R.ma2";
            }
        }
    }
}
