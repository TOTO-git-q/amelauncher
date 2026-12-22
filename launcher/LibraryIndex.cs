using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Ame.Packages;

namespace AmeLauncher
{
    internal static class ChartIdentity
    {
        // Numbering remains the game's concern. A local song follows its
        // audio across import roots and assigned IDs. Each chart revision
        // has its own content address, including both sides of paired notes.
        internal static string GameKey(int id) => "game1-"+id.ToString("D6");

        internal static Track Details(Track track)
        {
            // A stock catalogue entry only needs the game's own ID. Hash
            // its actual charts when requested, even if the file metadata
            // is unchanged. No metadata-derived hash enters practice history.
            if (!track.Owned && !track.custom) Bind(track,false);
            return track;
        }

        internal static void Bind(Track track,bool privateAudio)
        {
            string awb=Path.Combine(track.Source,MusicLibrary.Pairs(track.cue).Last());
            if (privateAudio && File.Exists(awb))
            {
                PackagePaths.Plain(awb);
                track.identity="audio1-"+LocalStore.Digest(awb);
            }
            else if (track.custom)
            {
                string key=(track.title+"\n"+track.artist).Normalize(NormalizationForm.FormC);
                track.identity="name1-"+LocalStore.Hash(key);
            }
            else track.identity=GameKey(track.id);
            var revision=new StringBuilder("ame/version/1\n").Append(track.identity).Append('\n');
            foreach (var level in track.levels)
            {
                var hash=new StringBuilder("ame/notes/1\n");
                foreach(string name in LibraryFiles.Notes(track.Folder,level.FileName))
                {
                    string file=Path.Combine(track.Folder,name);
                    if (privateAudio) PackagePaths.Plain(file);
                    hash.Append(LocalStore.Digest(file)).Append('\n');
                }
                level.key="notes1-"+LocalStore.Hash(hash.ToString());
                revision.Append(level.slot).Append(' ').Append(level.key).Append('\n');
            }
            track.version="v1-"+LocalStore.Hash(revision.ToString());
        }
    }

    // Optional derived cache. The mount guard and the game never consume its
    // output as paths or as authority for which files may be mounted.
    internal sealed class LibraryIndex
    {
        private const int Schema=0x414D4503, Max=100000, MaxBytes=64*1024*1024;
        private sealed class Row
        {
            internal string Stamp;
            internal Track Song;
        }
        private readonly Dictionary<string,Row> _before=new Dictionary<string,Row>(StringComparer.Ordinal);
        private readonly Dictionary<string,Row> _after=new Dictionary<string,Row>(StringComparer.Ordinal);
        private string _file;
        private int _hits, _misses;
        private readonly bool _verify;
        internal int Hits => _hits;
        internal int Misses => _misses;
        internal bool Failed {get; private set;}

