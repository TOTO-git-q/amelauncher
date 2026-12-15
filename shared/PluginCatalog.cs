using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
#if !AME_DESKTOP
using AmeRuntime;
using AmeRuntime.ModHost;
#endif

namespace Ame.Packages
{
    internal static class PackagePaths
    {
        internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        internal static bool IsId(string s) => !string.IsNullOrEmpty(s) && s.Length <= 80 && Alpha(s[0]) &&
            s.All(c => Alpha(c) || c == '_' || c == '-' || c == '.') && ValidName(s);
        private static bool Alpha(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
        private static bool ValidName(string s)
        {
            if (s.Length == 0 || s.EndsWith(".") || s.EndsWith(" ") || s.Any(c => c < 32 || "<>:\"/\\|?*".IndexOf(c) >= 0)) return false;
            string name = s.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (name == "CON" || name == "PRN" || name == "NUL" || name == "AUX" || name == "CONIN$" || name == "CONOUT$") return false;
            return !(name.Length == 4 && (name.StartsWith("COM") || name.StartsWith("LPT")) && "0123456789¹²³".IndexOf(name[3]) >= 0);
        }

        internal static string Relative(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Length > 500) throw new InvalidDataException("插件路径为空或过长。");
            string[] parts = path.Replace('\\', '/').Split('/');
            if (parts.Length > 40 || !parts.All(ValidName)) throw new InvalidDataException("插件路径无效，请检查目录和文件名。");
            return string.Join(Path.DirectorySeparatorChar.ToString(), parts);
        }

        internal static void Plain(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("不支持链接文件或目录。");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        internal static string Under(string root, string path)
        {
            Plain(root);
            foreach (string part in Relative(path).Split(Path.DirectorySeparatorChar))
            {
                root = Path.Combine(root, part);
                Plain(root);
            }
            return root;
        }
        internal static T Read<T>(string file) where T : new()
        {
            if (new FileInfo(file).Length > 1024 * 1024) throw new InvalidDataException("插件清单过大。");
            var node = AmeJson.Parse(File.ReadAllText(file, new UTF8Encoding(false, true)));
            if (!(node is JsonObject)) throw new InvalidDataException("清单应为一个对象。");
            return AmeJson.Bind<T>(node);
        }
    }

    internal sealed class ModUnit
    {
        internal readonly AmePluginManifest Spec;
        internal readonly string Folder;
        internal readonly List<ModUnit> Dependencies = new List<ModUnit>();
        internal readonly bool Enabled;
        internal string Problem { get; private set; }
        internal bool Ready => Enabled && Problem == null;
        internal string Id => Spec.Id;
        internal string Entry => PackagePaths.Under(Folder, Spec.EntryDll);
        internal void Reject(string why) { if (Problem == null) Problem = why; }
        internal bool CheckDependencies()
        {
            var failed = Dependencies.FirstOrDefault(d => !d.Ready);
            if (failed != null) Reject("依赖不可用 " + failed.Id);
            return Ready;
        }
        internal ModUnit(AmePluginManifest spec, string folder, bool enabled) { Spec = spec; Folder = folder; Enabled = enabled; }
    }

    internal sealed class PluginCatalog
    {
        internal readonly List<ModUnit> All = new List<ModUnit>();
        internal readonly List<ModUnit> Ordered = new List<ModUnit>();
        internal readonly List<string> Errors = new List<string>();

        internal static AmePluginManifest Inspect(string dir)
        {
            var m = PackagePaths.Read<AmePluginManifest>(PackagePaths.Under(dir, "plugin.json"));
            if (!PackagePaths.IsId(m.Id) || m.Kind != "plugin" || m.Schema < 1 || m.Schema > 2)
                throw new InvalidDataException("插件 ID 或清单格式不受支持。");
            if (!m.Native && m.Contract != "SinMod.Api") throw new InvalidDataException("未知插件接口。");
            if (!Version.TryParse(m.ApiVersion, out var v) || v.Major != 1 || v.Minor > (m.Native ? 0 : 1))
                throw new InvalidDataException("插件需要其他版本的 " + m.Contract + " 接口。");
            if (string.IsNullOrWhiteSpace(m.EntryType) || string.IsNullOrEmpty(m.EntryDll) ||
                !m.EntryDll.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || m.EntryDll != Path.GetFileName(m.EntryDll) ||
                !File.Exists(PackagePaths.Under(dir, m.EntryDll))) throw new InvalidDataException("缺少有效的插件入口。");
            if (m.Native && !Version.TryParse(m.Version, out _)) throw new InvalidDataException("请填写形如 1.0.0 的版本号。");
            if (m.SkinPack != null && !File.Exists(PackagePaths.Under(dir, m.SkinPack)))
                throw new InvalidDataException("皮肤清单不存在。");
            m.Settings = m.Settings ?? Array.Empty<AmePluginSettingManifest>();
            var keys = new HashSet<string>(PackagePaths.Names);
            foreach (var setting in m.Settings)
                if (string.IsNullOrWhiteSpace(setting?.Key) || !keys.Add(setting.Key))
                    throw new InvalidDataException("设置项缺少名称或有重名。");
            foreach (string path in m.DataPaths ?? Array.Empty<string>()) PackagePaths.Relative(path);
            foreach (string dep in (m.Requires ?? Array.Empty<string>()).Concat(m.Conflicts ?? Array.Empty<string>()))
                SplitRequirement(dep, out _);
            return m;
        }
        // "id" or "id@>=1.2.0". A minimum version must match numerically.
        private static string SplitRequirement(string text, out Version minimum)
        {
            minimum = null;
            var parts = (text ?? "").Split(new[] { "@>=" }, StringSplitOptions.None);
            if (!PackagePaths.IsId(parts[0]) || parts.Length > 2 || (parts.Length == 2 && !Version.TryParse(parts[1], out minimum)))
                throw new InvalidDataException("依赖项应写为插件 ID 或 ID@>=版本。");
            return parts[0];
        }

