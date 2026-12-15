using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Ame.Packages;

namespace AmeLauncher
{
    // Explicit, read-only inspection. No dependency loading, game launch,
    // chart import, HID opens or configuration writes. Never echo a path.
    internal static class Doctor
    {
        internal static bool Pending => File.Exists(Path.Combine(LauncherPaths.DistRoot,"recovery","pending.json"));
        internal const string RecoveryMessage = "检测到上次更新或迁移没有完成。请先用 AmeCare 的 recover 恢复上一个版本。存档和账号设置保留在本机。";

        private static readonly string[] Required={
            "AmeLauncher.exe","runtime/ame_kernel.dll","runtime/ame_watchdog.exe",
            "runtime/AmeRuntime.dll","runtime/Ame.Api.dll","runtime/Ame.Api.Unity.dll",
            "runtime/0Harmony.dll","runtime/SinMod.Api.dll",
            "runtime/Mono.Cecil.dll","runtime/MonoMod.RuntimeDetour.dll","runtime/MonoMod.Utils.dll",
            "SinChart.dll","SinMod.Core.dll"
        };

        private static bool Check(string name,string root)
        {
            try
            {
                string path=PackagePaths.Under(root,name);
                if (name.StartsWith("runtime/ame_",StringComparison.OrdinalIgnoreCase))
                {
                    using var f=new BinaryReader(File.OpenRead(path));
                    if (f.ReadUInt16()!=0x5a4d) return false;
                    f.BaseStream.Position=60;
                    int offset=f.ReadInt32();
                    if (offset<64 || offset>f.BaseStream.Length-24) return false;
                    f.BaseStream.Position=offset;
                    return f.ReadUInt32()==0x4550 && f.ReadUInt16()==0x8664;
                }
                string expected=Path.GetFileNameWithoutExtension(name);
                string actual=AssemblyName.GetAssemblyName(path).Name;
                return string.Equals(actual,expected,StringComparison.OrdinalIgnoreCase);
            }
            catch(Exception) { return false; }
        }

        private static string Game(string pkg)
        {
            if(pkg==null)return "missing";
            try
            {
                if (!File.Exists(Path.Combine(pkg,"UnityPlayer.dll")))return "missing";
                var asm=new FileInfo(Path.Combine(pkg,@"Sinmai_Data\Managed\Assembly-CSharp.dll"));
                if (!asm.Exists || asm.Length>128L*1024*1024) return "unreadable";
                var id=Assembly.ReflectionOnlyLoad(File.ReadAllBytes(asm.FullName)).ManifestModule.ModuleVersionId;
                return id==GameEdition.Supported?"tested":"unrecognized";
            }
            catch(Exception) { return "unreadable"; }
        }

        internal static object Run(string[] args)
        {
            if(args.Length!=1) throw new ArgumentException("--doctor");
            string root=LauncherPaths.DistRoot;
            string[] damaged=Required.Where(name=>!Check(name,root)).ToArray();
            AmeConfig config=null;
            try { if (File.Exists(LauncherPaths.ConfigPath)) config=ConfigStore.LoadChecked(LauncherPaths.ConfigPath); }
            catch (Exception) { }
            string pkg=config==null?null:TopologyProbe.ResolvePackageDir(config.CartridgePath);
            string game=Game(pkg);
            object devices=null;
            try { if(config!=null) devices=DeviceProfiles.Run(new[]{"--devices","status"}); }
            catch(Exception) { }
            string theme="unknown";
            try
            {
                string selected=ThemeSpec.Preference(root);
                if (selected=="auto" || selected=="off") theme=selected;
                else { ThemeSpec.Installed(root,selected); theme="installed"; }
            }
            catch(Exception) { theme="fallback"; }
            object mods=null;
            try
            {
                var plan=ModVault.Catalog(config??new AmeConfig());
                mods=new { invalid=plan.Errors.Count,
                    invalidTheme=plan.Ordered.Count(u=>u.Ready && !ThemeAvailable(u)),
                    planned=plan.All.Count(x=>x.Ready),blocked=plan.All.Count(x=>x.Enabled && !x.Ready),
                    packages=plan.All.Select(x=>new {id=x.Id,enabled=x.Enabled,ready=x.Ready,
                        binary=Check(x.Spec.EntryDll,x.Folder),
                        version=Version.TryParse(x.Spec.Version,out var v)?v.ToString():null,native=x.Spec.Native}).ToArray()};
            }
            catch(Exception) { }
            var capacity=Ame.Platform.MemoryHeadroom.Read();
            var memory=new {available=capacity.Physical,commitAvailable=capacity.Commit,advice=capacity.BeforeStart};
            bool updating=Pending;
            bool components=damaged.Length==0 && Environment.Is64BitProcess;
            return new {schema=1,components,damaged,configured=config!=null,game,devices,theme,mods,memory,
                localCharts=Directory.Exists(Path.Combine(MusicLibrary.Pack,"music")) && CartridgeSlot.ChartsEnabled,
                pendingUpdate=updating,ready=components && game=="tested" && !updating};
        }

        private static bool ThemeAvailable(ModUnit unit)
        {
            if(string.IsNullOrEmpty(unit.Spec.ThemeFile))return true;
            try
            {
                string assets=PackagePaths.Under(unit.Folder,"content");
                var theme=ThemeSpec.Read(PackagePaths.Under(unit.Folder,unit.Spec.ThemeFile),
                    Directory.Exists(assets)?assets:LauncherPaths.AssetsDir);
                return PackagePaths.Names.Equals(theme.Id,unit.Id);
            }
            catch(Exception) {return false;}
        }
    }
}
