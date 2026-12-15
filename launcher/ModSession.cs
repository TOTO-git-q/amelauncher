using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Ame.Packages;

namespace AmeLauncher
{
    // One preflight per launch. Only the rejected IDs are carried across the
    // process boundary. Both sides resolve the same manifests and preferences.
    internal sealed class ModSession
    {
        internal string DataRoot { get; private set; }
        internal string Skipped { get; private set; } = "";

        internal static ModSession Prepare(string pkg, AmeConfig cfg)
        {
            var session = new ModSession();
            var catalog = ModVault.Catalog(cfg);
            var notes = new List<string>(catalog.Errors);
            var resources = new Dictionary<ModUnit,List<AssetChange>>();
            var owners = new Dictionary<string,ModUnit>(PackagePaths.Names);
            foreach (var unit in catalog.Ordered)
            {
                if (!unit.CheckDependencies()) continue;
                try
                {
                    ModVault.PrepareContent(unit, pkg);
                    if (unit.Spec.SkinPack == null) continue;
                    var entries = SkinPack.Resolve(unit, pkg, notes.Add);
                    resources.Add(unit, entries);
                    foreach (var entry in entries)
                    {
                        if (owners.TryGetValue(entry.Target, out var other))
                        {
                            unit.Reject("资源冲突 " + other.Id + " / " + entry.Target);
                            other.Reject("资源冲突 " + unit.Id + " / " + entry.Target);
                        }
                        else owners.Add(entry.Target, unit);
                    }
                }
                catch (Exception e) { unit.Reject(e.Message); }
            }
            foreach (var unit in catalog.Ordered) unit.CheckDependencies();

            var desired = new Dictionary<string,AssetChange>(PackagePaths.Names);
            if (!catalog.Ordered.Any(u => u.Ready && PackagePaths.Names.Equals(u.Id, "ngo-style")))
            {
                try
                {
                    foreach (var item in LegacySkin.Originals(pkg, notes.Add)) desired[item.Target] = item;
                }
                catch (Exception e) { notes.Add("无法验证旧皮肤备份，已保留原文件 · " + e.Message); }
            }
            foreach (var pair in resources.Where(p => p.Key.Ready))
                foreach (var item in pair.Value) desired[item.Target] = item;

            try { session.DataRoot = AssetView.Prepare(pkg, desired.Values); }
            catch (Exception e)
            {
                notes.Add("资源视图未挂载 · " + e.Message);
                foreach (var unit in resources.Keys) unit.Reject("资源挂载失败");
                foreach (var unit in catalog.Ordered) unit.CheckDependencies();
            }
            // Catalog-level disabled/conflicting dependencies are re-evaluated
            // by the host. Pin only actual preparation failures this session.
            session.Skipped = string.Join(",", catalog.Ordered.Where(u => !u.Ready).Select(u => u.Id));
            foreach (var item in catalog.All)
                notes.Add(item.Id + " · " + (item.Problem ?? (item.Enabled ? "就绪" : "停用")));
            notes.Add("view=" + (session.DataRoot == null ? "direct" : "private"));
            try
            {
                Directory.CreateDirectory(LauncherPaths.LogsDir);
                File.WriteAllLines(Path.Combine(LauncherPaths.LogsDir, "mods.log"), notes, new UTF8Encoding(false));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return session;
        }
    }
}
