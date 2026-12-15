using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using Manager;

namespace AmeRuntime.Patches
{
    // The slot is a writable session view. Only shorten links in the list of
    // read-only content packs, after the game has selected and sorted them.
    // Never substitute the slot itself, a save directory or an aliased pack.
    internal static class PackPaths
    {
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        private static extern IntPtr CreateFileW(string path, uint access, uint share, IntPtr security,
            uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        private static extern uint GetFinalPathNameByHandleW(IntPtr file, StringBuilder path, uint size, uint flags);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr file);

        internal static void Install(Harmony h)
        {
            if (!StartupLoad.Supported) return;
            var get=AccessTools.DeclaredMethod(typeof(DataManager),"GetDirs",new[]{
                typeof(string),typeof(string),typeof(List<string>).MakeByRefType()});
            if (get==null || get.ReturnType!=typeof(bool)) return;
            h.Patch(get,postfix:new HarmonyMethod(typeof(PackPaths),nameof(Resolve)));
        }

        private static string Physical(string folder)
        {
            var h=CreateFileW(folder,0,7,IntPtr.Zero,3,0x02000000,IntPtr.Zero);
            if (h==new IntPtr(-1)) return null;
            try
            {
                var buffer=new StringBuilder(512);
                uint size=GetFinalPathNameByHandleW(h,buffer,(uint)buffer.Capacity,0);
                if (size<7 || size>=buffer.Capacity) return null;
                var path=buffer.ToString();
                return path.StartsWith(@"\\?\",StringComparison.Ordinal) && path[5]==':' && path[6]=='\\'
                    ? path.Substring(4) : null;
            }
            finally { CloseHandle(h); }
        }

        internal static string Choose(string mounted, string physical, string package)
        {
            if (string.IsNullOrEmpty(mounted) || string.IsNullOrEmpty(physical) ||
                string.IsNullOrWhiteSpace(package) || !Path.IsPathRooted(package)) return mounted;
            string source=Path.GetFullPath(mounted).TrimEnd('\\','/');
            string leaf=Path.GetFileName(source);
            if (leaf.Length!=4 || string.Equals(source,physical,StringComparison.OrdinalIgnoreCase)) return mounted;
            foreach (string parent in new[]{@"Sinmai_Data\StreamingAssets","option"})
            {
                string suffix=Path.Combine(parent,leaf);
                if (source.EndsWith(@"\slot\"+suffix,StringComparison.OrdinalIgnoreCase) &&
                    physical.Length<=source.Length &&
                    string.Equals(physical,Path.Combine(package,suffix),StringComparison.OrdinalIgnoreCase))
                    return physical.Replace('\\','/');
            }
            return mounted;
        }

        private static void Resolve(bool __result, List<string> __2)
        {
            if (!__result || __2==null) return;
            int changed=0;
            try
            {
                string package=AmeRuntimeConfig.Current.CartridgePath;
                for (int i=0;i<__2.Count;i++)
                {
                    var folder=__2[i];
                    var path=Choose(folder,Physical(folder),package);
                    if (path==folder) continue;
                    __2[i]=path;
                    ++changed;
                }
                AmeLog.Info($"[Startup] pack paths direct={changed} total={__2.Count}");
            }
            catch (Exception ex) { AmeLog.Warn("[Startup] keeping mounted pack paths",ex); }
        }
    }
}
