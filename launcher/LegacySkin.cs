using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Ame.Packages;

namespace AmeLauncher
{
    // The pre-AME installer co-located two plugins and modified game assets.
    // This is the only code aware of its layout. Never restore files in place.
    internal static class LegacySkin
    {
        private sealed class Entry
        {
            [JsonKey("orig_sha256")] public string Original { get; set; }
            [JsonKey("written_sha256")] public string Written { get; set; }
        }

        // Old local installs can have the patched files on the cartridge
        // but no payload in the plugin. Keep a private content-addressed copy
        // so a later, stock cartridge of the same version also works.
        internal static string CachedPayload(string hash) =>
            PackagePaths.Under(LauncherPaths.AssetsDir, "data/ngo-style/skin/" + hash);

        internal static void Remember(string current, string hash, Action<string> note)
        {
            try
            {
                string dest = CachedPayload(hash);
                if (File.Exists(dest)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                string temp = Path.Combine(Path.GetDirectoryName(dest), Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    File.Copy(current, temp, false);
                    if (SkinPack.Sha(temp) != hash) throw new IOException("资源在读取时发生了变化。");
                    File.Move(temp, dest);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            catch (Exception e) { note?.Invoke("旧皮肤仍可使用，未缓存此资源 · " + e.Message); }
        }

        internal static void SeparateContent(string assets)
        {
            const string dedicated = "LocalAssets/NgoStyle";
            string dest = PackagePaths.Under(assets, dedicated);
            if (Directory.Exists(dest)) return;
            string mixed = PackagePaths.Under(assets, "LocalAssets/PartnerLive2D");
            if (!File.Exists(PackagePaths.Under(mixed, "select_layout.ini"))) return;
            ModVault.ImportFolder(dest, temp =>
            {
                foreach (string name in new[] { "boot", "ngo_ame_walk", "ngo_bg", "ngo_transi_kangel",
                    "ngo_upload", "select_sprites", "themes", "ngo_pair/sprites" })
                {
                    string dir = PackagePaths.Under(mixed, name);
                    if (Directory.Exists(dir)) ModVault.CopyDirectory(dir, PackagePaths.Under(temp, name));
                }
                foreach (string name in new[] { "ngo_open_cards.txt", "ngo_tint.txt", "pixel_font.txt",
                    "select_layout.ini", "settings.ini" })
                {
                    string file = PackagePaths.Under(mixed, name);
                    if (File.Exists(file)) File.Copy(file, Path.Combine(temp, name));
                }
            });
        }

        internal static List<AssetChange> Originals(string pkg, Action<string> note)
        {
            var result = new List<AssetChange>();
            string backup = PackagePaths.Under(pkg, "NGO_skin_backup");
            string state = PackagePaths.Under(backup, "state.json");
            if (!File.Exists(state)) return result;
            if (new FileInfo(state).Length > 4*1024*1024 ||
                !(AmeJson.Parse(File.ReadAllText(state, new UTF8Encoding(false, true))) is JsonObject obj) ||
                !obj.TryGet("format", out var format) || !(format is JsonNumber n) || n.Raw != "1" ||
                !obj.TryGet("entries", out var items) || !(items is JsonObject entries))
                throw new InvalidDataException("旧皮肤备份清单无效。");
            string files = PackagePaths.Under(backup, "files");
            var targets = new HashSet<string>(PackagePaths.Names);
            foreach (var pair in entries.Items)
            {
                if (!pair.Key.Replace('\\','/').StartsWith("Sinmai_Data/", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    string target = SkinPack.TargetPath(pair.Key);
                    if (!targets.Add(target)) throw new InvalidDataException("重复条目");
                    if (!(pair.Value is JsonObject record) || !record.TryGet("existed", out var prior) || !(prior is bool existed))
                        throw new InvalidDataException("条目缺少原版状态");
                    var row = AmeJson.Bind<Entry>(record);
                    if (!SkinPack.ValidHash(row.Written)) throw new InvalidDataException("缺少校验值");
                    string current = PackagePaths.Under(pkg, target);
                    if (!File.Exists(current)) continue;
                    string hash = SkinPack.Sha(current);
                    if (PackagePaths.Names.Equals(hash, row.Original)) continue;
                    if (!PackagePaths.Names.Equals(hash, row.Written))
                        throw new InvalidDataException("文件已发生变化");
                    if (!existed)
                    {
                        if (target.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && row.Original == null)
                            result.Add(new AssetChange(target, null, null));
                        else throw new InvalidDataException("仅允许隐藏经校验的新增 XML");
                        continue;
                    }
                    string source = PackagePaths.Under(files, target);
                    if (!SkinPack.ValidHash(row.Original) || !File.Exists(source) ||
                        !PackagePaths.Names.Equals(SkinPack.Sha(source), row.Original))
                        throw new InvalidDataException("原版备份未通过校验");
                    result.Add(new AssetChange(target, source, row.Original.ToUpperInvariant()));
                }
                catch (Exception e) { note("保留当前资源 " + pair.Key + " · " + e.Message); }
            }
            return result;
        }
    }
}
