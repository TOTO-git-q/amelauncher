using System;
using System.Collections.Generic;
using HarmonyLib;
using Monitor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AmeHud
{
    /// <summary>
    /// Hides the circular outer bezel (Monitor_Mask / Mask) when visuals.disableMask is true
    /// and cleanly restores all hidden GameObjects when disabled or unloaded.
    /// </summary>
    internal static class MaskVisibilityController
    {
        private static bool _disableMask;
        private static readonly List<GameObject> SuppressedMasks = new List<GameObject>();

        internal static void Install(Harmony harmony, bool disableMask)
        {
            _disableMask = disableMask;
            var commonInit = AccessTools.Method(typeof(CommonMonitor), "Initialize");
            if (commonInit != null)
                harmony.Patch(commonInit, postfix: new HarmonyMethod(typeof(MaskVisibilityController), nameof(AfterCommonMonitorInit)));

            Sync();
        }

        internal static void SetDisableMask(bool disableMask)
        {
            if (_disableMask == disableMask) return;
            _disableMask = disableMask;
            Sync();
        }

        internal static void Sync()
        {
            if (_disableMask)
                HideAllMasks();
            else
                RestoreAllMasks();
        }

        internal static void Shutdown()
        {
            _disableMask = false;
            RestoreAllMasks();
        }

        private static void AfterCommonMonitorInit(CommonMonitor __instance)
        {
            if (!_disableMask || __instance == null) return;
            var child = __instance.transform.Find("BG/Monitor_Mask");
            if (child != null) Suppress(child.gameObject);
        }

        private static void HideAllMasks()
        {
            try
            {
                var rootMask = GameObject.Find("Mask");
                if (rootMask != null) Suppress(rootMask);

                var bgMask = GameObject.Find("BG/Monitor_Mask");
                if (bgMask != null) Suppress(bgMask);

                var bg = GameObject.Find("BG");
                if (bg != null)
                {
                    var child = bg.transform.Find("Monitor_Mask");
                    if (child != null) Suppress(child.gameObject);
                }

                var monitors = Object.FindObjectsOfType<CommonMonitor>();
                for (int i = 0; i < monitors.Length; i++)
                {
                    var m = monitors[i];
                    if (m == null) continue;
                    var child = m.transform.Find("BG/Monitor_Mask");
                    if (child != null) Suppress(child.gameObject);
                }
            }
            catch { }
        }

        private static void Suppress(GameObject target)
        {
            if (target == null) return;
            if (!SuppressedMasks.Contains(target))
                SuppressedMasks.Add(target);
            if (target.activeSelf)
                target.SetActive(false);
        }

        private static void RestoreAllMasks()
        {
            for (int i = SuppressedMasks.Count - 1; i >= 0; i--)
            {
                var target = SuppressedMasks[i];
                if (target != null)
                {
                    try { target.SetActive(true); }
                    catch { }
                }
            }
            SuppressedMasks.Clear();
        }
    }
}
