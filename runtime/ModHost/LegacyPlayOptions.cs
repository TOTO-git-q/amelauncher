using System;
using System.IO;
using System.Reflection;
using HarmonyLib;

namespace AmeRuntime.ModHost
{
    // Read old cabinet choices without loading any plugin code or modifying
    // the user's configuration. Explicit gameplay preferences always win.
    internal static class LegacyPlayOptions
    {
        internal static bool AllowAccountPhotos
        {
            get
            {
                var config=AmeRuntimeConfig.Current;
                string mode=config.Gameplay.PhotoMode;
                if(!string.IsNullOrEmpty(mode))
                    return string.Equals(mode,"account",StringComparison.OrdinalIgnoreCase);
                foreach (var key in new[]{"ngo-style","NgoStyle"})
                    if(config.Mods.TryGetValue(key,out var settings) && settings!=null &&
                       settings.TryGetValue("GamePhoto",out var value))
                        return value=="1" || string.Equals(value,"true",StringComparison.OrdinalIgnoreCase);
                return string.IsNullOrEmpty(Boot.ModsDir) ||
                    !File.Exists(Path.Combine(Boot.ModsDir,"ngo-style","plugin.json"));
            }
        }

        internal static bool CategoryKeys
        {
            get
            {
                string mode=AmeRuntimeConfig.Current.Gameplay.CategoryInput;
                if (!string.IsNullOrEmpty(mode))
                    return string.Equals(mode,"extended",StringComparison.OrdinalIgnoreCase);
                if(string.IsNullOrEmpty(Boot.AssetsDir))return false;
                try
                {
                    var path=Ame.Packages.PackagePaths.Under(Boot.AssetsDir,@"LocalAssets\PartnerLive2D\settings.ini");
                    if(!File.Exists(path) || new FileInfo(path).Length>65536)return false;
                    foreach(var line in File.ReadLines(path))
                    {
                        int eq=line.IndexOf('=');
                        if(eq>0 && line.Substring(0,eq).Trim()=="categoryKeys")
                            return string.Equals(line.Substring(eq+1).Trim(),"true",StringComparison.OrdinalIgnoreCase);
                    }
                }
                catch(Exception e) { AmeLog.Warn("[Selection] legacy preferences unavailable",e); }
                return false;
            }
        }

        internal static bool Handles(MethodBase target,string component)
        {
            if(target==null)return false;
            var patches=Harmony.GetPatchInfo(target);
            if(patches!=null)
                foreach(var patch in patches.Transpilers)
                    if(patch.PatchMethod?.DeclaringType?.FullName=="PartnerLive2D.Unity."+component)return true;
            return false;
        }
    }
}