        internal static PluginCatalog Scan(string modsDir, Dictionary<string, Dictionary<string, string>> settings)
        {
            var plan = new PluginCatalog();
            if (!Directory.Exists(modsDir)) return plan;
            string[] folders;
            try
            {
                PackagePaths.Plain(modsDir);
                folders = Directory.GetDirectories(modsDir);
            }
            catch (Exception e)
            {
                plan.Errors.Add("无法读取插件目录 · " + e.Message);
                return plan;
            }
            foreach (string dir in folders.OrderBy(x => x, StringComparer.Ordinal))
            {
                if (Path.GetFileName(dir).StartsWith(".", StringComparison.Ordinal)) continue;
                try
                {
                    if (!File.Exists(PackagePaths.Under(dir, "plugin.json"))) continue;
                    var m = Inspect(dir);
                    plan.All.Add(new ModUnit(m, dir, m.IsEnabled(settings)));
                }
                catch (Exception e) { plan.Errors.Add(Path.GetFileName(dir) + " · " + e.Message); }
            }
            plan.Resolve();
            return plan;
        }

        // Re-evaluate only the manifests known at launch. Newly copied DLLs
        // and changes to a package's assets require a fresh session.
        internal PluginCatalog Replan(Func<ModUnit, bool> requested, ISet<string> unavailable = null)
        {
            var next = new PluginCatalog();
            foreach (var original in All)
            {
                var unit = new ModUnit(original.Spec, original.Folder, requested(original));
                if (unavailable?.Contains(unit.Id) == true) unit.Reject("本次启动中不可用");
                next.All.Add(unit);
            }
            next.Resolve();
            return next;
        }

        private void Resolve()
        {
            All.Sort((a, b) =>
            {
                int n = a.Spec.LoadOrder.CompareTo(b.Spec.LoadOrder);
                return n == 0 ? string.CompareOrdinal(a.Id, b.Id) : n;
            });
            var providers = new Dictionary<string, ModUnit>(PackagePaths.Names);
            foreach (var unit in All)
            {
                if (providers.TryGetValue(unit.Id, out var existing))
                {
                    existing.Reject("插件 ID 重复");
                    unit.Reject("插件 ID 重复");
                }
                else providers.Add(unit.Id, unit);
            }
            ModUnit Find(string text)
            {
                string key = SplitRequirement(text, out var minimum);
                if (!providers.TryGetValue(key, out var other) || !other.Enabled) return null;
                if (minimum != null && (!Version.TryParse(other.Spec.Version, out var version) ||
                    Normalize(version) < Normalize(minimum))) return null;
                return other;
            }
            foreach (var unit in All.Where(u => u.Ready))
                foreach (string requirement in unit.Spec.Requires ?? Array.Empty<string>())
                {
                    var needed = Find(requirement);
                    if (needed == null) unit.Reject("缺少已启用的依赖 " + requirement);
                    else unit.Dependencies.Add(needed);
                }
            var remaining = new List<ModUnit>(All.Where(u => u.Ready));
            var resolved = new HashSet<ModUnit>();
            while (remaining.Count > 0)
            {
                int i = remaining.FindIndex(u => u.Dependencies.All(d => !d.Ready || resolved.Contains(d)));
                if (i < 0)
                {
                    foreach (var blocked in remaining) blocked.Reject("循环依赖或依赖了循环中的插件");
                    break;
                }
                var next = remaining[i];
                remaining.RemoveAt(i);
                if (next.CheckDependencies())
                {
                    Ordered.Add(next);
                    resolved.Add(next);
                }
            }

            // A broken package must not suppress an unrelated healthy one.
            // A conflicting pair is an error for both. Never select a winner
            // based on directory enumeration or silently turn a plugin off.
            var candidates = new HashSet<ModUnit>(Ordered);
            foreach (var unit in Ordered)
                foreach (string conflict in unit.Spec.Conflicts ?? Array.Empty<string>())
                {
                    var other = Find(conflict);
                    if (other == null || !candidates.Contains(other)) continue;
                    unit.Reject("与 " + other.Id + " 冲突");
                    other.Reject("与 " + unit.Id + " 冲突");
                }
            Ordered.RemoveAll(u => !u.CheckDependencies());
        }

        private static Version Normalize(Version v) =>
            new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
    }
}
