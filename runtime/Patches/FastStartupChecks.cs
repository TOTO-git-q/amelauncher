using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Process;
using UnityEngine;
using Type = System.Type;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// Skips redundant SEGA cabinet hardware/COM/router-ping/duplicate-HTTP/multi-cabinet-LAN self-tests
    /// during PowerOnProcess and StartupProcess while preserving 100% of AssetBundle loading, DataManager
    /// XML workers, physical serial Touch/LED ports when configured, and online OperationManager login.
    /// </summary>
    internal static class FastStartupChecks
    {
        private static FieldInfo _powerStateField;
        private static FieldInfo _powerWaitField;
        private static FieldInfo _startupStateField;
        private static readonly Dictionary<string, object> PowerStates = new Dictionary<string, object>(StringComparer.Ordinal);
        private static readonly Dictionary<object, string> PowerNames = new Dictionary<object, string>();
        private static readonly Dictionary<string, object> StartupStates = new Dictionary<string, object>(StringComparer.Ordinal);
        private static readonly Dictionary<object, string> StartupNames = new Dictionary<object, string>();

        private static bool _powerInitializedOperation;
        private static bool _skippedDuplicateOpInit;

        internal static void Install(Harmony h)
        {
            if (!StartupLoad.Supported || Environment.GetEnvironmentVariable("AME_FULL_SELFTEST") == "1")
                return;

            _powerStateField = AccessTools.Field(typeof(PowerOnProcess), "_state");
            _powerWaitField = AccessTools.Field(typeof(PowerOnProcess), "_waitTime");
            _startupStateField = AccessTools.Field(typeof(StartupProcess), "_state");
            if (_powerStateField == null || !_powerStateField.FieldType.IsEnum ||
                _startupStateField == null || !_startupStateField.FieldType.IsEnum)
                return;

            BuildEnumMaps(_powerStateField.FieldType, PowerStates, PowerNames);
            BuildEnumMaps(_startupStateField.FieldType, StartupStates, StartupNames);

            var pulse = AmeRuntimeConfig.Current?.Pulse;
            bool dummyTouch = string.IsNullOrWhiteSpace(pulse?.SerialTouchPort);
            bool dummyLed = string.IsNullOrWhiteSpace(pulse?.SerialLedPort);

            // When no physical serial COM touch/LED board is configured (AME_PULSE handles Maimoller/HID/Keyboard),
            // report dummy flags so WaitTouchPanel & WaitLed skip multi-second serial probing in 1 frame while still
            // running MechaManager.LedIf.Reset() and CameraManager/QrCamera initialization cleanly.
            if (dummyTouch)
            {
                var getter = AccessTools.PropertyGetter(typeof(MAI2System.Config), "IsDummyTouchPanel");
                if (getter != null)
                    h.Patch(getter, prefix: new HarmonyMethod(typeof(FastStartupChecks), nameof(ReturnTrue)));
            }
            if (dummyLed)
            {
                var getter = AccessTools.PropertyGetter(typeof(MAI2System.Config), "IsDummyLed");
                if (getter != null)
                    h.Patch(getter, prefix: new HarmonyMethod(typeof(FastStartupChecks), nameof(ReturnTrue)));
            }

            foreach (var proc in new[] { typeof(PowerOnProcess), typeof(StartupProcess) })
            {
                var onStart = AccessTools.Method(proc, "OnStart");
                if (onStart != null)
                    h.Patch(onStart, postfix: new HarmonyMethod(typeof(FastStartupChecks), nameof(HideCheckMonitors)));
            }

            var powerUpdate = AccessTools.Method(typeof(PowerOnProcess), "OnUpdate");
            if (powerUpdate != null)
                h.Patch(powerUpdate, prefix: new HarmonyMethod(typeof(FastStartupChecks), nameof(PowerOnUpdatePrefix)));

            var startupUpdate = AccessTools.Method(typeof(StartupProcess), "OnUpdate");
            if (startupUpdate != null)
                h.Patch(startupUpdate, prefix: new HarmonyMethod(typeof(FastStartupChecks), nameof(StartupUpdatePrefix)));

            // PowerOnProcess already runs OperationManager.Initialize(false) in parallel with the 21s AssetBundle load.
            // StartupProcess.OnStart calls OperationManager.Initialize(false) a second time (~6.1s duplicate 11-API roundtrip).
            // Skip only that redundant boot re-init once PowerOnProcess already completed a successful download.
            var opInit = AccessTools.Method(typeof(OperationManager), nameof(OperationManager.Initialize), new[] { typeof(bool) });
            if (opInit != null)
                h.Patch(opInit, prefix: new HarmonyMethod(typeof(FastStartupChecks), nameof(OperationInitializePrefix)));

            AmeLog.Info($"[Startup] fast self-check bypass armed (dummyTouch={dummyTouch}, dummyLed={dummyLed})");
        }

        private static bool ReturnTrue(ref bool __result)
        {
            __result = true;
            return false;
        }

        private static void BuildEnumMaps(Type enumType, Dictionary<string, object> byName, Dictionary<object, string> byVal)
        {
            byName.Clear();
            byVal.Clear();
            foreach (string name in Enum.GetNames(enumType))
            {
                object val = Enum.Parse(enumType, name);
                byName[name] = val;
                if (!byVal.ContainsKey(val))
                    byVal[val] = name;
            }
        }

        private static void HideCheckMonitors(object __instance)
        {
            // Keep NgoStyle's Windose 20 boot screen unaffected; hide only the green SEGA arcade diagnostic text monitors.
            try
            {
                var monitors = AccessTools.Field(__instance.GetType(), "_monitors")?.GetValue(__instance) as Array;
                if (monitors == null) return;
                foreach (var m in monitors)
                    if (m is Component c && c != null)
                        c.gameObject.SetActive(false);
            }
            catch { }
        }

        private static bool OperationInitializePrefix()
        {
            try
            {
                var op = Singleton<OperationManager>.Instance;
                if (!_powerInitializedOperation)
                {
                    _powerInitializedOperation = true;
                    return true;
                }
                bool offline = string.Equals(AmeRuntimeConfig.Current?.Network?.Mode, "offline", StringComparison.OrdinalIgnoreCase);
                if (!_skippedDuplicateOpInit && (offline || (op != null && op.WasDownloadSuccessOnce)))
                {
                    _skippedDuplicateOpInit = true;
                    AmeLog.Info("[Startup] skipped duplicate OperationManager.Initialize in StartupProcess");
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static void PowerOnUpdatePrefix(PowerOnProcess __instance)
        {
            if (__instance == null) return;
            _powerWaitField?.SetValue(__instance, 0f);
            object raw = _powerStateField.GetValue(__instance);
            if (raw == null || !PowerNames.TryGetValue(raw, out string state)) return;

            if (state == "WaitAime")
            {
                if (PowerStates.TryGetValue("AimeReady", out object next))
                    _powerStateField.SetValue(__instance, next);
            }
            else if (state == "WaitNetWork")
            {
                // Preserve OperationManager.StartTest() when online if PowerOn's background download hasn't finished yet,
                // while skipping the slow multi-hop router/ICMP PowerOnTestInfo loop.
                var op = Singleton<OperationManager>.Instance;
                bool offline = string.Equals(AmeRuntimeConfig.Current?.Network?.Mode, "offline", StringComparison.OrdinalIgnoreCase);
                if (!offline && op != null && !op.WasDownloadSuccessOnce)
                    op.StartTest();
                if (PowerStates.TryGetValue("NetWorkReady", out object next))
                    _powerStateField.SetValue(__instance, next);
            }
            else if (state == "WaitTitleServer")
            {
                var op = Singleton<OperationManager>.Instance;
                bool offline = string.Equals(AmeRuntimeConfig.Current?.Network?.Mode, "offline", StringComparison.OrdinalIgnoreCase);
                if (offline || (op != null && op.WasDownloadSuccessOnce))
                {
                    if (PowerStates.TryGetValue("TitleServerReady", out object next))
                        _powerStateField.SetValue(__instance, next);
                }
            }
        }

        private static void StartupUpdatePrefix(StartupProcess __instance)
        {
            if (__instance == null) return;
            object raw = _startupStateField.GetValue(__instance);
            if (raw == null || !StartupNames.TryGetValue(raw, out string state)) return;

            bool offline = string.Equals(AmeRuntimeConfig.Current?.Network?.Mode, "offline", StringComparison.OrdinalIgnoreCase);
            bool skipCam = offline || !ModHost.LegacyPlayOptions.AllowAccountPhotos;

            if (state == "WaitCam" && skipCam)
            {
                if (StartupStates.TryGetValue("WaitDataManager", out object next))
                    _startupStateField.SetValue(__instance, next);
            }
            else if (state.StartsWith("WaitLink", StringComparison.Ordinal))
            {
                // Skip multi-cabinet arcade LAN checks (DeliveryChecker, Setting, Party, Advertise); WaitDataManager already ran in full.
                if (StartupStates.TryGetValue("Ready", out object next))
                    _startupStateField.SetValue(__instance, next);
            }
        }
    }
}
