using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Manager;
using UnityEngine;

namespace AmeRuntime.Patches
{
    // A local guest needs neither QR scanning nor profile capture. Some laptop
    // cameras supply 1280x960 to a fixed 1280x720 texture. Use the game's own
    // no-device path, including its normal fallback buffers, for offline play.
    internal static class GuestCamera
    {
        internal static void Install(Harmony h)
        {
            var config = AmeRuntimeConfig.Current;
            bool offline = string.Equals(config.Network.Mode,"offline",StringComparison.OrdinalIgnoreCase);
            bool skipPhotos = offline || !ModHost.LegacyPlayOptions.AllowAccountPhotos;
            if (StartupLoad.Supported && skipPhotos)
                h.Patch(AccessTools.Method(typeof(Process.PhotoManager), "Initialize"),
                    prefix:new HarmonyMethod(typeof(GuestCamera),nameof(DeclinePhotos)));
            if (!skipPhotos) return;
            var enumerator = typeof(CameraManager).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public)
                .FirstOrDefault(t => t.Name.StartsWith("<CameraInitialize>",StringComparison.Ordinal));
            if (enumerator == null) { AmeLog.Warn("[Guest] camera startup method not available"); return; }
            h.Patch(AccessTools.Method(enumerator,"MoveNext"),
                transpiler:new HarmonyMethod(typeof(GuestCamera),nameof(OfflineDevices)));
            foreach (var name in new[] { "IsDummyQrCamera", "IsDummyPhotoCamera" })
                h.Patch(AccessTools.PropertyGetter(typeof(MAI2System.Config),name),
                    prefix:new HarmonyMethod(typeof(GuestCamera),nameof(UseFallback)));
        }

        // Only withdraw consent for this session. Never force it on or save it.
        private static void DeclinePhotos()
        {
            if (GameManager.IsPhotoAgree) GameManager.IsPhotoAgree = false;
        }

        private static bool UseFallback(ref bool __result) { __result = true; return false; }
        private static WebCamDevice[] NoDevices()
        {
            AmeLog.Info("[Guest] using offline camera fallback");
            return Array.Empty<WebCamDevice>();
        }

        private static IEnumerable<CodeInstruction> OfflineDevices(IEnumerable<CodeInstruction> code)
        {
            var getter = AccessTools.PropertyGetter(typeof(WebCamTexture),nameof(WebCamTexture.devices));
            var fallback = AccessTools.Method(typeof(GuestCamera),nameof(NoDevices));
            foreach (var op in code)
            {
                if (op.Calls(getter)) op.operand = fallback;
                yield return op;
            }
        }
    }
}
