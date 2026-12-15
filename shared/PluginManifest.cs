using System;
using System.Collections.Generic;
using System.Linq;

#if AME_DESKTOP
namespace Ame.Packages
#else
namespace AmeRuntime.ModHost
#endif
{
    // The launcher and both adapters compile exactly this manifest and resolver.
    public sealed class AmePluginManifest
    {
        [JsonKey("schemaVersion")] public int Schema { get; set; } = 1;
        [JsonKey("kind")] public string Kind { get; set; } = "plugin";
        [JsonKey("contract")] public string Contract { get; set; } = "SinMod.Api";
        [JsonKey("apiVersion")] public string ApiVersion { get; set; }
        [JsonKey("id")] public string Id { get; set; }
        [JsonKey("name")] public string Name { get; set; }
        [JsonKey("version")] public string Version { get; set; }
        [JsonKey("description")] public string Description { get; set; }
        [JsonKey("entryDll")] public string EntryDll { get; set; }
        [JsonKey("entryType")] public string EntryType { get; set; }
        [JsonKey("loadOrder")] public int LoadOrder { get; set; } = 100;
        [JsonKey("hotToggle")] public bool HotToggle { get; set; }
        [JsonKey("requires")] public string[] Requires { get; set; }
        [JsonKey("conflicts")] public string[] Conflicts { get; set; }
        [JsonKey("settingsSection")] public string SettingsSection { get; set; }
        [JsonKey("settings")] public AmePluginSettingManifest[] Settings { get; set; }
        [JsonKey("dataPaths")] public string[] DataPaths { get; set; }
        [JsonKey("skinPack")] public string SkinPack { get; set; }

        [JsonKey("theme")] public string ThemeFile { get; set; }

        internal bool Native => Contract == "Ame.Api";
        internal bool CanToggle => HotToggle && string.IsNullOrEmpty(SkinPack) && string.IsNullOrEmpty(ThemeFile);
        internal bool IsEnabled(Dictionary<string, Dictionary<string, string>> config)
        {
            foreach (string key in new[] { Id, SettingsSection })
                if (key != null && config != null && config.TryGetValue(key, out var section) &&
                    section != null && section.TryGetValue("enable", out string v)) return On(v);
            var setting = Settings.FirstOrDefault(s => s.Key.Equals("enable", StringComparison.OrdinalIgnoreCase));
            return setting == null || On(setting.Default);
        }
        private static bool On(string s) => s == "1" || string.Equals(s, "true", StringComparison.OrdinalIgnoreCase);
    }

    public sealed class AmePluginSettingManifest
    {
        [JsonKey("key")] public string Key { get; set; }
        [JsonKey("type")] public string Type { get; set; }
        [JsonKey("default")] public string Default { get; set; }
        [JsonKey("defaultLabel")] public string DefaultLabel { get; set; }
    }
}
