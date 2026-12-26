using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DB;
using Fx;
using HarmonyLib;
using MAI2.Util;
using MAI2System;
using Main;
using Manager;
using Manager.MaiStudio;
using Manager.Operation;
using Monitor;
using Monitor.PhotoEdit;
using Process;
using UnityEngine;
using Util;
using Type = System.Type;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// Essential single-player SDEZ 1.70 stability & quality fixes:
    /// SinglePlayer (1P camera + ClipFix + HanabiFix), WarningSkip, NeverReboot + 24/7 IgnoreMaintenance,
    /// ChartDataFix, CharacterSlotFix, PhotoDateFix.
    /// </summary>
    internal static class CoreFixes
    {
        private static bool _singlePlayer;
        private static bool _loggedClip;
        private static readonly Action<Manager.MaiStudio.Notes, int> SetNotesLevel = CreateSetter(nameof(Manager.MaiStudio.Notes.level));
        private static readonly Action<Manager.MaiStudio.Notes, int> SetNotesLevelDecimal = CreateSetter(nameof(Manager.MaiStudio.Notes.levelDecimal));

        private static Action<Manager.MaiStudio.Notes, int> CreateSetter(string prop)
        {
            var s = AccessTools.PropertySetter(typeof(Manager.MaiStudio.Notes), prop);
            if (s == null) return null;
            return (n, v) => s.Invoke(n, new object[] { v });
        }

        internal static void Install(Harmony h)
        {
            var cfg = AmeRuntimeConfig.Current;
            _singlePlayer = cfg.Display.SinglePlayer && !cfg.Display.DualSide;

            if (_singlePlayer)
            {
                TryPatch(h, typeof(GameMainObject), "Start", postfix: nameof(SinglePlayerStartPostfix));
                TryPatch(h, typeof(ScreenClipSetter), "SetClipX", new[] { typeof(float), typeof(float) }, prefix: nameof(SetClipXPrefix));
                TryPatch(h, typeof(TapCEffect), nameof(TapCEffect.SetUpParticle), new[] { typeof(int) }, postfix: nameof(HanabiPostfix));
            }

            if (cfg.Gameplay.WarningSkip)
            {
                TryPatch(h, typeof(WarningProcess), nameof(WarningProcess.OnStart), prefix: nameof(SkipWarningPrefix));
            }

            // Cabinet builds keep bin, firm, Errorlog, FaceIconCapture and UploadData under Y:/SDEZ/, a drive a home PC
            // lacks (StartupProcess dies creating Y:\SDEZ\FaceIconCapture). Serve them from the game's own root instead,
            // which is AME's slot folder: the same place a non-cabinet build uses (Application.dataPath + "/../").
            foreach (PropertyInfo p in typeof(MAI2System.Path).GetProperties(BindingFlags.Public | BindingFlags.Static))
                if (p.PropertyType == typeof(string) && p.GetGetMethod() != null)
                    TryPatch(h, typeof(MAI2System.Path), p.GetGetMethod().Name, Type.EmptyTypes, postfix: nameof(HomeRootPostfix));

            // A fresh backup (first boot, or a broken record) is reset by BackupGameSettingRecord.Clear() to the factory
            // defaults of a networked cabinet: in-store group ON, this machine NOT the group's standard machine. Startup
            // then waits at "基準機から設定を取得" for a standard machine on the LAN, which a single AME cabinet never has.
            // AME is one cabinet, so its factory default is "standard machine" (Test menu: 基準機設定). Only the reset
            // value changes: a choice made later in the Test menu is saved and loaded as usual.
            TryPatch(h, typeof(BackupGameSettingRecord), nameof(BackupGameSettingRecord.Clear), Type.EmptyTypes, postfix: nameof(StandardMachineDefaultPostfix));

            // The game quits itself from GameMainObject.Update on four flags; leave the reason in the log.
            TryPatch(h, typeof(Application), nameof(Application.Quit), Type.EmptyTypes, prefix: nameof(QuitPrefix));
            // The game's own crash log goes to Y:/SDEZ/Errorlog/ (cabinet build), which a home PC does not have.
            TryPatch(h, typeof(GameMain), "ExceptionHandler", new[] { typeof(Exception) }, prefix: nameof(GameExceptionPrefix));

            // Never auto-reboot + 24/7 never-close
            TryPatch(h, typeof(OperationManager), "IsAutoRebootNeeded", prefix: nameof(ReturnFalse));
            TryPatch(h, typeof(OperationManager), "IsSegaBootNeeded", prefix: nameof(ReturnFalse));
            TryPatch(h, typeof(OperationManager), "IsRebootNeeded", prefix: nameof(ReturnFalse));

            foreach (string m in new[] { nameof(MaintenanceTimer.IsUnderServerMaintenance), nameof(MaintenanceTimer.IsAutoRebootNeeded), nameof(MaintenanceTimer.IsShowRemainingMinutes), nameof(MaintenanceTimer.IsClosed) })
                TryPatch(h, typeof(MaintenanceTimer), m, prefix: nameof(ReturnFalse));
            TryPatch(h, typeof(MaintenanceTimer), nameof(MaintenanceTimer.IsCoinAcceptable), prefix: nameof(ReturnTrue));
            foreach (string m in new[] { nameof(MaintenanceTimer.GetServerMaintenanceSec), nameof(MaintenanceTimer.GetAutoRebootSec) })
                TryPatch(h, typeof(MaintenanceTimer), m, prefix: nameof(ReturnDaySec));
            TryPatch(h, typeof(MaintenanceTimer), nameof(MaintenanceTimer.GetRemainingMinutes), prefix: nameof(ReturnDayMin));
            TryPatch(h, typeof(MaintenanceTimer), "get_RemainingMinutes", prefix: nameof(ReturnDayMin));

            foreach (string m in new[] { nameof(ClosingTimer.IsClosed), nameof(ClosingTimer.IsShowRemainingMinutes) })
                TryPatch(h, typeof(ClosingTimer), m, prefix: nameof(ReturnFalse));
            TryPatch(h, typeof(ClosingTimer), nameof(ClosingTimer.IsCoinAcceptable), prefix: nameof(ReturnTrue));
            TryPatch(h, typeof(ClosingTimer), nameof(ClosingTimer.GetRemainingMinutes), prefix: nameof(ReturnDayMin));

            // CharacterSlotFix & PhotoDateFix & Notes level fallback
            TryPatch(h, typeof(CharacterSelectProces), "GetMapColorData", postfix: nameof(GetMapColorDataPostfix));
            TryPatch(h, typeof(CommonMonitor), "SetCharacterSlot", prefix: nameof(SetCharacterSlotPrefix));
            TryPatch(h, typeof(PhotoEditMonitor), "AdvancedInitialize", postfix: nameof(PhotoDatePostfix));
            TryPatch(h, typeof(Manager.MaiStudio.Notes), "Init", postfix: nameof(NotesLevelPostfix));
            TryPatchTranspiler(h, typeof(MusicSelectMonitor), "Initialize", nameof(MusicVersionIndexTranspiler));

            AmeLog.Info($"CoreFixes installed (1P={_singlePlayer}, warningSkip={cfg.Gameplay.WarningSkip})");
        }

        private static void TryPatch(Harmony h, Type t, string name, Type[] args = null, string prefix = null, string postfix = null)
        {
            try
            {
                var m = args == null ? AccessTools.Method(t, name) : AccessTools.Method(t, name, args);
                if (m == null) return;
                h.Patch(m,
                    prefix: prefix != null ? new HarmonyMethod(typeof(CoreFixes), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(CoreFixes), postfix) : null);
            }
            catch (Exception ex) { AmeLog.Warn($"[CoreFixes] Patch {t.Name}.{name}", ex); }
        }

        private static void TryPatchTranspiler(Harmony h, Type t, string name, string transpiler)
        {
            try
            {
                var m = AccessTools.Method(t, name);
                if (m != null) h.Patch(m, transpiler: new HarmonyMethod(typeof(CoreFixes), transpiler));
            }
            catch (Exception ex) { AmeLog.Warn($"[CoreFixes] Transpiler {t.Name}.{name}", ex); }
        }

        private static void SinglePlayerStartPostfix(GameMainObject __instance)
        {
            try
            {
                if (Camera.main != null)
                {
                    Vector3 p = Camera.main.gameObject.transform.position;
                    Camera.main.gameObject.transform.position = new Vector3(-540f, p.y, p.z);
                }
                var f = typeof(GameMainObject).GetField("rightMonitor", BindingFlags.Instance | BindingFlags.NonPublic);
                var right = f?.GetValue(__instance) as Transform;
                if (right != null) right.localScale = Vector3.zero;
            }
            catch (Exception ex) { AmeLog.Warn("[SinglePlayer] Start error", ex); }
        }

        private static void SetClipXPrefix(ref float minX, ref float maxX)
        {
            if (!_singlePlayer || maxX > 0.5f) return;
            minX = 0f;
            maxX = 1f;
            if (!_loggedClip)
            {
                _loggedClip = true;
                AmeLog.Info("[SinglePlayer] Widened 1P screen clip to 0..1.");
            }
        }

        private static void HanabiPostfix(FX_Mai2_Note_Color ____particleControler)
        {
            if (____particleControler == null) return;
            foreach (ParticleSystemRenderer r in ____particleControler.GetComponentsInChildren<ParticleSystemRenderer>(true))
                r.maxParticleSize = 1f;
        }

        private static bool SkipWarningPrefix(WarningProcess __instance)
        {
            var end = AccessTools.Method(typeof(WarningProcess), "EndWarning");
            if (end != null)
            {
                end.Invoke(__instance, Array.Empty<object>());
                return false;
            }
            return true;
        }

        private const string CabinetRoot = "Y:/SDEZ/";
        private static string _homeRoot;
        private static void HomeRootPostfix(ref string __result)
        {
            if (__result == null || !__result.StartsWith(CabinetRoot, StringComparison.OrdinalIgnoreCase)) return;
            if (_homeRoot == null) _homeRoot = System.IO.Path.GetDirectoryName(Application.dataPath).Replace('\\', '/') + "/";
            __result = _homeRoot + __result.Substring(CabinetRoot.Length);
        }

        private static void StandardMachineDefaultPostfix(BackupGameSettingRecord __instance)
        {
            __instance.isStandardSettingMachine = true;
            AmeLog.Info("[CoreFixes] Game setting backup reset to factory defaults; this cabinet is its group's standard machine.");
        }

        private static void GameExceptionPrefix(Exception __0) => AmeLog.Error("Game exception (GameMain.ExceptionHandler)", __0);

        private static void QuitPrefix()
        {
            int width = -1;
            try { width = Display.main.renderingWidth; } catch { }
            AmeLog.Warn($"Game is quitting: IsException={GameManager.IsException} IsGotoSystemError={GameManager.IsGotoSystemError} " +
                        $"IsGotoSystemTest={GameManager.IsGotoSystemTest} IsGotoReboot={GameManager.IsGotoReboot} " +
                        $"IsErrorMode={GameManager.IsErrorMode} renderingWidth={width}\n{Environment.StackTrace}");
        }

        private static bool ReturnFalse(ref bool __result) { __result = false; return false; }
        private static bool ReturnTrue(ref bool __result) { __result = true; return false; }
        private static bool ReturnDaySec(ref int __result) { __result = 86400; return false; }
        private static bool ReturnDayMin(ref int __result) { __result = 1440; return false; }

        private static void GetMapColorDataPostfix(ref CharacterMapColorData __result)
        {
            if (__result != null) return;
            __result = MapMaster.GetSlotData(1);
        }

        private static bool SetCharacterSlotPrefix(ref MessageCharactorInfomationData data, Dictionary<int, CharacterSlotData> ____characterSlotData)
        {
            return ____characterSlotData == null || ____characterSlotData.ContainsKey(data.MapKey);
        }

        private static void PhotoDatePostfix(string shopName, PhotoEditMonitor __instance, PhotoDetailsObject ____detailsObject)
        {
            if (__instance != null && __instance.IsActive() && ____detailsObject != null)
                ____detailsObject.SetBasicData(shopName, DateTime.Now.ToString("yyyy/MM/dd"));
        }

        private static void NotesLevelPostfix(Manager.MaiStudio.Notes __instance)
        {
            try
            {
                if (__instance == null || !__instance.isEnable || __instance.level != 0) return;
                MusicLevelID id = (MusicLevelID)__instance.musicLevelID;
                if (id <= MusicLevelID.None || id >= MusicLevelID.End) return;
                int raw = (int)id;
                int level = raw <= 7 ? raw : 7 + (raw - 7) / 2;
                bool plus = raw > 7 && (raw - 8) % 2 == 0;
                SetNotesLevel?.Invoke(__instance, level);
                if (__instance.levelDecimal == 0 && plus) SetNotesLevelDecimal?.Invoke(__instance, 7);
            }
            catch { }
        }

        private static IEnumerable<CodeInstruction> MusicVersionIndexTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo original = AccessTools.Method(typeof(DataManager), nameof(DataManager.GetMusicVersion), new[] { typeof(int) });
            MethodInfo safe = AccessTools.Method(typeof(CoreFixes), nameof(SafeMusicVersion));
            foreach (var code in instructions)
            {
                if (code.Calls(original)) { code.opcode = OpCodes.Call; code.operand = safe; }
                yield return code;
            }
        }

        private static MusicVersionData SafeMusicVersion(DataManager data, int index)
        {
            var v = data.GetMusicVersion(index);
            if (v != null) return v;
            MusicVersionData first = null;
            int pos = 0;
            foreach (var pair in data.GetMusicVersions())
            {
                if (first == null) first = pair.Value;
                if (pos++ == index) return pair.Value;
            }
            return first;
        }
    }
}
