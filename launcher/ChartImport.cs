using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using Ame.Packages;
using static AmeLauncher.MusicLibrary;

namespace AmeLauncher
{
    // Imports never target a game folder. A song becomes visible only after its sound and charts are in place.
    public sealed class ChartImport
    {
        private readonly MusicLibrary library;
        private readonly string game;
        private int added, duplicates, covers;
        private readonly List<string> problems = new List<string>();
        internal int Added => added;
        internal int Duplicates => duplicates;
        internal int Covers => covers;
        internal IReadOnlyList<string> Problems => problems;
        private readonly Action<string> progress;
        private string scratch, workspace;
        private bool templateReady;
        public ChartImport(string pkg, MusicLibrary existing, Action<string> report = null)
        { game = pkg; library = existing; progress = report; }

        public string Run(IEnumerable<string> paths)
        {
            if (string.IsNullOrEmpty(game)) throw new InvalidOperationException("请先选择游戏目录。");
            // Only final publication needs a same-volume directory. The
            // legacy encoder makes its own deeply nested staging tree.
            added=duplicates=covers=0;
            problems.Clear();
            templateReady=false;
            scratch=CreateScratch(LauncherPaths.DistRoot);
            try
            {
                PackagePaths.Under(Root,@"Sinmai_Data\StreamingAssets\A950");
                Directory.CreateDirectory(Pack);
                string marker=PackagePaths.Under(Pack,".ame-library");
                if(!File.Exists(marker)) LocalStore.Text(marker,"1");
                CopyNew(Path.Combine(Assets(game),"A000","DataConfig.xml"),PackagePaths.Under(Pack,"DataConfig.xml"));
                int budget = 4000;
                foreach (string raw in paths)
                {
                    try
                    {
                        string path = raw;
                        if (File.Exists(path))
                        {
                            var name = Path.GetFileName(path);
                            if (name.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)) path = Unpack(path);
                            else if (Regex.IsMatch(name,@"^(Music\.xml|maidata\.txt)$",RegexOptions.IgnoreCase)) path = Path.GetDirectoryName(path);
                            else throw new InvalidDataException("请选择 ZIP、歌曲文件夹或谱面文件。");
                        }
                        Visit(path,0,ref budget);
                    }
                    catch (Exception ex) { problems.Add(Path.GetFileName(raw) + " · " + ex.Message); }
                }
                if (added == 0 && duplicates == 0 && problems.Count == 0) problems.Add("未找到 Music.xml 或 maidata.txt，请选择曲包或歌曲文件夹。");
                return $"新增 {added} 首，重复 {duplicates} 首" + (covers==0 ? "" : $"，其中补全封面 {covers} 首") +
                    (problems.Count == 0 ? "" : $"，{problems.Count} 项未导入\n" + string.Join("\n",problems.Take(5)));
            }
            finally
            {
                FinishScratch(scratch);
                FinishScratch(workspace);
                scratch=workspace=null;
            }
        }

        private static string CreateScratch(string root)
        {
            string path=Path.Combine(root,"ame-"+Guid.NewGuid().ToString("N"));
            if (Directory.Exists(path) || File.Exists(path)) throw new IOException("临时目录已存在");
            Directory.CreateDirectory(path);
            if (!Plain(path)) throw new IOException("不支持链接工作目录");
            return path;
        }
        private string Workspace => workspace ?? (workspace=CreateScratch(Path.GetTempPath()));

        private static void FinishScratch(string path)
        {
            if (string.IsNullOrEmpty(path) || !Regex.IsMatch(Path.GetFileName(path),@"^ame-[a-f0-9]{32}$")) return;
            try
            {
                if (Directory.Exists(path) && Plain(path)) Directory.Delete(path,true);
            }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
        }

