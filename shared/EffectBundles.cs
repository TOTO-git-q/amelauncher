using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Ame.Packages
{
    // UnityFS archives name their writer after the format and player fields.
    // Only the incompatible family actually reproduced on this player is
    // excluded. A version difference alone is not a reason to drop a bundle.
    internal static class EffectBundles
    {
        internal static string Writer(string path)
        {
            if(string.IsNullOrEmpty(path))return null;
            try
            {
                var header = new byte[96];
                int count=0;
                using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,
                    FileShare.Read | FileShare.Delete,128,FileOptions.SequentialScan))
                {
                    while(count<header.Length)
                    {
                        int n=input.Read(header,count,header.Length-count);
                        if(n==0)break;
                        count+=n;
                    }
                }
                if(count<16 || header[7]!=0 || Encoding.ASCII.GetString(header,0,7)!="UnityFS")return null;
                int p=12;
                while(p<count && header[p]!=0)++p;
                int start=++p;
                while(p<count && header[p]!=0)
                {
                    if(header[p]<'0' || header[p]>'9')
                        if(header[p]!='.' && (header[p]<'a' || header[p]>'z'))return null;
                    ++p;
                }
                return p>=count || p<=start ? null : Encoding.ASCII.GetString(header,start,p-start);
            }
            catch(IOException){return null;}
            catch(UnauthorizedAccessException){return null;}
            catch(ArgumentException){return null;}
            catch(NotSupportedException){return null;}
        }

        internal static bool Unsupported(string writer,string player) =>
            writer=="2020.3.48f1" && player=="2018.4.7f1";

        internal static bool IsEffect(string name) =>
            !string.IsNullOrEmpty(name) && name.StartsWith("specialeffect/",StringComparison.OrdinalIgnoreCase) &&
            name.EndsWith(".ab",StringComparison.OrdinalIgnoreCase) &&
            name.IndexOf("..",StringComparison.Ordinal)<0 && name.IndexOf('\\')<0 &&
            name.IndexOf(':')<0 && name.IndexOf('\0')<0;

        // Take an available same-key copy written by this player in pack
        // priority order. Never substitute a different effect or alter a pack.
        internal static string Select(string name,string selected,string player,IList<string> packs)
        {
            if(!IsEffect(name) || !Unsupported(Writer(selected),player))return selected;
            for(int i=packs.Count-1;i>=0;--i)
            {
                if(string.IsNullOrEmpty(packs[i]))continue;
                string path=Path.Combine(packs[i],"AssetBundleImages",name.Replace('/',Path.DirectorySeparatorChar));
                if(!File.Exists(path) || string.Equals(selected,path,StringComparison.OrdinalIgnoreCase))continue;
                if(Writer(path)==player)return path;
            }
            return null;
        }
    }
}
