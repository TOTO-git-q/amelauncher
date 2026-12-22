using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using System.Globalization;
using Ame.Packages;

namespace AmeLauncher
{
    public sealed class Track
    {
        public int id, cue;
        public string title, artist, genre, bpm, pack;
        public string identity, version;
        public bool custom;
        public readonly List<Difficulty> levels = new List<Difficulty>();
        internal string Folder;
        internal string Source;
        internal bool Owned;
        internal int? MovieId;
        /// <summary>The game version the song came with: its number and name in Music.xml, -1 and "" where it has none.</summary>
        internal int Added = -1;
        internal string AddedName = "";
        /// <summary>A song that takes two tracks.</summary>
        internal bool Long;
        /// <summary>Whether any installed pack holds the movie file the song names.</summary>
        internal bool HasMovie;
        public sealed class Difficulty { public int slot; public string level, designer, key; internal string FileName; internal int Notes; }
    }

    public sealed class MusicLibrary
    {
        internal const string OwnCode = "A950";
        internal static string Root => Path.Combine(LauncherPaths.DistRoot, "charts");
        internal static string Assets(string pkg) => Path.Combine(pkg, "Sinmai_Data", "StreamingAssets");
        internal static string Pack => Path.Combine(Assets(Root), OwnCode);
        public readonly List<Track> Songs = new List<Track>();
        public readonly List<string> Issues = new List<string>();
        public int Overrides, CacheHits, CacheMisses;
        public bool CacheUnavailable;
        internal readonly HashSet<int> Resources = new HashSet<int>();
        internal readonly HashSet<int> ExternalResources = new HashSet<int>();
        private readonly HashSet<int> _movies = new HashSet<int>();
        private static readonly Regex ResourceFile=new Regex(
            @"^(?:music(?<id>[0-9]{6})\.(?:acb|awb)|ui_jacket_(?<id>[0-9]{6})(?:_s)?\.(?:ab|png|jpe?g)|(?<id>[0-9]{6})\.(?:dat|mp4))$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

        // A pack can contain sound, movies or jackets for songs it doesn't list.
        // Reserve these numbers when allocating new imports without mistaking
        // them for playable tracks. Existing libraries keep their original IDs.
        private void ReserveMedia(string pack)
        {
            foreach(string child in new[]{@"AssetBundleImages\jacket",@"AssetBundleImages\jacket_s","SoundData","MovieData"})
            {
                string dir=Path.Combine(pack,child);
                if (!Directory.Exists(dir)) continue;
                foreach(string file in Directory.EnumerateFiles(dir))
                {
                    var hit=ResourceFile.Match(Path.GetFileName(file));
                    if (!hit.Success || !int.TryParse(hit.Groups["id"].Value,out int n)) continue;
                    Resources.Add(n);
                    if (child=="MovieData") _movies.Add(n);
                }
            }
        }
        internal static bool Plain(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
        internal static IEnumerable<string> Folders(string path) =>
            Directory.Exists(path) ? Directory.EnumerateDirectories(path).OrderBy(p => p, StringComparer.OrdinalIgnoreCase) : Enumerable.Empty<string>();

        internal static Track Read(string dir, string pack, bool owned, bool importing=false)
        {
            string file = Path.Combine(dir, "Music.xml");
            using var reader = XmlReader.Create(file, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024
            });
            var xml = XElement.Load(reader);
            if ((bool?)xml.Element("disable") == true) return null;
            string Field(string name, string part = "str") => xml.Element(name)?.Element(part)?.Value.Trim() ?? "";
            if (!int.TryParse(Field("name","id"), out int id) || id < 0 || id > 999999)
                throw new InvalidDataException("缺少歌曲编号或曲名");
            string genre = Field("genreName");
            var song = new Track {
                id = id, cue = int.TryParse(Field("cueName","id"), out int cue) ? cue : id % 10000,
                MovieId = int.TryParse(Field("movieName","id"),out int movie) ? movie : (int?)null,
                title = Field("name").Length == 0 ? "♪ " + id : Field("name"), artist = Field("artistName"), genre = genre,
                bpm = xml.Element("bpm")?.Value ?? "", pack = owned ? "我的谱库" : pack,
                custom = owned || pack.Equals("A900",StringComparison.OrdinalIgnoreCase) || Field("genreName","id") == "150" ||
                    Regex.IsMatch(genre,@"自制|自製|創作|custom|fan.?made",RegexOptions.IgnoreCase) || File.Exists(Path.Combine(dir,".sinmod-import.xml")),
                Folder = dir, Source = Directory.GetParent(dir)?.Parent?.FullName, Owned = owned,
                Added = int.TryParse(Field("AddVersion","id"),out int added) ? added : -1, AddedName = Field("AddVersion"),
                Long = xml.Element("longMusic")?.Value.Trim() is "1" or "true"
            };
            int index = -1;
            foreach (var note in xml.Element("notesData")?.Elements("Notes") ?? Enumerable.Empty<XElement>())
            {
                index++;
                if ((bool?)note.Element("isEnable") == false) continue;
                int whole = (int?)note.Element("level") ?? 0, fraction = (int?)note.Element("levelDecimal") ?? 0;
                string path = note.Element("file")?.Element("path")?.Value.Trim();
                if (string.IsNullOrWhiteSpace(path) || path != Path.GetFileName(path) || !path.EndsWith(".ma2",StringComparison.OrdinalIgnoreCase)
                    || path.Contains(":"))
                {
                    if ((importing || owned) && !string.IsNullOrWhiteSpace(path)) throw new InvalidDataException("谱面文件名无效");
                    continue;
                }
                if (!File.Exists(Path.Combine(dir,path)))
                {
                    string stem = Path.Combine(dir,Path.GetFileNameWithoutExtension(path));
                    if (!File.Exists(stem + "_L.ma2") || !File.Exists(stem + "_R.ma2"))
                    {
                        if (importing || owned) throw new InvalidDataException("缺少谱面 " + path);
                        continue;
                    }
                }
                song.levels.Add(new Track.Difficulty {
                    slot = index, level = whole + "." + fraction.ToString(CultureInfo.InvariantCulture),
                    designer = note.Element("notesDesigner")?.Element("str")?.Value.Trim() ?? "", FileName = path,
                    Notes = Math.Max(0,(int?)note.Element("maxNotes") ?? 0)
                });
            }
            if (song.levels.Count == 0) throw new InvalidDataException("没有可读的 .ma2 谱面");
            return song;
        }

        internal static void CheckLocal(Track song)
        {
            if(song.id<=0 || song.cue<=0 || song.cue!=song.id%10000)
                throw new InvalidDataException("歌曲编号或音频编号不正确");
            foreach(string rel in Pairs(song.cue))
            {
                var file=new FileInfo(PackagePaths.Under(song.Source,rel));
                if(!file.Exists || file.Length==0)throw new InvalidDataException("缺失或空文件 "+file.Name);
            }
            foreach(string name in LibraryFiles.Notes(song))
                if(new FileInfo(PackagePaths.Under(song.Folder,name)).Length==0)
                    throw new InvalidDataException("谱面是空文件 "+name);
        }

        public static MusicLibrary Scan(string pkg) => Scan(pkg,null);

        internal static MusicLibrary Scan(string pkg, IProgress<MusicLibrary> preview) => Scan(pkg,preview,false);
        internal static MusicLibrary Scan(string pkg, IProgress<MusicLibrary> preview,bool verify)
        {
            var index=new LibraryIndex(verify);
            var result = new MusicLibrary();
            var local = new MusicLibrary();
            var byId = new Dictionary<int,Track>();
            var incomplete = new Dictionary<int,string>();

            void Merge(Track song)
            {
                result.Resources.Add(song.id % 10000);
                result.Resources.Add(song.cue);
                if (!song.Owned) { result.ExternalResources.Add(song.id % 10000); result.ExternalResources.Add(song.cue); }
                if (byId.ContainsKey(song.id)) result.Overrides++;
                byId[song.id] = song;
            }

            void AddPack(string path, bool owned)
            {
                result.ReserveMedia(path);
                string code = Path.GetFileName(path);
                var dirs = Folders(Path.Combine(path,"music")).ToArray();
                if (dirs.Length==0) return;
                foreach(string dir in dirs)
                {
                    string name=Path.GetFileName(dir);
                    if (name.StartsWith("music",StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(name.Substring(5),NumberStyles.None,CultureInfo.InvariantCulture,out int n))
                    {
                        result.Resources.Add(n%10000);
                        if(!owned)result.ExternalResources.Add(n%10000);
                    }
                }
                var tracks = new Track[dirs.Length];
                var errors = new Exception[dirs.Length];
                // Keep slow file reads off the UI. Merge serially in the original
                // pack order so later packs still win, even on cold storage.
                Parallel.For(0,dirs.Length,new ParallelOptions { MaxDegreeOfParallelism=3 },i=>
                {
                    if (!File.Exists(Path.Combine(dirs[i],"Music.xml"))) return;
                    try
                    {
                        var song=index.Read(dirs[i],code,owned);
                        if(owned && song!=null) CheckLocal(song);
                        tracks[i]=song;
                    }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is XmlException || ex is FormatException || ex is OverflowException || ex is ArgumentException)
                    {
                        errors[i] = ex;
                    }
                });
                for (int i=0; i<dirs.Length; ++i)
                {
                    if (tracks[i]!=null)
                    {
                        if (owned) local.Songs.Add(tracks[i]);
                        else Merge(tracks[i]);
                    }
                    else if (errors[i]!=null)
                    {
                        var ex=errors[i];
                        string name=Path.GetFileName(dirs[i]), issue=code + " / " + name + " · " + ex.Message;
                        // Base data sometimes reserves the song and ships its playable files in an option.
                        if (!owned && ex is InvalidDataException && name.StartsWith("music",StringComparison.OrdinalIgnoreCase)
                            && int.TryParse(name.Substring(5),out int number)) incomplete[number]=issue;
                        else result.Issues.Add(issue);
                    }
                }
            }
            // Let players browse the small private library immediately. Only the
            // complete catalogue is used for imports and collision detection.
            AddPack(Pack,true);
            if (local.Songs.Count>0) preview?.Report(local);
            if (!string.IsNullOrWhiteSpace(pkg))
            {
                foreach (var root in new[]{Assets(pkg),Path.Combine(pkg,"option")})
                    foreach (string path in Folders(root))
                        if (Regex.IsMatch(Path.GetFileName(path),@"^[A-Za-z]\d{3}$")) AddPack(path,false);
            }
            foreach (var group in local.Songs.GroupBy(song=>song.cue))
            {
                bool repeated=group.Skip(1).Any();
                foreach(var song in group)
                {
                    if(repeated || byId.ContainsKey(song.id) || result.ExternalResources.Contains(song.cue))
                    {
                        result.Issues.Add(song.title+" 编号冲突，已保留原有歌曲");
                        continue;
                    }
                    Merge(song);
                }
            }
            foreach(var pair in incomplete)
                if(!byId.ContainsKey(pair.Key)) result.Issues.Add(pair.Value);
            foreach(var song in byId.Values) song.HasMovie=song.MovieId.HasValue && result._movies.Contains(song.MovieId.Value);
            result.Songs.AddRange(byId.Values.OrderByDescending(t=>t.custom).ThenBy(t=>t.id));
            index.Publish();
            result.CacheHits=index.Hits;
            result.CacheMisses=index.Misses;
            result.CacheUnavailable=index.Failed;
            return result;
        }

        internal static IEnumerable<string> Pairs(int id)
        {
            string stem = "music" + id.ToString("D6");
            yield return Path.Combine("SoundData",stem + ".acb");
            yield return Path.Combine("SoundData",stem + ".awb");
        }
        internal static IEnumerable<string> Art(int id)
        {
            string stem = "ui_jacket_" + id.ToString("D6");
            foreach(string ext in new[]{".ab",".png",".jpg",".jpeg"})
            {
                yield return Path.Combine("AssetBundleImages","jacket",stem + ext);
                yield return Path.Combine("AssetBundleImages","jacket_s",stem + "_s" + ext);
            }
        }
    }
}