        private static bool Media(string name) => Regex.IsMatch(name,@"\.(txt|ma2|xml|acb|awb|ab|png|jpe?g|mp3|ogg|wav|flac|m4a|webp|bmp|gif)$",RegexOptions.IgnoreCase);
        private string Unpack(string path)
        {
            string target = Path.Combine(Workspace,Guid.NewGuid().ToString("N")) + Path.DirectorySeparatorChar;
            Directory.CreateDirectory(target);
            using var zip = ZipFile.OpenRead(path);
            long remaining = 2147483648L;
            if (zip.Entries.Count > 15000) throw new InvalidDataException("压缩包文件过多，请解压后分批添加。");
            foreach(var file in zip.Entries)
            {
                if (string.IsNullOrEmpty(file.Name) || (!Media(file.Name) &&
                    !Regex.IsMatch(file.FullName,@"(?:^|[\\/])MovieData[\\/][0-9]{6}\.(?:dat|mp4)$",RegexOptions.IgnoreCase))) continue;
                string dest = Path.GetFullPath(Path.Combine(target,PackagePaths.Relative(file.FullName)));
                if (!dest.StartsWith(target,StringComparison.OrdinalIgnoreCase) || file.FullName.Contains(":") ||
                    (remaining -= file.Length) < 0 || file.Length > 536870912)
                    throw new InvalidDataException("压缩包路径异常或超过 2 GB，请解压后检查。");
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                file.ExtractToFile(dest,false);
            }
            return target;
        }

        private void Visit(string path, int depth, ref int budget)
        {
            if (!Directory.Exists(path) || !Plain(path) || depth > 7) return;
            if (--budget < 0) throw new InvalidDataException("目录过大，请直接选择曲包文件夹。");
            bool installed = File.Exists(Path.Combine(path,"Music.xml"));
            if (installed || File.Exists(Path.Combine(path,"maidata.txt")))
            {
                try
                {
                    progress?.Invoke($"已添加 {added} 首 · {Path.GetFileName(path)}");
                    if (installed)
                    {
                        PackagePaths.Plain(Path.Combine(path,"Music.xml"));
                        Add(Read(path,"",false,true));
                    }
                    else ConvertProject(path);
                }
                catch (Exception ex) { problems.Add(Path.GetFileName(path) + " · " + ex.Message); }
                return;
            }
            string music = Path.Combine(path,"music");
            if (Directory.Exists(music) && File.Exists(Path.Combine(path,"DataConfig.xml"))) path = music;
            foreach (var child in Folders(path)) Visit(child,depth+1,ref budget);
        }

        private void ConvertProject(string dir)
        {
            // Run the existing offline encoder against an isolated template. It may create receipts
            // and preferences, so even the original maidata folder is only read.
            if (!templateReady)
            {
                // Only pack roots are required. Keeping them flat lets the legacy
                // encoder stage its own subfolders even with a long TEMP path.
                string stock = Path.Combine(Assets(game),"A000"), stub = Path.Combine(Workspace,"A000");
                foreach(string rel in new[]{@"SoundData\music000834.acb","DataConfig.xml"})
                    CopyNew(Path.Combine(stock,rel), Path.Combine(stub,rel));
                foreach(string kind in new[]{"musicVersion","musicGenre"})
                    foreach(string source in Folders(Path.Combine(stock,kind)).Concat(Folders(Path.Combine(Assets(game),"A900",kind))).Concat(Folders(Path.Combine(Pack,kind))))
                        foreach(string xml in Directory.GetFiles(source,"*.xml"))
                            CopyNew(xml,Path.Combine(stub,kind,Path.GetFileName(source),Path.GetFileName(xml)));
                foreach(int n in library.Resources.Where(n=>n>=2000 && n<10000))
                    Directory.CreateDirectory(Path.Combine(stub,"music","music"+n.ToString("D6")));
                templateReady = true;
            }
            string project = Path.Combine(Workspace,Guid.NewGuid().ToString("N").Substring(0,12));
            Directory.CreateDirectory(project);
            foreach(string file in Directory.GetFiles(dir))
                if (Media(file) && !file.EndsWith(".xml",StringComparison.OrdinalIgnoreCase) && Plain(file))
                    File.Copy(file,Path.Combine(project,Path.GetFileName(file)));
            var picture=NormalizeProject(project,out bool wave);
            string fingerprint = Fingerprint(project);
            string receipt=Path.Combine(Root,fingerprint);
            if (File.Exists(receipt))
            {
                if (!Plain(receipt) || new FileInfo(receipt).Length>180)
                    throw new InvalidDataException("导入记录损坏，请检查谱库。");
                // An old receipt alone must not prevent re-importing a deleted track.
                string[] saved=File.ReadAllText(receipt).Split('|');
                if (saved.Length==2 && int.TryParse(saved[0],out int previous))
                {
                    var match=library.Songs.FirstOrDefault(x=>x.Owned && x.id==previous && x.version==saved[1]);
                    if (match!=null && File.Exists(Path.Combine(match.Folder,"Music.xml")))
                    {
                        Duplicate(match,picture,project);
                        return;
                    }
                }
            }
            var result=ProjectMedia.Compile(Workspace,project,wave);
            var track = Read(result.Directory,OwnCode,false,true);
            if (track == null) throw new InvalidDataException("转谱后没有启用的难度。");
            var stored=Add(track,picture,project);
            if (stored.Owned) LocalStore.Text(receipt,stored.id+"|"+stored.version);
        }

