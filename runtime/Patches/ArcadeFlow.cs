using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using DB;
using HarmonyLib;
using Mai2.Mai2Cue;
using MAI2.Util;
using Manager;
using Manager.UserDatas;
using Monitor;
using Monitor.TicketSelect;
using Process;
using UnityEngine;
using TicketData = Manager.MaiStudio.TicketData;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// Single-player arcade flow conveniences:
    /// InfiniteTime + InfiniteFreedomTime, UnlockAll (songs/collections/partners/charas),
    /// InifTicket, UtageRatingUnlock, QuickRetry (NoWait), FastTrackSkip, and F6 Aime card cycle.
    /// </summary>
    internal static class ArcadeFlow
    {
        private static Action<TimerController> _updateFreedomCounter;
        private static Action<TimerController> _countingDelayTime;
        private static MethodInfo _trackSkipPlayAnim;
        [PerSide] private static double _quickRetryTime;
        [PerSide] private static double _trackSkipTime;
        private static int _activeCardIndex;

        internal static void Install(Harmony h)
        {
            var gp = AmeRuntimeConfig.Current.Gameplay;

            // 1. Timers + Freedom Time
            try
            {
                h.Patch(AccessTools.Method(typeof(GameManager), nameof(GameManager.GetFreedomStartTime)),
                    postfix: new HarmonyMethod(typeof(ArcadeFlow), nameof(FreedomStartTimePostfix)));
                h.Patch(AccessTools.PropertyGetter(typeof(GameManager), nameof(GameManager.IsFreedomTimerPause)),
                    postfix: new HarmonyMethod(typeof(ArcadeFlow), nameof(FreedomTimerPausePostfix)));

                if (gp.InfiniteTime)
                {
                    var ufm = AccessTools.Method(typeof(TimerController), "UpdateFreedomModeCounter");
                    if (ufm != null) _updateFreedomCounter = AccessTools.MethodDelegate<Action<TimerController>>(ufm);
                    var cdm = AccessTools.Method(typeof(TimerController), "CountingDelayTime");
                    if (cdm != null) _countingDelayTime = AccessTools.MethodDelegate<Action<TimerController>>(cdm);

                    h.Patch(AccessTools.PropertyGetter(typeof(TimerController), nameof(TimerController.IsInfinity)),
                        prefix: new HarmonyMethod(typeof(ArcadeFlow), nameof(IsInfinityPrefix)));
                    h.Patch(AccessTools.Method(typeof(TimerController), nameof(TimerController.UpdateTimer), new[] { typeof(float), typeof(int) }),
                        prefix: new HarmonyMethod(typeof(ArcadeFlow), nameof(UpdateTimerPrefix)));
                }
            }
            catch (Exception ex) { AmeLog.Warn("[ArcadeFlow] Timer patch error", ex); }

            // 2. UnlockAll
            if (gp.UnlockAll)
            {
                try
                {
                    h.Patch(AccessTools.PropertyGetter(typeof(MAI2System.Config), "IsAllOpen"),
                        prefix: new HarmonyMethod(typeof(ArcadeFlow), nameof(ReturnTrue)));
                    foreach (string kind in new[] { "Frame", "Icon", "Plate", "Title", "Partner" })
                    {
                        var m = AccessTools.Method(typeof(CollectionProcess), "Create" + kind + "Data");
                        if (m != null)
                            h.Patch(m,
                                prefix: new HarmonyMethod(typeof(ArcadeFlow), nameof(CollectionPrefix)),
                                finalizer: new HarmonyMethod(typeof(ArcadeFlow), nameof(CollectionFinalizer)));
                    }
                    h.Patch(AccessTools.Method(typeof(UserData), "CheckDisableCollection"),
                        prefix: new HarmonyMethod(typeof(ArcadeFlow), nameof(EquippedCollectionPrefix)),
                        finalizer: new HarmonyMethod(typeof(ArcadeFlow), nameof(CollectionFinalizer)));
                }
                catch (Exception ex) { AmeLog.Warn("[ArcadeFlow] UnlockAll error", ex); }
            }

            // 3. InifTicket
            if (gp.InifTicket)
            {
                try
                {
                    h.Patch(AccessTools.Method(typeof(TicketManager), nameof(TicketManager.GetTicketData), new[] { typeof(int) }),
                        prefix: new HarmonyMethod(typeof(ArcadeFlow), nameof(GetInifTicketPrefix)));
                    h.Patch(AccessTools.Method(typeof(TicketSelectMonitor), nameof(TicketSelectMonitor.SetMiniSelector)),
                        prefix: new HarmonyMethod(typeof(ArcadeFlow), nameof(EnableAllTicketsPrefix)));
                }
                catch (Exception ex) { AmeLog.Warn("[ArcadeFlow] InifTicket error", ex); }
            }

            // 4. UtageRatingUnlock
            if (gp.UtageRatingUnlock)
            {
                try
                {
                    foreach (string name in new[] { "CanSinglePlayerOpenUtage", "CanDoublePlayersOpenUtage" })
                    {
                        var m = AccessTools.Method(typeof(GameManager), name);
                        if (m != null)
                            h.Patch(m, transpiler: new HarmonyMethod(typeof(ArcadeFlow), nameof(UtageThresholdTranspiler)));
                    }
                }
                catch (Exception ex) { AmeLog.Warn("[ArcadeFlow] UtageRatingUnlock error", ex); }
            }

            // 5. QuickRetry
            if (gp.QuickRetry)
            {
                try
                {
                    h.Patch(AccessTools.Method(typeof(Monitor.QuickRetry), "IsQuickRetryEnable"),
                        postfix: new HarmonyMethod(typeof(ArcadeFlow), nameof(QuickRetryEnablePostfix)));
                    h.Patch(AccessTools.Method(typeof(Monitor.QuickRetry), nameof(Monitor.QuickRetry.Execute)),
                        prefix: new HarmonyMethod(typeof(ArcadeFlow), nameof(QuickRetryExecutePrefix)));
                }
                catch (Exception ex) { AmeLog.Warn("[ArcadeFlow] QuickRetry error", ex); }
            }

            // 6. FastTrackSkip
            if (gp.FastTrackSkip)
            {
                try
                {
                    _trackSkipPlayAnim = AccessTools.Method(typeof(TrackSkip), "PlayAnim");
                    h.Patch(AccessTools.Method(typeof(TrackSkip), "Execute"),
                        prefix: new HarmonyMethod(typeof(ArcadeFlow), nameof(FastTrackSkipPrefix)));
                }
                catch (Exception ex) { AmeLog.Warn("[ArcadeFlow] FastTrackSkip error", ex); }
            }

            InitActiveCardIndex();
            AmeLog.Info("ArcadeFlow installed.");
        }

        private static void InitActiveCardIndex()
        {
            var aime = AmeRuntimeConfig.Current.Aime;
            if (aime?.Cards == null || aime.Cards.Length == 0) return;
            for (int i = 0; i < aime.Cards.Length; i++)
            {
                if (string.Equals(aime.Cards[i]?.Name, aime.ActiveCard, StringComparison.OrdinalIgnoreCase))
                {
                    _activeCardIndex = i;
                    return;
                }
            }
        }

        internal static string ActiveCardLabel
        {
            get
            {
                var aime = AmeRuntimeConfig.Current.Aime;
                if (!string.IsNullOrWhiteSpace(aime?.ActiveCard)) return aime.ActiveCard;
                var cards = aime?.Cards;
                if (cards == null || cards.Length == 0) return "CARD";
                return cards[_activeCardIndex % cards.Length]?.Name ?? "CARD";
            }
        }

        [DllImport("ame_kernel.dll", CharSet = CharSet.Unicode)]
        private static extern void AmeAllsSetActiveCard(string accessCode20);

        [DllImport("ame_kernel.dll")]
        private static extern void AmeAllsTriggerScan();

        internal static void PollHotkeys()
        {
            // On the login screen F6 holds the active card to the reader, as Enter does (SinMod's habit).
            if (!Input.GetKeyDown(KeyCode.F6)) return;
            if (AtLogin) SwipeActiveCard();
            else NextCard();
        }

        private static bool AtLogin => ModHost.AmePluginHost.Lifecycle?.CurrentPhase == SinMod.Api.GamePhase.Entry;

        // Elsewhere a tap would wait in the reader and log somebody in at the next credit.
        internal static void SwipeAtLogin() { if (AtLogin) SwipeActiveCard(); }

        internal static void NextCard()
        {
            var cards = AmeRuntimeConfig.Current.Aime?.Cards;
            if (cards == null || cards.Length < 2) return;
            _activeCardIndex = (_activeCardIndex + 1) % cards.Length;
            var next = cards[_activeCardIndex];
            if (next == null || string.IsNullOrWhiteSpace(next.AccessCode)) return;
            AmeRuntimeConfig.Current.Aime.ActiveCard = next.Name;
            try { AmeAllsSetActiveCard(next.AccessCode); } catch { }
            AmeLog.Info($"[Aime] Switched active card -> {next.Name}");
            // The launcher shows the scores of the card in use, so it has to know.
            System.Threading.Tasks.Task.Run(() => AmeRuntimeConfig.PatchSection("aime", new Dictionary<string, string> { ["activeCard"] = next.Name }));
        }

        /// <summary>The launcher changed the wallet: the next tap is the card it chose.</summary>
        internal static void TakeWallet()
        {
            InitActiveCardIndex();
            string code = AmeRuntimeConfig.ActiveCode;
            if (code.Length == 0) return;
            try
            {
                AmeAllsSetActiveCard(code);
                AmeLog.Info($"[Aime] wallet changed in the launcher, active card -> {ActiveCardLabel}");
            }
            catch (Exception ex) { AmeLog.Warn("[Aime] wallet change not passed on", ex); }
        }

        private static void SwipeActiveCard()
        {
            var aime = AmeRuntimeConfig.Current.Aime;
            var cards = aime?.Cards;
            var card = cards?.FirstOrDefault(c => c != null && c.Name == aime.ActiveCard && !string.IsNullOrWhiteSpace(c.AccessCode))
                       ?? cards?.FirstOrDefault(c => c != null && !string.IsNullOrWhiteSpace(c.AccessCode));
            if (card == null) { AmeLog.Info("[Aime] F6: no card with a 20-digit access code in ame.json"); return; }
            try
            {
                AmeAllsSetActiveCard(card.AccessCode);
                AmeAllsTriggerScan();
                AmeLog.Info($"[Aime] F6 card tap -> {card.Name}");
            }
            catch (Exception ex) { AmeLog.Warn("[Aime] F6 card tap failed", ex); }
        }

        private static bool ReturnTrue(ref bool __result) { __result = true; return false; }

        private static void FreedomStartTimePostfix(ref long __result)
        {
            int sec = AmeRuntimeConfig.Current.Gameplay.FreedomTimeSeconds;
            if (sec > 0) __result = sec * 1000L;
        }

        private static void FreedomTimerPausePostfix(ref bool __result)
        {
            if (AmeRuntimeConfig.Current.Gameplay.InfiniteFreedomTime && GameManager.IsFreedomMode)
                __result = true;
        }

        private static bool IsInfinityPrefix(ref bool __result)
        {
            __result = AmeRuntimeConfig.Current.Gameplay.InfiniteTime;
            return false;
        }

        private static bool UpdateTimerPrefix(
            float gameMsecAdd, int monitorId, TimerController __instance,
            ref bool ____isTimeCounting, ref bool ____isFastSkip, ref float ____timerAcceleration,
            ref int ____countDownSecond, ref float ____timeCounter, ref bool ____isLongSkip,
            bool ____isFreedomSync, ref bool ____isTimeUp, int ____delayCount, ref bool ____isCompleted)
        {
            if (GameManager.IsFreedomMode && GameManager.IsFreedomCountDown && !GameManager.IsFreedomTimerPause)
                _updateFreedomCounter?.Invoke(__instance);
            if (!____isTimeCounting) return false;
            ____timerAcceleration = ____isFastSkip ? (____countDownSecond < 10 ? 12.5f : 50f) : 0f;
            if (!GameManager.IsEventMode || ____isFastSkip)
                ____timeCounter += gameMsecAdd * ____timerAcceleration;
            ____isFastSkip = false;
            if (____isLongSkip) { ____isLongSkip = false; ____countDownSecond -= 30; ____timeCounter = 0f; }
            if (____timeCounter >= 1000f && !____isFreedomSync) { ____timeCounter = 0f; ____countDownSecond--; }
            if (____countDownSecond < 0)
            {
                if (____isTimeUp) { _countingDelayTime?.Invoke(__instance); return false; }
                ____countDownSecond = 0; ____isTimeUp = true;
                if (____delayCount == 0) { ____isTimeCounting = false; ____isCompleted = true; }
            }
            return false;
        }

        private sealed class InventorySwap { internal UserData User; internal PropertyInfo Prop; internal object Orig; }

        private static void EquippedCollectionPrefix(UserData __instance, CollectionGenreID type, out InventorySwap __state)
        {
            __state = null;
            if (!__instance.IsEntry) return;
            string kind; int id;
            switch (type)
            {
                case CollectionGenreID.Icon: kind = "Icon"; id = __instance.Detail.EquipIconID; break;
                case CollectionGenreID.Plate: kind = "Plate"; id = __instance.Detail.EquipPlateID; break;
                case CollectionGenreID.Frame: kind = "Frame"; id = __instance.Detail.EquipFrameID; break;
                case CollectionGenreID.Title: kind = "Title"; id = __instance.Detail.EquipTitleID; break;
                default: return;
            }
            var prop = AccessTools.Property(typeof(UserData), kind + "List");
            var orig = (List<UserItem>)prop.GetValue(__instance, null);
            if (orig.Exists(item => item.itemId == id)) return;
            var view = new List<UserItem>(orig) { new UserItem(id) { stock = 1, isValid = true } };
            __state = new InventorySwap { User = __instance, Prop = prop, Orig = orig };
            prop.SetValue(__instance, view, null);
        }

        private static void CollectionPrefix(MethodBase __originalMethod, int monitorId, out InventorySwap __state)
        {
            __state = null;
            string kind = __originalMethod.Name.Substring("Create".Length);
            kind = kind.Substring(0, kind.Length - "Data".Length);
            var user = Singleton<UserDataManager>.Instance.GetUserData(monitorId);
            var prop = AccessTools.Property(typeof(UserData), kind + "List");
            var catalog = AccessTools.Method(typeof(DataManager), "Get" + kind + "s");
            if (prop == null || catalog == null || !user.IsEntry) return;
            var orig = (List<UserItem>)prop.GetValue(user, null);
            var view = new List<UserItem>(orig);
            var ids = new HashSet<int>(orig.Where(i => i.stock > 0).Select(i => i.itemId));
            foreach (object pair in (System.Collections.IEnumerable)catalog.Invoke(Singleton<DataManager>.Instance, null))
            {
                int id = (int)pair.GetType().GetProperty("Key").GetValue(pair, null);
                if (ids.Add(id)) view.Add(new UserItem(id) { stock = 1, isValid = true });
            }
            __state = new InventorySwap { User = user, Prop = prop, Orig = orig };
            prop.SetValue(user, view, null);
        }

        private static void CollectionFinalizer(InventorySwap __state)
        {
            if (__state != null) __state.Prop.SetValue(__state.User, __state.Orig, null);
        }

        private static bool GetInifTicketPrefix(int playerId, ref List<TicketSelectData> __result)
        {
            var list = new List<TicketSelectData>();
            foreach (TicketData td in Singleton<DataManager>.Instance.GetTickets().Select(t => t.Value).OrderBy(x => x.priority))
            {
                int id = td.GetID();
                var ev = Singleton<EventManager>.Instance.GetEventData(td.ticketEvent.id);
                list.Add(new TicketSelectData
                {
                    ticketID = id,
                    creditNum = td.isMoney ? 0 : td.creditNum,
                    ticketName = td.detail,
                    ticketFileName = "Common/Sprites/Ticket/" + td.filename,
                    ticketFileName_S = "Common/Sprites/Ticket/" + td.filename + "_S",
                    maxTiceketNum = 99,
                    ticketNum = 99,
                    areaPercent = td.areaPercent,
                    charaMagnification = td.charaMagnification,
                    ticketKind = (TicketKind)td.ticketKind.id,
                    expirationUnixTime = ev != null ? ev.EndUnixTime : 0
                });
            }
            __result = list;
            return false;
        }

        private static bool EnableAllTicketsPrefix(List<bool> ____ticketSelectEnable)
        {
            if (____ticketSelectEnable != null)
                for (int i = 0; i < ____ticketSelectEnable.Count; i++) ____ticketSelectEnable[i] = true;
            return true;
        }

        private static IEnumerable<CodeInstruction> UtageThresholdTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var code in instructions)
            {
                if (code.LoadsConstant(10000)) { code.opcode = OpCodes.Ldc_I4_0; code.operand = null; }
                yield return code;
            }
        }

        private static void QuickRetryEnablePostfix(ref bool __result)
        {
            if (!GameManager.IsUtage) __result = true;
        }

        private static bool QuickRetryExecutePrefix(int ____monitorIndex, ref bool ____execQuickRetry)
        {
            if (GameManager.IsUtage) return true;
            if (!____execQuickRetry)
            {
                var gs = Singleton<GamePlayManager>.Instance.GetGameScore(____monitorIndex, -1);
                if (gs != null && gs.UserOption.TrackSkip != OptionTrackskipID.Off
                    && InputManager.GetButtonPush(____monitorIndex, InputManager.ButtonSetting.Button03)
                    && InputManager.GetButtonPush(____monitorIndex, InputManager.ButtonSetting.Button04)
                    && InputManager.GetButtonPush(____monitorIndex, InputManager.ButtonSetting.Button05)
                    && InputManager.GetButtonPush(____monitorIndex, InputManager.ButtonSetting.Button06)
                    && Singleton<GamePlayManager>.Instance.GetGameScore(____monitorIndex).GetTheoryAchivement() != 0m
                    && !Singleton<GamePlayManager>.Instance.GetGameScore(____monitorIndex).IsAllJudged())
                {
                    _quickRetryTime += GameManager.GetGameMSecAddD();
                    if (_quickRetryTime > AmeRuntimeConfig.Current.Gameplay.QuickRetryWaitMs)
                    {
                        _quickRetryTime = 0;
                        SoundManager.PlayGameSE(Cue.SE_SYS_COUNT, ____monitorIndex, 1f);
                        Singleton<GamePlayManager>.Instance.SetQuickRetryFrag(true);
                        ____execQuickRetry = true;
                    }
                }
                else _quickRetryTime = 0;
            }
            return false;
        }

        private static bool FastTrackSkipPrefix(ref bool ____execTrackSkip, int ____monitorIndex, TrackSkip __instance)
        {
            if (!____execTrackSkip)
            {
                var gs = Singleton<GamePlayManager>.Instance.GetGameScore(____monitorIndex, -1);
                if (gs != null && gs.UserOption.TrackSkip != OptionTrackskipID.Off
                    && InputManager.GetButtonPush(____monitorIndex, InputManager.ButtonSetting.Button02)
                    && InputManager.GetButtonPush(____monitorIndex, InputManager.ButtonSetting.Button03)
                    && InputManager.GetButtonPush(____monitorIndex, InputManager.ButtonSetting.Button06)
                    && InputManager.GetButtonPush(____monitorIndex, InputManager.ButtonSetting.Button07)
                    && Singleton<GamePlayManager>.Instance.GetGameScore(____monitorIndex).GetTheoryAchivement() != 0m
                    && !Singleton<GamePlayManager>.Instance.GetGameScore(____monitorIndex).IsAllJudged())
                {
                    _trackSkipTime += GameManager.GetGameMSecAddD();
                    if (_trackSkipTime > 300.0)
                    {
                        _trackSkipTime = 0;
                        SoundManager.PlayGameSE(Cue.SE_SYS_COUNT, ____monitorIndex, 1f);
                        Singleton<GamePlayManager>.Instance.SetTrackSkipFlag(____monitorIndex);
                        ____execTrackSkip = true;
                        _trackSkipPlayAnim?.Invoke(__instance, Array.Empty<object>());
                    }
                }
                else _trackSkipTime = 0;
            }
            return false;
        }
    }
}
