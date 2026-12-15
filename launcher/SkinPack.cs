using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Ame.Packages;

namespace AmeLauncher
{
    // A replacement has a single, verified read source. A null source hides a
    // file proven to have been added by a previous installation.
    internal sealed class AssetChange
    {
        internal readonly string Target, Source, Hash;
        internal AssetChange(string target, string source, string hash)
        {
            Target = target;
            Source = source;
            Hash = hash;
        }
    }

    internal sealed class SkinPack
    {
        [JsonKey("schemaVersion")] public int Schema { get; set; }
        [JsonKey("mode")] public string Mode { get; set; }
        [JsonKey("entries")] public Item[] Entries { get; set; }

        internal sealed class Item
        {
            [JsonKey("op")] public string Operation { get; set; }
            [JsonKey("target")] public string Target { get; set; }
            [JsonKey("source")] public string Source { get; set; }
            [JsonKey("stockSha256")] public string Stock { get; set; }
            // Only exact, explicitly supported previous editions may be upgraded.
            // The output is always the same fully verified replacement.
            [JsonKey("previousSha256")] public string[] Previous { get; set; }
            [JsonKey("patchedSha256")] public string Patched { get; set; }
        }

        internal static bool ValidHash(string value) => value?.Length == 64 && value.All(Uri.IsHexDigit);
        internal static string Sha(string path)
        {
            using var file = File.OpenRead(path);
            using var sha = SHA256.Create();
            return Hex(sha.ComputeHash(file));
        }
        internal static string Hex(byte[] data) => BitConverter.ToString(data).Replace("-", "");

        internal static string TargetPath(string target)
        {
            string path = PackagePaths.Relative(target);
            if (PackagePaths.Names.Equals(path, @"Sinmai_Data\resources.assets")) return path;
            string[] parts = path.Split('\\');
            if (parts.Length >= 4 && PackagePaths.Names.Equals(parts[0], "Sinmai_Data") &&
                PackagePaths.Names.Equals(parts[1], "StreamingAssets") && parts[2].Length == 4 &&
                parts[2][0] == 'A' && parts[2].Skip(1).All(c => c >= '0' && c <= '9') &&
                (path.EndsWith(".ab", StringComparison.OrdinalIgnoreCase) ||
                 path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))) return path;
            throw new InvalidDataException("皮肤目标仅支持游戏资源、曲包 XML 和 AB 文件。");
        }

        internal static void ValidatePackage(ModUnit unit) => Resolve(unit, null);

        // Include pre-applied targets in conflict detection, but never copy
        // them back to the cartridge. New imports always need their own payload.
        internal static List<AssetChange> Resolve(ModUnit unit, string pkg, Action<string> note = null)
        {
            string manifest = PackagePaths.Under(unit.Folder, unit.Spec.SkinPack);
            var pack = PackagePaths.Read<SkinPack>(manifest);
            if (pack.Schema != 1 || pack.Mode != "full" || pack.Entries == null ||
                pack.Entries.Length == 0 || pack.Entries.Length > 2048)
                throw new InvalidDataException("皮肤清单格式不受支持。");
            var targets = new HashSet<string>(PackagePaths.Names);
            var changes = new List<AssetChange>();
            foreach (var item in pack.Entries)
            {
                if (item?.Operation != "replace" || !ValidHash(item.Stock) || !ValidHash(item.Patched))
                    throw new InvalidDataException("皮肤条目缺少校验信息。");
                if (item.Previous != null && (item.Previous.Length > 8 ||
                    !item.Previous.All(ValidHash) ||
                    item.Previous.Distinct(PackagePaths.Names).Count() != item.Previous.Length ||
                    item.Previous.Contains(item.Stock, PackagePaths.Names) ||
                    item.Previous.Contains(item.Patched, PackagePaths.Names)))
                    throw new InvalidDataException("皮肤旧版校验信息无效。");
                string rel = TargetPath(item.Target);
                if (!targets.Add(rel)) throw new InvalidDataException("皮肤内有重复目标 " + rel);
                string source = PackagePaths.Under(unit.Folder, item.Source);
                if (pkg != null)
                {
                    bool legacy = !unit.Spec.Native && PackagePaths.Names.Equals(unit.Id, "ngo-style") && !File.Exists(source);
                    string current = PackagePaths.Under(pkg, rel);
                    string actual = Sha(current);
                    if (PackagePaths.Names.Equals(actual, item.Patched))
                    {
                        if (legacy) LegacySkin.Remember(current, actual, note);
                        changes.Add(new AssetChange(rel, current, actual));
                        continue;
                    }
                    if (!PackagePaths.Names.Equals(actual, item.Stock) &&
                        item.Previous?.Contains(actual, PackagePaths.Names) != true)
                        throw new InvalidDataException("原版资源版本不匹配 " + rel);
                    if (legacy) source = LegacySkin.CachedPayload(item.Patched.ToUpperInvariant());
                }
                if (!File.Exists(source) || !PackagePaths.Names.Equals(Sha(source), item.Patched))
                    throw new InvalidDataException("皮肤文件缺失或校验失败 " + item.Source);
                changes.Add(new AssetChange(rel, source, item.Patched.ToUpperInvariant()));
            }
            return changes;
        }
    }
}
