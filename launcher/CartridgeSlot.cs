using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AmeLauncher
{
    // Only failures before mounting the private pack qualify for a one-run
    // retry. Never retry a started game or skip an unrelated filesystem error.
    internal sealed class ChartMountException : IOException
    {
        internal ChartMountException(string message, Exception cause=null) : base(message,cause) { }
    }

    /// <summary>
    /// AME's own launch folder for the seated cartridge (dist\slot).
    ///
    /// Windows loads DLLs from the exe's folder first, so starting Sinmai.exe inside the cartridge would also
    /// load every proxy left there by older setups (version.dll, dobby.dll, MelonLoader, an old dxgi.dll ...).
    /// The slot holds copies of the two root binaries and the mods' native libraries, plus junctions back to
    /// the cartridge's folders. The game sees a stock install, nothing foreign sits beside its exe, and anything
    /// it writes next to itself lands in the slot, never in the cartridge.
    /// </summary>
    public static class CartridgeSlot
    {
        // Root files of a stock SDEZ that the exe needs beside it.
        private static readonly string[] RootFiles = { "Sinmai.exe", "UnityPlayer.dll" };
        // Cartridge folders the game reads; linked, not copied (they hold gigabytes).
        private static readonly string[] LinkedDirs = { "Sinmai_Data", "MonoBleedingEdge", "am_resources", "bin", "firm" };
        // Small folders the game may write to; copied once so the cartridge's copy is never touched.
        private static readonly string[] OwnedDirs = { "amfs" };

        /// <summary>Brings dist\slot in line with the cartridge and returns its folder.</summary>
        public static string Prepare(string pkgDir) => PrepareForSession(pkgDir,true);

        internal static string PrepareForSession(string pkgDir, bool includeCharts) =>
            PrepareCore(pkgDir, Path.Combine(LauncherPaths.DistRoot, "slot"), Path.Combine(LauncherPaths.RuntimeDir, "native"), includeCharts);

        internal static string PrepareWithData(string pkgDir, bool includeCharts, string dataRoot) =>
            PrepareCore(pkgDir, Path.Combine(LauncherPaths.DistRoot, "slot"), Path.Combine(LauncherPaths.RuntimeDir, "native"), includeCharts, dataRoot);

        public static string Prepare(string pkgDir, string slot, string native) => PrepareCore(pkgDir,slot,native,true);

        private static string PrepareCore(string pkgDir, string slot, string native, bool includeCharts, string dataRoot = null)
        {
            Directory.CreateDirectory(slot);
            if (!MusicLibrary.Plain(slot)) throw new IOException("启动目录是链接，请检查启动器安装位置。");

            foreach (string name in RootFiles)
            {
                string src = Path.Combine(pkgDir, name);
                if (!File.Exists(src)) throw new FileNotFoundException("游戏文件不完整，请重新选择游戏目录。", src);
                CopyIfChanged(src, Path.Combine(slot, name));
            }

            if (Directory.Exists(native))
                foreach (string dll in Directory.GetFiles(native, "*.dll"))
                    CopyIfChanged(dll, Path.Combine(slot, Path.GetFileName(dll)));

            foreach (string name in LinkedDirs)
                Link(Path.Combine(slot, name), name == "Sinmai_Data" && dataRoot != null ? dataRoot : Path.Combine(pkgDir, name));
            PrepareOptions(pkgDir,slot,includeCharts);

            foreach (string name in OwnedDirs)
            {
                string src = Path.Combine(pkgDir, name), dst = Path.Combine(slot, name);
                if (Directory.Exists(src) && !Directory.Exists(dst)) ModVault.CopyDirectory(src, dst);
            }
            return slot;
        }

        internal static bool ChartsEnabled => !File.Exists(Path.Combine(MusicLibrary.Root,"disabled"));
        private static void PrepareOptions(string pkg,string slot,bool includeCharts)
        {
            string source = Path.Combine(pkg,"option"), view = Path.Combine(slot,"option");
            // The previous build used one junction directly to the game. Never create a file beneath it.
            if (Directory.Exists(view) && !MusicLibrary.Plain(view)) Directory.Delete(view,false);
            string owner = Path.Combine(view,".ame-options");
            if (!Directory.Exists(view))
            {
                Directory.CreateDirectory(view);
                File.WriteAllText(owner,"1");
            }
            if (!MusicLibrary.Plain(view) || !File.Exists(owner)) throw new IOException("运行目录已有其他曲包文件夹，请检查 " + view);
            // Validate the entire plan before changing the last working view.
            // Repeated launches leave matching links (including N990) alone.
            string[] current=Directory.GetDirectories(view);
            foreach(string dir in current)
            {
                if (MusicLibrary.Plain(dir)) throw new IOException("保留未识别的曲包目录 " + dir);
            }
            var wanted=new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(string dir in MusicLibrary.Folders(source))
                wanted.Add(Path.GetFileName(dir),dir);
            string charts=null;
            LibraryMount.Clear();
            if (includeCharts && ChartsEnabled && Directory.Exists(Path.Combine(MusicLibrary.Pack,"music")))
            {
                charts=LibraryMount.Prepare(pkg);
                int number=990;
                while (number>=901 && wanted.ContainsKey("N"+number)) number--;
                if (number<901) throw new ChartMountException("没有可用的自制谱曲包编号。");
                wanted.Add("N"+number,charts);
            }
            foreach (var item in wanted) Link(Path.Combine(view,item.Key),item.Value);
            foreach (string dir in current)
                if (!wanted.ContainsKey(Path.GetFileName(dir)) && !MusicLibrary.Plain(dir))
                    Directory.Delete(dir,false);
            ChartView.Collect(charts);
        }

        private static void CopyIfChanged(string src, string dst)
        {
            var s = new FileInfo(src);
            var d = new FileInfo(dst);
            if (d.Exists && !MusicLibrary.Plain(dst))
                throw new IOException("启动目录存在同名链接，已保留原内容。请先检查 "+dst);
            if (d.Exists && d.Length == s.Length && d.LastWriteTimeUtc == s.LastWriteTimeUtc) return;
            File.Copy(src, dst, true);
            File.SetLastWriteTimeUtc(dst, s.LastWriteTimeUtc);
        }

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        private static extern SafeFileHandle CreateFileW(string path,uint access,uint share,
            IntPtr security,uint creation,uint flags,IntPtr template);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file,StringBuilder path,uint length,uint flags);

        private static string FinalFolder(string path)
        {
            // Request no data access. Follow junctions for comparison only.
            const uint backupSemantics=0x02000000;
            using var dir=CreateFileW(path,0,7,IntPtr.Zero,3,backupSemantics,IntPtr.Zero);
            if (dir.IsInvalid) return null;
            var resolved=new StringBuilder(1024);
            uint n=GetFinalPathNameByHandleW(dir,resolved,(uint)resolved.Capacity,0);
            return n>0 && n<resolved.Capacity ? resolved.ToString() : null;
        }

        internal static bool LinksTo(string link, string target)
        {
            var actual=FinalFolder(link);
            return actual!=null && string.Equals(actual,FinalFolder(target),StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Reconcile an AME link without touching the directory it points to.</summary>
        internal static void Link(string link, string target)
        {
            if (Directory.Exists(link))
            {
                if ((File.GetAttributes(link) & FileAttributes.ReparsePoint) == 0)
                    throw new IOException("启动目录存在同名文件夹，已保留原内容。请先检查 " + link);
                if (LinksTo(link,target)) return;
                Directory.Delete(link, false); // removes the junction itself; the cartridge folder is untouched
            }
            if (!Directory.Exists(target)) return;

            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"), "/d /v:off /c mklink /J \"%AME_LINK%\" \"%AME_SOURCE%\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.EnvironmentVariables["AME_LINK"] = Path.GetFullPath(link);
            psi.EnvironmentVariables["AME_SOURCE"] = Path.GetFullPath(target);
            using (var p = Process.Start(psi))
            {
                string err = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0 || !Directory.Exists(link))
                    throw new IOException("无法连接游戏目录 " + Path.GetFileName(link) + "。请检查磁盘和目录权限。 " + err.Trim());
            }
        }
    }
}
