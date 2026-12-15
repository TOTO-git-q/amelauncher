using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using Ame.Packages;

namespace AmeLauncher
{
    // Packages contain executable code. The caller obtains trust confirmation
    // before staging. Validation and management never run a plugin's code.
    internal sealed class ModInstaller
    {
        private const long MaxBytes = 2L * 1024 * 1024 * 1024;
        private const int MaxFiles = 8192;
        private readonly HashSet<string> names = new HashSet<string>(PackagePaths.Names);
        private readonly byte[] buffer = new byte[81920];
        private long bytes;
        private readonly string stage;

        internal ModInstaller(string mods)
        {
            PackagePaths.Plain(mods);
            Directory.CreateDirectory(mods);
            stage = Path.Combine(mods, ".install-" + Guid.NewGuid().ToString("N"));
        }

        internal string Install(string path, AmeConfig cfg)
        {
            string source = Path.GetFullPath(path);
            PackagePaths.Plain(source);
            if (Directory.Exists(source) && stage.StartsWith(source.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                throw new IOException("请单独选择插件目录。");
            if (Directory.Exists(stage)) throw new IOException("临时目录已被占用。");
            Directory.CreateDirectory(stage);
            try
            {
                if (Directory.Exists(source))
                {
                    if (!File.Exists(PackagePaths.Under(source, "plugin.json"))) throw new InvalidDataException("缺少 plugin.json。");
                    CopyFolder(source, "");
                }
                else if (PackagePaths.Names.Equals(Path.GetExtension(source), ".amemod")) Extract(source);
                else throw new InvalidDataException("请选择 .amemod 或插件文件夹。");

                string package = stage;
                if (!File.Exists(Path.Combine(stage, "plugin.json")))
                {
                    var children = Directory.GetFileSystemEntries(stage);
                    if (children.Length != 1 || !Directory.Exists(children[0]))
                        throw new InvalidDataException("压缩包内应只有一个插件，根目录缺少 plugin.json。");
                    package = children[0];
                }
                var spec = PluginCatalog.Inspect(package);
                string dest = PackagePaths.Under(LauncherPaths.ModsDir, spec.Id);
                var catalog = PluginCatalog.Scan(LauncherPaths.ModsDir, cfg.Mods);
                if (File.Exists(dest) || Directory.Exists(dest) || catalog.All.Any(u => PackagePaths.Names.Equals(u.Id, spec.Id)))
                    throw new IOException("已安装同名插件，原文件已保留。");
                var unit = new ModUnit(spec, package, true);
                foreach (string module in Directory.GetFiles(package, "*.dll"))
                    if (File.Exists(Path.Combine(LauncherPaths.RuntimeDir, Path.GetFileName(module))))
                        throw new InvalidDataException("请移除包内重复的运行库 " + Path.GetFileName(module));
                var name = AssemblyName.GetAssemblyName(unit.Entry);
                if (name.ProcessorArchitecture == ProcessorArchitecture.X86)
                    throw new InvalidDataException("需要 64 位或 AnyCPU 插件。");
                if (File.Exists(Path.Combine(LauncherPaths.RuntimeDir, name.Name + ".dll")))
                    throw new InvalidDataException("插件与运行库重名。");
                if (spec.Native) VerifyEntry(unit);
                if (spec.SkinPack != null) SkinPack.ValidatePackage(unit);
                catalog.All.Add(unit);
                var attempt = catalog.Replan(u => u.Enabled);
                string issue = attempt.All.Single(u => u.Id == spec.Id).Problem;
                bool enable = issue == null && spec.IsEnabled(cfg.Mods);
                Directory.Move(package, dest);
                try { ModVault.SaveEnabled(cfg, spec.Id, enable); }
                catch
                {
                    Directory.Move(dest, package);
                    throw;
                }
                return "已安装 " + (spec.Name ?? spec.Id) + (enable ? "，下次启动生效。" : "，暂未启用。" + issue);
            }
            finally { if (Directory.Exists(stage)) RemoveStaging(stage); }
        }

        // Keep checks isolated. Inspection is metadata-only and the temporary
        // AppDomain releases all file handles and assembly identities at exit.
        // Legacy entry types may require the game's own Unity dependencies.
        private static void VerifyEntry(ModUnit unit)
        {
            var domain = AppDomain.CreateDomain("Ame.PluginInspection", null, new AppDomainSetup {
                ApplicationBase = LauncherPaths.DistRoot
            });
            try
            {
                var reader = (EntryReader)domain.CreateInstanceFromAndUnwrap(
                    typeof(EntryReader).Assembly.Location, typeof(EntryReader).FullName);
                reader.Verify(unit.Entry, unit.Spec.EntryType, LauncherPaths.RuntimeDir);
            }
            finally { AppDomain.Unload(domain); }
        }

        private sealed class EntryReader : MarshalByRefObject
        {
            public EntryReader() { }
            public void Verify(string file, string typeName, string runtime)
            {
                var api = Assembly.ReflectionOnlyLoadFrom(Path.Combine(runtime, "Ame.Api.dll"));
                var assembly = Assembly.ReflectionOnlyLoadFrom(file);
                var type = assembly.GetType(typeName, throwOnError: false);
                if (type == null || type.IsAbstract || type.ContainsGenericParameters || !type.IsVisible ||
                    type.GetConstructor(Type.EmptyTypes) == null ||
                    !type.GetInterfaces().Any(i => i.Assembly == api && i.FullName == "Ame.Api.IPlugin"))
                    throw new InvalidDataException("请检查 entryType、Ame.Api.IPlugin 接口和公开的无参构造函数。");
            }
        }

        internal static void RemoveStaging(string folder)
        {
            PackagePaths.Plain(folder);
            foreach (string file in Directory.GetFiles(folder)) File.Delete(file);
            foreach (string sub in Directory.GetDirectories(folder)) RemoveStaging(sub);
            Directory.Delete(folder, false);
        }

        private string Reserve(string relative)
        {
            string safe = PackagePaths.Relative(relative);
            if (names.Count >= MaxFiles || !names.Add(safe)) throw new InvalidDataException("插件包含重复名称或文件过多。");
            return PackagePaths.Under(stage, safe);
        }

        private void CopyFile(string dest, Stream input, long length)
        {
            if (length < 0 || length > MaxBytes - bytes) throw new InvalidDataException("插件解压后不能超过 2 GiB。");
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            using var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            int n;
            while ((n = input.Read(buffer, 0, buffer.Length)) != 0)
            {
                if (n > length) throw new InvalidDataException("文件长度与清单不符。");
                output.Write(buffer, 0, n);
                length -= n;
                bytes += n;
            }
            if (length != 0) throw new InvalidDataException("插件文件不完整。");
        }

        private void CopyFolder(string source, string prefix)
        {
            foreach (string item in Directory.EnumerateFileSystemEntries(source))
            {
                PackagePaths.Plain(item);
                string relative = prefix + Path.GetFileName(item);
                string dest = Reserve(relative);
                if (Directory.Exists(item))
                {
                    Directory.CreateDirectory(dest);
                    CopyFolder(item, relative + "/");
                }
                else
                {
                    using var input = File.OpenRead(item);
                    CopyFile(dest, input, input.Length);
                }
            }
        }

        private void Extract(string path)
        {
            if (new FileInfo(path).Length > MaxBytes) throw new InvalidDataException("插件包过大。");
            using var zip = ZipFile.OpenRead(path);
            if (zip.Entries.Count > MaxFiles) throw new InvalidDataException("插件文件过多。");
            foreach (var item in zip.Entries)
            {
                int type = (item.ExternalAttributes >> 16) & 0xf000;
                if ((type != 0 && type != 0x8000 && type != 0x4000) ||
                    (item.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("插件不支持链接或特殊文件。");
                string rel = item.FullName.Replace('\\', '/');
                if (rel.EndsWith("/", StringComparison.Ordinal))
                {
                    if (item.Length != 0) throw new InvalidDataException("插件目录格式错误。");
                    Directory.CreateDirectory(Reserve(rel.Substring(0, rel.Length - 1)));
                    continue;
                }
                string dest = Reserve(rel);
                using var input = item.Open();
                CopyFile(dest, input, item.Length);
            }
        }
    }
}