        internal LibraryIndex(bool verify)
        {
            _verify=verify;
            try
            {
                _file=Path.Combine(LocalStore.DirectoryFor("cache"),"catalog-v3.bin");
                if (!File.Exists(_file) || verify) return;
                if (!MusicLibrary.Plain(_file)) throw new InvalidDataException();
                using var f=new FileStream(_file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
                if (f.Length<40 || f.Length>MaxBytes) throw new InvalidDataException();
                using var read=new BinaryReader(f);
                byte[] payload=read.ReadBytes((int)f.Length-32),check=read.ReadBytes(32);
                using var sha=SHA256.Create();
                if (!check.SequenceEqual(sha.ComputeHash(payload))) throw new InvalidDataException();
                using var r=new BinaryReader(new MemoryStream(payload,false),new UTF8Encoding(false,true));
                if (r.ReadInt32()!=Schema) throw new InvalidDataException();
                int n=r.ReadInt32();
                if (n<0 || n>Max) throw new InvalidDataException();
                for (int i=0;i<n;i++)
                {
                    string id=Text(r);
                    var row=new Row{Stamp=Text(r),Song=ReadTrack(r)};
                    _before.Add(id,row);
                }
                if (r.BaseStream.Position!=r.BaseStream.Length) throw new InvalidDataException();
            }
            catch(Exception ex) when (LocalStore.Recoverable(ex)) { _before.Clear(); Failed=true; }
        }

        private static string Text(BinaryReader r)
        {
            int n=r.ReadInt32();
            if(n<0 || n>1024*1024 || n>r.BaseStream.Length-r.BaseStream.Position)
                throw new InvalidDataException();
            return new UTF8Encoding(false,true).GetString(r.ReadBytes(n));
        }
        private static void Text(BinaryWriter w,string text)
        {
            byte[] b=Encoding.UTF8.GetBytes(text??"");
            if (b.Length>1024*1024) throw new InvalidDataException();
            w.Write(b.Length);
            w.Write(b);
        }

        private static void WriteTrack(BinaryWriter w,Track song)
        {
            w.Write(song!=null);
            if (song==null)return;
            w.Write(song.id); w.Write(song.cue); w.Write(song.MovieId.HasValue);
            if (song.MovieId.HasValue) w.Write(song.MovieId.Value);
            w.Write(song.custom); w.Write(song.Long); w.Write(song.Added); Text(w,song.AddedName);
            Text(w,song.title);Text(w,song.artist);Text(w,song.genre);Text(w,song.bpm);
            Text(w,song.identity);Text(w,song.version);
            w.Write(song.levels.Count);
            foreach(var chart in song.levels)
            {
                w.Write(chart.slot); w.Write(chart.Notes);
                Text(w,chart.level);Text(w,chart.designer);Text(w,chart.FileName);Text(w,chart.key);
            }
        }
        private static Track ReadTrack(BinaryReader r)
        {
            if(!r.ReadBoolean())return null;
            var song=new Track { id=r.ReadInt32(),cue=r.ReadInt32(),MovieId=r.ReadBoolean()?r.ReadInt32():(int?)null,
                custom=r.ReadBoolean(),Long=r.ReadBoolean(),Added=r.ReadInt32(),AddedName=Text(r),title=Text(r),artist=Text(r),genre=Text(r),bpm=Text(r),identity=Text(r),version=Text(r) };
            if (song.id<0 || song.id>999999)throw new InvalidDataException();
            int n=r.ReadInt32();
            if (n<1 || n>64)throw new InvalidDataException();
            for (int i=0;i<n;i++)
            {
                var level=new Track.Difficulty {slot=r.ReadInt32(),Notes=r.ReadInt32(),level=Text(r),designer=Text(r),FileName=Text(r),key=Text(r)};
                if (level.FileName!=Path.GetFileName(level.FileName) || !level.FileName.EndsWith(".ma2",StringComparison.OrdinalIgnoreCase) ||
                    level.FileName.Contains(":"))throw new InvalidDataException();
                song.levels.Add(level);
            }
            return song;
        }

        internal Track Read(string folder,string code,bool owned)
        {
            string id=LocalStore.Hash((owned?"user\n":"pack\n")+code+"\n"+Path.GetFullPath(folder));
            Track song;
            string stamp;
            if (!_verify && _before.TryGetValue(id,out var previous) &&
                previous.Stamp==(stamp=Stamp(folder,previous.Song,owned)))
            {
                Interlocked.Increment(ref _hits);
                song=previous.Song;
                if(song!=null)
                {
                    song.Folder=folder; song.Source=Directory.GetParent(folder)?.Parent?.FullName;
                    song.pack=owned ? "我的谱库" : code; song.Owned=owned;
                }
            }
            else
            {
                Interlocked.Increment(ref _misses);
                if (owned) { PackagePaths.Plain(folder); PackagePaths.Plain(Path.Combine(folder,"Music.xml")); }
                string original=Stamp(folder,null,owned);
                song=MusicLibrary.Read(folder,code,owned);
                stamp=owned ? Stamp(folder,song,true) : original;
                if(song!=null)
                {
                    if (owned || song.custom || _verify) ChartIdentity.Bind(song,owned);
                    else song.identity=ChartIdentity.GameKey(song.id);
                    if(original!=Stamp(folder,null,owned) || (owned && stamp!=Stamp(folder,song,true)))
                        throw new IOException("歌曲正在被编辑，下次扫描将重试");
                }
            }
            lock (_after) _after[id]=new Row{Stamp=stamp, Song=song};
            return song;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct BasicInfo { internal long Created, Access, Written, Changed; internal uint Attributes, Padding; }
        [System.Runtime.InteropServices.DllImport("kernel32.dll",SetLastError=true)]
        private static extern bool GetFileInformationByHandleEx(Microsoft.Win32.SafeHandles.SafeFileHandle file,
            int kind,out BasicInfo info,uint size);

        internal static void Version(StringBuilder tag,FileInfo file,bool owned)
        {
            tag.Append(file.Name).Append(':');
            if (!file.Exists) { tag.Append("missing\n"); return; }
            tag.Append(file.Length).Append(':').Append(file.LastWriteTimeUtc.Ticks).Append(':').Append(file.CreationTimeUtc.Ticks);
            // Editors can restore mtime after a same-size write. For
            // private files include the NTFS change timestamp as well.
            if (owned)
            {
                if ((file.Attributes&FileAttributes.ReparsePoint)!=0) throw new InvalidDataException("不支持链接文件");
                using var f=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
                if(GetFileInformationByHandleEx(f.SafeFileHandle,0,out var info,40) && info.Changed!=0) tag.Append(':').Append(info.Changed);
                else tag.Append(':').Append(LocalStore.Digest(file.FullName));
            }
            tag.Append('\n');
        }

        private static string Stamp(string folder,Track song,bool owned)
        {
            var tag=new StringBuilder();
            void Include(FileInfo file) => Version(tag,file,owned);
            foreach(FileInfo item in new DirectoryInfo(folder).EnumerateFiles()
                .Where(x=>x.Name.Equals("Music.xml",StringComparison.OrdinalIgnoreCase) ||
                    x.Name.Equals(".sinmod-import.xml",StringComparison.OrdinalIgnoreCase) ||
                    x.Extension.Equals(".ma2",StringComparison.OrdinalIgnoreCase))
                .OrderBy(x=>x.Name,StringComparer.Ordinal)) Include(item);
            if (owned && song!=null)
            {
                string pack=Directory.GetParent(folder).Parent.FullName;
                foreach(string rel in MusicLibrary.Pairs(song.cue)) Include(new FileInfo(PackagePaths.Under(pack,rel)));
            }
            return LocalStore.Hash(tag.ToString());
        }

        internal void Publish()
        {
            if (_file==null || _after.Count>Max || (_misses==0 && _after.Count==_before.Count)) return;
            try
            {
                using var data=new MemoryStream();
                using var w=new BinaryWriter(data,Encoding.UTF8,true);
                w.Write(Schema);
                w.Write(_after.Count);
                foreach(var item in _after.OrderBy(x=>x.Key,StringComparer.Ordinal))
                {
                    Text(w,item.Key); Text(w,item.Value.Stamp); WriteTrack(w,item.Value.Song);
                    if(data.Length>MaxBytes-32) return;
                }
                w.Flush();
                using var sha=SHA256.Create();
                byte[] check=sha.ComputeHash(data.GetBuffer(),0,(int)data.Length);
                LocalStore.Write(_file,f=>
                {
                    data.WriteTo(f);
                    f.Write(check,0,check.Length);
                });
                File.Delete(Path.Combine(Path.GetDirectoryName(_file),"catalog-v2.bin"));
            }
            catch(Exception ex) when (LocalStore.Recoverable(ex)) { Failed=true; }
        }
    }
}
