using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace AmeLauncher
{
    // Explicit, local practice bookmarks. These never write game scores,
    // card data, rank or achievements, and do not track ordinary sessions.
    internal sealed class PracticeBook
    {
        public int schema=1;
        public List<string> favorites=new List<string>();
        public Dictionary<string,Progress> charts=new Dictionary<string,Progress>();
        public sealed class Progress
        {
            public int starts, lastBar;
            public long editedUtc;
        }

        internal static string Key(Track song, Track.Difficulty chart) =>
            LocalStore.Hash(song.identity+"/"+chart.slot+"/"+chart.key);

        private const int Limit=16*1024*1024;
        private static readonly JavaScriptSerializer Json=new JavaScriptSerializer { MaxJsonLength=Limit,RecursionLimit=8 };

        internal static PracticeBook Read(string path)
        {
            if(!File.Exists(path))return new PracticeBook();
            var book=Json.Deserialize<PracticeBook>(LocalStore.ReadText(path,Limit));
            if(book==null || book.schema!=1 || book.favorites==null || book.charts==null ||
               book.charts.Any(x=>x.Value==null || x.Value.starts<0 || x.Value.lastBar<0))
                throw new InvalidDataException("练习册不可读，已保留原文件和备份");
            return book;
        }

        internal static PracticeBook Open(Action<PracticeBook> edit=null)
        {
            string root=LocalStore.DirectoryFor("personal");
            string file=Path.Combine(root,"practice.json");
            using var gate=new Mutex(false,@"Local\AmePractice."+LocalStore.Hash(root.ToUpperInvariant()));
            bool entered=false;
            try
            {
                try { entered=gate.WaitOne(4000); } catch(AbandonedMutexException) { entered=true; }
                if (!entered) throw new IOException("另一项练习记录正在保存");
                var book=Read(file);
                if (edit!=null)
                {
                    edit(book);
                    string text=Json.Serialize(book);
                    if (Encoding.UTF8.GetByteCount(text)>Limit) throw new IOException("练习册已满");
                    LocalStore.Text(file,text,true);
                }
                return book;
            }
            finally { if(entered)gate.ReleaseMutex(); }
        }
    }

    internal static class LibraryCommands
    {
        internal static object Run(string[] args)
        {
            const string usage="--library status | verify | list | import <folder-or-zip> | show <id> | favorite <id> on/off | practice <id> <slot> <bar>";
            if (args.Length<2) throw new ArgumentException(usage);
            string action=args[1];
            var config=ConfigStore.LoadChecked(LauncherPaths.ConfigPath);
            string pkg=TopologyProbe.ResolvePackageDir(config.CartridgePath);
            if (pkg==null) throw new InvalidDataException("需要先指定本机游戏目录");
            if (action=="import" && args.Length==3)
            {
                // Serialize imports with desktop and play sessions. Do not
                // import into a pack that an open game might still read.
                using var instance=new Mutex(true,@"Local\AmeLauncher.Desktop",out bool first);
                if (!first) throw new InvalidDataException("请在游戏和管理页关闭后导入");
                var before=MusicLibrary.Scan(pkg);
                var existing=new HashSet<int>(before.Songs.Select(x=>x.id));
                var importer=new ChartImport(pkg,before);
                string message=importer.Run(new[]{Path.GetFullPath(args[2])});
                var imported=before.Songs.Where(x=>x.Owned && !existing.Contains(x.id))
                    .Select(x=>new{x.id,x.version,x.identity,levels=x.levels.Select(l=>l.slot).ToArray()}).ToArray();
                if (importer.Added==0 && importer.Duplicates==0) throw new InvalidDataException(message);
                return new {message,added=importer.Added,duplicates=importer.Duplicates,covers=importer.Covers,issues=importer.Problems.Count,imported};
            }
            var catalog=MusicLibrary.Scan(pkg,null,action=="verify");
            var songs=catalog.Songs;
            if(args.Length==2 && (action=="status" || action=="verify"))
                return new {songs=songs.Count,custom=songs.Count(x=>x.custom),levels=songs.Where(x=>x.custom).Sum(x=>x.levels.Count),
                    distinct=songs.Select(x=>string.IsNullOrEmpty(x.version)?x.identity:x.version).Distinct().Count(),overrides=catalog.Overrides,
                    hits=catalog.CacheHits,misses=catalog.CacheMisses,unavailable=catalog.CacheUnavailable,
                    issues=catalog.Issues.Count};
            if (action=="list" && args.Length==2)
            {
                var book=PracticeBook.Open();
                return songs.Where(x=>x.custom||book.favorites.Contains(x.identity))
                    .Select(ChartIdentity.Details)
                    .Select(x=>new{x.id,x.title,x.identity,x.version,favorite=book.favorites.Contains(x.identity)}).ToArray();
            }
            if (args.Length<3 || !int.TryParse(args[2],out var id)) throw new ArgumentException(usage);
            var song=songs.SingleOrDefault(x=>x.id==id);
            if(song==null) throw new InvalidDataException("未找到曲目");
            ChartIdentity.Details(song);
            Action<PracticeBook> change=null;
            if (args.Length==4 && action=="favorite" && (args[3]=="on" || args[3]=="off"))
            {
                change=book=>{
                    book.favorites.RemoveAll(x=>x==song.identity);
                    if (args[3]=="on")book.favorites.Add(song.identity);
                };
            }
            else if (args.Length==5 && action=="practice" && int.TryParse(args[3],out int slot) &&
                     int.TryParse(args[4],out int bar) && bar>=0 && bar<=999999)
            {
                var level=song.levels.SingleOrDefault(x=>x.slot==slot);
                if(level==null)throw new InvalidDataException("未找到该难度");
                var key=PracticeBook.Key(song,level);
                change=book=>{
                    if (!book.charts.TryGetValue(key,out var current))
                        book.charts[key]=current=new PracticeBook.Progress();
                    current.starts=checked(current.starts+1);
                    current.lastBar=bar;
                    current.editedUtc=DateTime.UtcNow.Ticks;
                };
            }
            else if (args.Length!=3 || action!="show") throw new ArgumentException(usage);
            var state=PracticeBook.Open(change);
            return new {song.id,song.title,song.artist,song.bpm,song.identity,song.version,
                favorite=state.favorites.Contains(song.identity),
                levels=song.levels.Select(x=>new {x.slot,x.level,x.key,
                    progress=state.charts.TryGetValue(PracticeBook.Key(song,x),out var rec)?rec:null}).ToArray()};
        }
    }

    internal static class LocalCommands
    {
        // Single-purpose developer CLI. This is separate from the read-only
        // MCP and never owns the desktop, redirects input or launches a game.
        internal static bool Handle(string[] args)
        {
            if (args.Length==0) return false;
            Func<string[],object> run;
            switch (args[0])
            {
                case "--library": run=LibraryCommands.Run; break;
                case "--doctor": run=Doctor.Run; break;
                case "--devices": run=DeviceProfiles.Run; break;
                case "--theme": run=ThemeCommands.Run; break;
                default: return false;
            }
            using var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
            var json=new JavaScriptSerializer{MaxJsonLength=16*1024*1024};
            try
            {
                bool readOnly=args[0]=="--doctor" || (args.Length>1 &&
                    (args[0]=="--devices" && args[1]=="status" ||
                     args[0]=="--theme" && (args[1]=="list" || args[1]=="check" || args[1]=="preview")));
                if (!readOnly && Doctor.Pending) throw new InvalidDataException(Doctor.RecoveryMessage);
                // Import holds the same mutex for other entry points as well.
                bool first=true;
                using var gate=readOnly || (args[0]=="--library" && args.Length>1 && args[1]=="import")
                    ? null : new Mutex(true,@"Local\AmeLauncher.Desktop",out first);
                if (!first) throw new InvalidDataException("请先退出游戏、维护工具或管理页");
                output.WriteLine(json.Serialize(new {ok=true,data=run(args)}));
            }
            catch(Exception ex)
            {
                Environment.ExitCode=2;
                string reason=ex is InvalidDataException || ex is ArgumentException ? ex.Message : ex.GetType().Name;
                output.WriteLine(json.Serialize(new {ok=false,error=reason}));
            }
            return true;
        }
    }
}
