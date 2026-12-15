using System;
using System.Collections.Generic;
using System.IO;

namespace AmeRuntime.Patches
{
    // A logical music jacket has two sizes. The game asks for a PNG-shaped key
    // even when its texture is inside a bundle. Never derive a disk path from a
    // request: only the mounted library's enumerated files can become candidates.
    internal sealed class JacketIndex
    {
        internal sealed class Source
        {
            internal string Key;
            internal string Bundle;
            internal string Image;
            internal Source Other;
            internal bool Failed { get; set; }
            internal WeakReference Last { get; set; }
        }

        private readonly Dictionary<string,Source> _keys =
            new Dictionary<string,Source>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int,Source> _byNumber = new Dictionary<int,Source>();
        internal Source ByNumber(int song) => _byNumber.TryGetValue(song,out var source) ? source : null;
        internal IEnumerable<Source> Sources => _keys.Values;
        internal int Count => _keys.Count/2;

        internal Source Find(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (key.IndexOf('\\')>=0) key=key.Replace('\\','/');
            return _keys.TryGetValue(key,out var item) ? item : null;
        }

        internal void AddPack(string dir)
        {
            if (!File.Exists(Path.Combine(dir,".ame-library"))) return;
            Collect(Path.Combine(dir,"AssetBundleImages","jacket"),false);
            Collect(Path.Combine(dir,"AssetBundleImages","jacket_s"),true);
        }

        private void Collect(string folder,bool small)
        {
            if (!Directory.Exists(folder)) return;
            const string prefix="ui_jacket_";
            foreach (string file in Directory.EnumerateFiles(folder,prefix+"*"))
            {
                string ext=Path.GetExtension(file).ToLowerInvariant();
                if (ext!=".ab" && ext!=".png" && ext!=".jpg" && ext!=".jpeg") continue;
                string name=Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                if (name.Length!=prefix.Length+6+(small?2:0) || !name.StartsWith(prefix,StringComparison.Ordinal)
                    || (small && !name.EndsWith("_s",StringComparison.Ordinal))) continue;
                string id=name.Substring(prefix.Length,6);
                if (id=="000000" || !int.TryParse(id,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int number)) continue;
                string largeKey="jacket/"+prefix+id+".png";
                if (!_keys.TryGetValue(largeKey,out var large))
                {
                    large=new Source { Key=largeKey };
                    var thumb=new Source { Key="jacket_s/"+prefix+id+"_s.png", Other=large };
                    large.Other=thumb;
                    _keys.Add(large.Key,large);
                    _keys.Add(thumb.Key,thumb);
                    _byNumber.Add(number,large);
                }
                var target=small ? large.Other : large;
                if (ext==".ab")
                    target.Bundle=(small ? "jacket_s/" : "jacket/")+name+ext;
                else if (target.Image==null || Rank(ext)<Rank(Path.GetExtension(target.Image).ToLowerInvariant()))
                    target.Image=file;
            }
        }

        private static int Rank(string ext) => ext==".png" ? 0 : ext==".jpg" ? 1 : 2;

        // Guard the native decoder before allocating a GPU texture. Imported
        // images are normally 400 or 200 pixels. Permit larger user artwork.
        internal static byte[] ReadBoundedImage(string path)
        {
            using var stream=File.OpenRead(path);
            if (stream.Length<24 || stream.Length>8*1024*1024)
                throw new InvalidDataException("Invalid cover file length");
            using var reader=new BinaryReader(stream);
            var bytes=reader.ReadBytes((int)stream.Length);
            if (bytes.Length!=stream.Length || !SafeDimensions(bytes))
                throw new InvalidDataException("Invalid or oversized cover image");
            return bytes;
        }

        private static bool SafeDimensions(byte[] b)
        {
            int Word(int i) => (b[i]<<8)|b[i+1];
            bool Allowed(int x,int y) => x>0 && y>0 && x<=4096 && y<=4096 && x*y<=4194304;
            if (Word(0)==0x8950 && Word(2)==0x4e47 && Word(4)==0x0d0a && Word(6)==0x1a0a
                && Word(12)==0x4948 && Word(14)==0x4452)
                return Word(16)==0 && Word(20)==0 && Allowed(Word(18),Word(22));
            if (Word(0)!=0xffd8) return false;
            int pos=2;
            while (pos<b.Length && b[pos++]==0xff)
            {
                while (pos<b.Length && b[pos]==0xff) pos++;
                if (pos+3>b.Length) return false;
                int marker=b[pos++];
                if (marker==0xda || marker==0xd9) return false;
                int length=Word(pos);
                if (length<2 || pos+length>b.Length) return false;
                if (marker>=0xc0 && marker<=0xc3)
                    return length>=8 && Allowed(Word(pos+5),Word(pos+3));
                pos+=length;
            }
            return false;
        }
    }
}
