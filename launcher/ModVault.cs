using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ame.Packages;

namespace AmeLauncher
{
    internal static class ModVault
    {
        internal static PluginCatalog Catalog(AmeConfig cfg) =>
            PluginCatalog.Scan(LauncherPaths.ModsDir, cfg.Mods);

        internal static string Install(string path, AmeConfig cfg) =>
            new ModInstaller(LauncherPaths.ModsDir).Install(path, cfg);

        internal static bool SetEnabled(AmeConfig cfg, string id, bool enable, bool running, out string message)
        {
            var catalog = Catalog(cfg);
            var unit = catalog.All.FirstOrDefault(u => PackagePaths.Names.Equals(u.Id, id));
            if (unit == null) { message = "插件已移除，请刷新列表。"; return false; }
            if (unit.Enabled == enable) { message = enable ? "已启用。" : "已停用。"; return true; }
            if (running && !unit.Spec.CanToggle) { message = "请在退出游戏后更改。"; return false; }
            var next = catalog.Replan(u => u == unit ? enable : u.Enabled);
            if (enable)
            {
                var wanted = next.All.Single(u => u.Id == unit.Id);
                if (!wanted.Ready) { message = wanted.Problem; return false; }
            }
            var dropped = catalog.Ordered.FirstOrDefault(u => u != unit && !next.Ordered.Any(v => v.Id == u.Id));
            if (dropped != null)
            {
                message = "请先停用依赖此插件的 " + (dropped.Spec.Name ?? dropped.Id) + "。";
                return false;
            }
            SaveEnabled(cfg, unit.Id, enable);
            message = running ? "已保存，打歌期间的更改会等到本曲结束后生效。" : (enable ? "已启用。" : "已停用。");
            return true;
        }

        internal static void SaveEnabled(AmeConfig cfg, string id, bool enable)
        {
            var changes = new Dictionary<string,string> { ["enable"] = enable ? "1" : "0" };
            string path = LauncherPaths.ConfigPath;
            if (!File.Exists(path)) ConfigStore.Save(path, cfg);
            ModPreferences.Write(path, id, changes);
            if (!cfg.Mods.TryGetValue(id, out var values) || values == null)
                cfg.Mods[id] = values = new Dictionary<string,string>(PackagePaths.Names);
            values["enable"] = changes["enable"];
        }

        // Legacy packages declare relative data roots. Only import their two
        // established locations and never merge into existing user folders.
        internal static void PrepareContent(ModUnit unit, string pkg)
        {
            if (unit.Spec.Native || Directory.Exists(PackagePaths.Under(unit.Folder, "content"))) return;
            foreach (string path in unit.Spec.DataPaths ?? Array.Empty<string>())
            {
                string rel = PackagePaths.Relative(path);
                if (!rel.StartsWith(@"LocalAssets\", StringComparison.OrdinalIgnoreCase) &&
                    !rel.StartsWith(@"SinMod\Data\", StringComparison.OrdinalIgnoreCase)) continue;
                string dest = PackagePaths.Under(LauncherPaths.AssetsDir, rel);
                if (Directory.Exists(dest)) continue;
                string source = PackagePaths.Under(pkg, rel);
                if (Directory.Exists(source)) ImportFolder(dest, temp => CopyDirectory(source, temp));
            }
            if (PackagePaths.Names.Equals(unit.Id, "ngo-style")) LegacySkin.SeparateContent(LauncherPaths.AssetsDir);
        }

        internal static void ImportFolder(string dest, Action<string> copy)
        {
            string temp = dest + ".import-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(temp);
            try
            {
                copy(temp);
                Directory.Move(temp, dest);
            }
            finally { if (Directory.Exists(temp)) ModInstaller.RemoveStaging(temp); }
        }

        internal static void CopyDirectory(string src, string dst)
        {
            PackagePaths.Plain(src);
            PackagePaths.Plain(dst);
            Directory.CreateDirectory(dst);
            foreach (string file in Directory.GetFiles(src))
            {
                PackagePaths.Plain(file);
                File.Copy(file, PackagePaths.Under(dst, Path.GetFileName(file)), false);
            }
            foreach (string sub in Directory.GetDirectories(src))
                CopyDirectory(sub, PackagePaths.Under(dst, Path.GetFileName(sub)));
        }
    }
}
