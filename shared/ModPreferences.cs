using System;
using System.IO;
using System.Collections.Generic;
using System.Text;
using System.Threading;
#if !AME_DESKTOP
using AmeRuntime;
#endif

namespace Ame.Packages
{
    // Update the specific keys that changed. A mod saving its own options
    // must not put another mod, a display profile, or account settings back.
    internal static class ModPreferences
    {
        internal static Dictionary<string, Dictionary<string, string>> Read(string path)
        {
            var root = Document(path, out _);
            if (!root.TryGet("mods", out var mods)) return new Dictionary<string, Dictionary<string, string>>(PackagePaths.Names);
            return AmeJson.Bind<Dictionary<string, Dictionary<string, string>>>(mods)
                ?? new Dictionary<string, Dictionary<string, string>>(PackagePaths.Names);
        }

        private static JsonObject Document(string path, out bool bom)
        {
            bom = false;
            if (!File.Exists(path)) return new JsonObject();
            byte[] data = File.ReadAllBytes(path);
            bom = data.Length >= 3 && data[0] == 239 && data[1] == 187 && data[2] == 191;
            return AmeJson.Parse(new UTF8Encoding(false, true).GetString(data)) as JsonObject
                ?? throw new InvalidDataException("配置文件格式错误。");
        }

        /// <summary>
        /// The only way ame.json is written. The game and the launcher both save to it while the other runs, so a
        /// change reads the file again, touches its own keys and puts the rest back as found. A file that cannot be
        /// read is never overwritten.
        /// </summary>
        /// <returns>The document as saved.</returns>
        internal static JsonObject Update(string path, Action<JsonObject> change)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("没有配置文件路径。");
            using var gate = new Mutex(false, @"Local\AmeLauncher.ModPreferences");
            try { if (!gate.WaitOne(2500)) throw new IOException("配置文件正忙。"); }
            catch (AbandonedMutexException) { }
            try
            {
                var root = Document(path, out bool bom);
                change(root);
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                try
                {
                    File.WriteAllText(temp, AmeJson.Write(root), new UTF8Encoding(bom));
                    if (File.Exists(path)) File.Replace(temp, path, null, true);
                    else File.Move(temp, path);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
                return root;
            }
            finally { gate.ReleaseMutex(); }
        }

        internal static void Write(string path, string id, IReadOnlyDictionary<string, string> changes)
        {
            if (!PackagePaths.IsId(id) || changes == null || string.IsNullOrEmpty(path))
                throw new ArgumentException("请检查插件 ID 和配置。");
            Update(path, root =>
            {
                if (root.TryGet("mods", out var existing) && existing != null && !(existing is JsonObject))
                    throw new InvalidDataException("插件配置格式错误，未覆盖。");
                var sectionRoot = root.GetOrAddObject("mods");
                foreach (var item in sectionRoot.Items)
                    if (PackagePaths.Names.Equals(item.Key, id) && item.Value != null && !(item.Value is JsonObject))
                        throw new InvalidDataException("插件设置格式错误，原配置已保留。");
                var section = sectionRoot.GetOrAddObject(id, true);
                foreach (var item in changes)
                {
                    if (string.IsNullOrWhiteSpace(item.Key)) throw new InvalidDataException("配置项缺少名称。");
                    section.Set(item.Key, item.Value ?? "", true);
                }
            });
        }
    }
}