        // Work only on our temporary copy. Prefer the chart format's canonical
        // names, then common exports, then an unambiguous single media file.
        private static string NormalizeProject(string dir,out bool wave)
        {
            var files=Directory.GetFiles(dir);
            wave=ProjectMedia.Stage(files,dir);
            var images=files.Where(f=>Regex.IsMatch(f,@"\.(png|jpe?g|bmp|gif)$",RegexOptions.IgnoreCase)).ToArray();
            if (images.Length==0) { ProjectMedia.Cover(dir); return null; }
            var cover=Preferred(images,"bg","jacket","cover","artwork","封面");
            if (cover==null) throw new InvalidDataException("有多张图片，请将封面命名为 bg.png 或 bg.jpg。");
            if (Path.GetFileNameWithoutExtension(cover).Equals("bg",StringComparison.OrdinalIgnoreCase)) return cover;
            string normalized=Path.Combine(dir,"bg"+Path.GetExtension(cover).ToLowerInvariant());
            File.Move(cover,normalized);
            return normalized;
        }

        private static string Preferred(string[] files,params string[] names)
        {
            if (files.Length==1) return files[0];
            foreach (var name in names)
            {
                var matched=files.Where(f=>Path.GetFileNameWithoutExtension(f).Equals(name,StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f=>Path.GetExtension(f).Equals(".png",StringComparison.OrdinalIgnoreCase)?0:1)
                    .ThenBy(f=>f,StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                if (matched!=null) return matched;
            }
            return null;
        }

        private static string Fingerprint(string dir)
        {
            // Two projects may use the same text with different recordings.
            return LocalStore.Hash("import2/"+LocalStore.Digest(Path.Combine(dir,"maidata.txt"))+"/"+
                                   LocalStore.Digest(Path.Combine(dir,"track.mp3")))+".imported";
        }

        private static void CopyNew(string src,string dst)
        {
            if (File.Exists(dst)) return;
            if (!File.Exists(src) || !Plain(src)) throw new IOException("找不到 " + Path.GetFileName(src));
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            File.Copy(src,dst);
        }

        private void Duplicate(Track stored,string picture,string project)
        {
            if (stored.Owned && picture!=null && !library.ExternalResources.Contains(stored.cue) &&
                PackagePaths.Names.Equals(stored.Source,Pack))
            {
                // A timestamp-based scan or an old receipt alone cannot authorize
                // a change. Recheck the installed audio and notes before repair.
                var current=Read(stored.Folder,OwnCode,true,true);
                if (current==null || current.id!=stored.id || current.cue!=stored.cue)
                    throw new InvalidDataException("本地歌曲已变更，请重新扫描后导入");
                CheckLocal(current);
                ChartIdentity.Bind(current,true);
                if (current.version!=stored.version)
                    throw new InvalidDataException("本地谱面或音源已变更，请重新扫描后导入");
                if (ProjectMedia.SupplyCover(stored.cue,picture,project,scratch)) ++covers;
            }
            ++duplicates;
        }

        private Track Add(Track song,string picture=null,string project=null)
        {
            if (song == null) throw new InvalidDataException("歌曲已停用");
            if (song.id <= 0 || song.id >= 20000 || song.cue != song.id % 10000)
                throw new InvalidDataException("该歌曲的编号或音频引用不支持独立导入");
            CheckLocal(song);
            ChartIdentity.Bind(song,true);
            var existing=library.Songs.FirstOrDefault(s=>s.version==song.version);
            if (existing!=null)
            {
                if (project==null && existing.Owned)
                    picture=Art(song.cue).Where(f=>!f.EndsWith(".ab",StringComparison.OrdinalIgnoreCase))
                        .Select(f=>PackagePaths.Under(song.Source,f)).FirstOrDefault(File.Exists);
                Duplicate(existing,picture,project);
                return existing;
            }
            if (library.Resources.Contains(song.cue))
            {
                throw new InvalidDataException("编号与已有歌曲冲突，已保留原曲");
            }
            string name = "music"+song.id.ToString("D6");
            string dest = PackagePaths.Under(Pack,Path.Combine("music",name)), stage = Path.Combine(scratch,Guid.NewGuid().ToString("N"));
            if (Directory.Exists(dest)) throw new InvalidDataException("谱库已有同编号目录，原文件已保留");
            foreach (var level in song.levels)
            {
                string nameOnDisk=level.FileName;
                if (File.Exists(Path.Combine(song.Folder,nameOnDisk)))
                    CopyNew(Path.Combine(song.Folder,nameOnDisk), Path.Combine(stage,nameOnDisk));
                else
                    foreach(var side in new[]{"_L.ma2","_R.ma2"})
                    {
                        string file=Path.GetFileNameWithoutExtension(nameOnDisk)+side;
                        CopyNew(Path.Combine(song.Folder,file),Path.Combine(stage,file));
                    }
            }
            CopyNew(Path.Combine(song.Folder,"Music.xml"),Path.Combine(stage,"Music.xml"));
            string genre = Path.Combine("musicGenre","musicGenre000150","MusicGenre.xml");
            if (File.Exists(Path.Combine(song.Source,genre)) && !File.Exists(Path.Combine(Assets(game),"A900",genre)))
                CopyNew(PackagePaths.Under(song.Source,genre),PackagePaths.Under(Pack,genre));
            var published = new List<string>();
            try
            {
                var media=Pairs(song.cue).Concat(Art(song.cue));
                // Only an explicitly referenced movie in this track's reserved
                // range can be published. Other movie IDs belong to other songs.
                if (song.MovieId==song.cue)
                    media=media.Concat(new[]{".dat",".mp4"}.Select(extension=>Path.Combine("MovieData",song.cue.ToString("D6")+extension)));
                foreach(var rel in media)
                {
                    string src = PackagePaths.Under(song.Source,rel), dst = PackagePaths.Under(Pack,rel);
                    if (!File.Exists(src)) continue;
                    if (new FileInfo(src).Length==0) continue;
                    if (File.Exists(dst)) throw new IOException("谱库已有同名资源 " + Path.GetFileName(dst));
                    string temp = Path.Combine(scratch,Guid.NewGuid().ToString("N"));
                    CopyNew(src,temp);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.Move(temp,dst);
                    published.Add(dst);
                }
                // Check the bytes in their final media locations and the staged
                // note files before publishing the song. A source edited during
                // import must not create a receipt for different content.
                var check=Read(stage,OwnCode,true,true);
                if (check==null || check.id!=song.id || check.cue!=song.cue)
                    throw new InvalidDataException("导入时曲目编号发生变化");
                check.Source=Pack;
                CheckLocal(check);
                ChartIdentity.Bind(check,true);
                if (check.version!=song.version)
                    throw new InvalidDataException("导入过程中音频或谱面已变化，请保存后重新导入");
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                Directory.Move(stage,dest);
            }
            catch { foreach(var file in published) File.Delete(file); throw; }
            library.Resources.Add(song.cue);
            song.Folder=dest; song.Source=Pack; song.Owned=true; song.custom=true; song.pack="我的谱库";
            library.Songs.Add(song);
            added++;
            return song;
        }
    }
}
