using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using DB;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Monitor;
using Process;
using SinMod.Api;
using SinMod.Api.Mounts;
using UnityEngine;
using Type = System.Type;
using ScreenAssets = AmeRuntime.Patches.ScreenAssets;

namespace AmeRuntime.ModHost
{
    /// <summary>
    /// Single-point Harmony hooks closing SinMod.Api 1.0 lifecycle, AssetOverride, and PartnerSlot mounts.
    /// Powers NgoStyle, PartnerLive2D, NgoPlates, MaimaiPet, and HidePerfectFx with zero MelonLoader.
    /// </summary>
    internal static class AmeKernelHooks
    {
        private static bool _installed;
        private static readonly Regex PlateIdRx = new Regex(@"UI_Plate_(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex PartnerIdRx = new Regex(@"(\d+)", RegexOptions.Compiled);
        // Mods, prefetching and the timing report follow one player, side A. Side B's screens are tracked on
        // their own so that nothing about them reaches those.
        private static bool SideB => Patches.DualSide.Current == 1;
        private static PageFlow Pages => SideB ? Patches.DualSide.PagesB : AmePluginHost.Lifecycle.Pages;
        private static readonly Dictionary<Type, GamePhase> Tracked = new Dictionary<Type, GamePhase>
        {
            [typeof(PowerOnProcess)] = GamePhase.Boot,
            [typeof(StartupProcess)] = GamePhase.Boot,
            [typeof(Process.ModeSelect.ModeSelectProcess)] = GamePhase.Other,
            // Track screens with their own input/display lifecycle. A map
            // worker such as UserNewItemListDLProcess can run behind them.
            [typeof(PlInformationProcess)] = GamePhase.Other,
            [typeof(Process.Information.InformationProcess)] = GamePhase.Other,
            [typeof(GetMusicProcess)] = GamePhase.Other,
            [typeof(MapResultProcess)] = GamePhase.Other,
            [typeof(PhotoEditProcess)] = GamePhase.Other,
            [typeof(UnlockMusicProcess)] = GamePhase.Other,
            [typeof(DataSaveProcess)] = GamePhase.Other,
            [typeof(GameOverProcess)] = GamePhase.Other,
            [typeof(ContinueProcess)] = GamePhase.Other,
            [typeof(PhotoShootProcess)] = GamePhase.Other,
            [typeof(TutorialSelectProces)] = GamePhase.Other,
            [typeof(AdvertiseProcess)] = GamePhase.Attract,
            [typeof(EntryProcess)] = GamePhase.Entry,
            [typeof(Process.MusicSelectInfo.MusicSelectInfoProcess)] = GamePhase.Other,
            [typeof(MusicSelectProcess)] = GamePhase.MusicSelect,
            [typeof(TrackStartProcess)] = GamePhase.TrackStart,
            [typeof(GameProcess)] = GamePhase.Game,
            [typeof(ResultProcess)] = GamePhase.Result,
            [typeof(UserDataULProcess)] = GamePhase.Logout,
            [typeof(CollectionProcess)] = GamePhase.Other
        };

        private sealed class PagePartners : IDisposable
        {
            internal readonly Dictionary<int, int> Monitors = new Dictionary<int, int>();
            internal readonly Dictionary<int, IPartnerInstance> Active = new Dictionary<int, IPartnerInstance>();
            internal void Remove(int id)
            {
                if (!Active.TryGetValue(id, out var partner)) return;
                Active.Remove(id);
                try { partner.Dispose(); } catch (Exception ex) { AmeLog.Warn("[Partners] dispose", ex); }
            }
            public void Dispose()
            {
                foreach (var id in new List<int>(Active.Keys)) Remove(id);
                Monitors.Clear();
            }
        }

        private static PagePartners ResultSlots => Pages.Newest(GamePhase.Result)?.Resource<PagePartners>();
        private static PagePartners RoomSlots
        {
            get
            {
                var page = Pages.Newest(GamePhase.Other);
                return page?.Owner is CollectionProcess ? page.Resource<PagePartners>() : null;
            }
        }

        private static AccessTools.FieldRef<ResultMonitor, Transform> _resultNaviRoot;
        private static AccessTools.FieldRef<ResultMonitor, NavigationCharacter> _resultNavi;
        private static AccessTools.FieldRef<ResultMonitor, ResultTimelineManager> _resultTimeline;
        private static AccessTools.FieldRef<PartnerRoom, Transform> _roomNaviRoot;
        private static AccessTools.FieldRef<PartnerRoom, NavigationCharacter> _roomNavi;
        private static bool _inPartnerFallback;

        internal static void Install(Harmony h)
        {
            if (_installed || h == null) return;
            _installed = true;

            try
            {
                _resultNaviRoot = AccessTools.FieldRefAccess<ResultMonitor, Transform>("_naviCharaRoot");
                _resultNavi = AccessTools.FieldRefAccess<ResultMonitor, NavigationCharacter>("_navigationCharacter");
                _resultTimeline = AccessTools.FieldRefAccess<ResultMonitor, ResultTimelineManager>("_timelineManager");
                _roomNaviRoot = AccessTools.FieldRefAccess<PartnerRoom, Transform>("_naviCharaRoot");
                _roomNavi = AccessTools.FieldRefAccess<PartnerRoom, NavigationCharacter>("_navigationCharacter");
            }
            catch (Exception ex) { AmeLog.Warn("[AmeKernelHooks] Partner field accessors partial", ex); }

            int ok = 0;
            void Post(Type t, string m, string hook) { if (PatchPost(h, t, m, hook)) ok++; }
            void Pre(Type t, string m, Type[] args, string hook) { if (PatchPre(h, t, m, args, hook)) ok++; }

            var starts = new HashSet<System.Reflection.MethodInfo>();
            var exits = new HashSet<System.Reflection.MethodInfo>();
            HarmonyMethod Hook(string method) => new HarmonyMethod(typeof(AmeKernelHooks), method);
            foreach (var type in Tracked.Keys)
            {
                // An inherited method is patched only once and filters by
                // instance. A failed OnStart rolls back only its pending page.
                try
                {
                    var enter = AccessTools.Method(type, "OnStart", Type.EmptyTypes);
                    var exit = AccessTools.Method(type, "OnRelease", Type.EmptyTypes);
                    if (enter == null || exit == null) throw new MissingMethodException(type.FullName);
                    if (exits.Add(exit))
                    {
                        h.Patch(exit, prefix: Hook(nameof(PageReleasing)), finalizer: Hook(nameof(PageReleased)));
                        ++ok;
                    }
                    if (starts.Add(enter))
                    {
                        h.Patch(enter, prefix: Hook(nameof(PageStarting)), postfix: Hook(nameof(PageReady)),
                            finalizer: Hook(nameof(PageFailed)));
                        ++ok;
                    }
                }
                catch (Exception ex) { AmeLog.Warn("[Flow] " + type.Name, ex); }
            }
            Post(typeof(ProcessManager), "AddProcess", nameof(AfterAddProcess));
            Post(typeof(AdvertiseProcess), "OnUpdate", nameof(AfterAttractUpdate));
            Post(typeof(MusicSelectProcess), "OnUpdate", nameof(AfterMusicSelectUpdate));
            Post(typeof(MusicSelectProcess), "Next", nameof(AfterMusicSelectNext));
            Post(typeof(MusicSelectProcess), "OnGameStart", nameof(AfterMusicSelectGameStart));
            Pre(typeof(GameProcess), "OnUpdate", Type.EmptyTypes, nameof(BeforeGameUpdate));
            Post(typeof(GameProcess), "OnUpdate", nameof(AfterGameUpdate));
            Post(typeof(ResultMonitor), "Initialize", nameof(AfterResultMonitorInit));
            Post(typeof(ResultMonitor), "SetStartData", nameof(AfterResultSetStartData));
            Post(typeof(PartnerRoom), "CreatePartner", nameof(AfterPartnerRoomCreate));
            Post(typeof(DataManager), nameof(DataManager.GetPartner), nameof(PostfixGetPartner));

            Pre(typeof(AssetManager), "GetPlateTexture2D", new[] { typeof(string) }, nameof(PrefixGetPlateTexture));
            Pre(typeof(AssetManager), "GetPartnerTexture2D", new[] { typeof(string) }, nameof(PrefixGetPartnerTextureByPath));
            Pre(typeof(AssetManager), "GetPartnerTexture2D", new[] { typeof(int) }, nameof(PrefixGetPartnerTextureById));
            Pre(typeof(AssetManager), "GetPartnerResultTexture2D", new[] { typeof(int) }, nameof(PrefixGetPartnerResultTexture));
            Pre(typeof(AssetManager), "GetTabTitleSprite", new[] { typeof(string) }, nameof(PrefixGetTabTitleSprite));

            AmeLog.Info($"[AmeKernelHooks] Installed {ok} SinMod.Api 1.0 lifecycle/asset/partner hooks.");
        }

        private static bool PatchPost(Harmony h, Type t, string m, string hook)
        {
            try
            {
                var mi = AccessTools.Method(t, m);
                if (mi == null) return false;
                h.Patch(mi, postfix: new HarmonyMethod(typeof(AmeKernelHooks), hook));
                return true;
            }
            catch (Exception ex) { AmeLog.Warn($"[AmeKernelHooks] Postfix {t.Name}.{m}", ex); return false; }
        }

        private static bool PatchPre(Harmony h, Type t, string m, Type[] args, string hook)
        {
            try
            {
                var mi = AccessTools.Method(t, m, args);
                if (mi == null) return false;
                h.Patch(mi, prefix: new HarmonyMethod(typeof(AmeKernelHooks), hook));
                return true;
            }
            catch (Exception ex) { AmeLog.Warn($"[AmeKernelHooks] Prefix {t.Name}.{m}", ex); return false; }
        }

        private static void AfterAddProcess(ProcessBase process)
        {
            if (process == null) return;
            var name = process.GetType().Name;
            if (SideB) { AmeLog.Info("[Flow/2P] " + name); return; }
            if (process is NextTrackProcess && Patches.PreparedCards.Enabled)
                ScreenAssets.Selection.Begin(process);
            if (process is FadeProcess || process is BlackoutFadeProcess) Patches.PlayTiming.MarkHandoff();
            AmeLog.Info("[Flow] " + name);
            AmePluginHost.Lifecycle?.NotifyProcessAdded(new ProcessEvent(process.GetType().FullName, -1, process));
        }

        private static void PageStarting(object __instance, out PageFlow.Page __state)
        {
            if (__instance is GameProcess) Patches.MemoryMaintenance.BeforePlay();
            __state = Tracked.TryGetValue(__instance.GetType(), out var kind) ? Pages.Begin(__instance, kind) : null;
        }

        private static void PageFailed(PageFlow.Page __state, Exception __exception)
        {
            if (__state != null && !__state.Ready && !__state.Closed) Pages.Release(__state.Owner);
        }

        private static void PageReady(PageFlow.Page __state, bool __runOriginal)
        {
            if (!__runOriginal || !Pages.Show(__state)) return;
            long setup = (System.Diagnostics.Stopwatch.GetTimestamp() - __state.Began) * 1000000L / System.Diagnostics.Stopwatch.Frequency;
            Patches.FrameEvents.Visit(__state.Id, (int)__state.Kind, true, setup);
            var instance = __state.Owner;
            Patches.DualSide.Report(__state.Kind);
            if (SideB) { ReadyB(__state); return; }
            AmeLog.Info($"[Visit] ready={__state.Id} page={(int)__state.Kind} active={(int)Pages.Phase} live={Pages.Live} sessionNo={Pages.Session} round={Pages.Track} setupUs={setup} screen={instance.GetType().Name}");
            var life = AmePluginHost.Lifecycle;
            var ev = new ProcessEvent(instance.GetType().Name, -1, instance);
            Patches.ChartJackets.CancelSelection();
            if (__state.Kind == GamePhase.TrackStart || __state.Kind == GamePhase.Game || __state.Kind == GamePhase.Result)
                Patches.ChartJackets.Retain(__state);
            switch (__state.Kind)
            {
                case GamePhase.Attract:
                    ScreenAssets.Selection.Release();
                    ScreenAssets.Song.Release();
                    ScreenAssets.Result.Release();
                    life.NotifyAttractEntered(ev);
                    break;
                case GamePhase.Entry:
                    ScreenAssets.Entry.Release();
                    ScreenAssets.Selection.Release();
                    ScreenAssets.Song.Release();
                    ScreenAssets.Result.Release();
                    life.NotifyEntryStarted(ev);
                    break;
                case GamePhase.MusicSelect:
                    ScreenAssets.Selection.Release();
                    ScreenAssets.Result.Release();
                    ScreenAssets.Song.Begin(instance);
                    life.NotifyMusicSelectEntered(ev);
                    ThemeService.Show(__state,(MusicSelectProcess)instance);
                    break;
                case GamePhase.Game:
                    ScreenAssets.Selection.Release();
                    ScreenAssets.TrackReady();
                    Patches.PlayTiming.Start(instance);
                    life.NotifyGameStarted(ev);
                    break;
                case GamePhase.Result:
                    ScreenAssets.Result.Release();
                    life.NotifyResultEntered(ev);
                    break;
                case GamePhase.Logout:
                    ScreenAssets.Result.Release();
                    life.NotifyLogoutUploading(ev);
                    break;
                case GamePhase.Other:
                    if (instance is PhotoEditProcess || instance is DataSaveProcess || instance is GameOverProcess)
                        ScreenAssets.Selection.Release();
                    if (instance is Process.MusicSelectInfo.MusicSelectInfoProcess) ScreenAssets.Selection.Begin(instance);
                    break;
            }
        }

        private static void ReadyB(PageFlow.Page page)
        {
            AmeLog.Info($"[Visit/2P] ready={page.Id} screen={page.Owner.GetType().Name} sessionNo={Pages.Session} round={Pages.Track}");
            if (page.Kind == GamePhase.TrackStart || page.Kind == GamePhase.Game || page.Kind == GamePhase.Result)
                Patches.ChartJackets.Retain(page);
            if (page.Kind == GamePhase.Game) Patches.PlayTiming.StartClocks();
        }

        private static void ReleasedB(PageFlow.Page page)
        {
            if (page.Kind == GamePhase.Game) Patches.PlayTiming.StopClocks();
            Pages.Release(page.Owner);
            AmeLog.Info($"[Visit/2P] retired={page.Id} active={Pages.Phase}");
        }

        private static void PageReleasing(object __instance)
        {
            if (!SideB && __instance is GameProcess) Patches.PlayTiming.Releasing(__instance);
        }

        private static void PageReleased(object __instance, Exception __exception)
        {
            var page = Pages.Find(__instance);
            if (page == null) return;
            if (SideB) { ReleasedB(page); return; }
            // Selection subscribers own layouts by process instance. Always
            // retire that instance, even if another selection is already ready.
            bool notify = page.Ready && (page.Kind==GamePhase.MusicSelect || Pages.Latest(page));
            if (page.Kind == GamePhase.Game) Patches.PlayTiming.Finish(__instance, __exception == null);
            if (page.Kind == GamePhase.MusicSelect)
            {
                ScreenAssets.Song.Stop(__instance);
                ScreenAssets.Result.Stop(__instance);
                if (Pages.Showing(__instance)) Patches.ChartJackets.CancelSelection();
            }
            if (__instance is Process.MusicSelectInfo.MusicSelectInfoProcess) ScreenAssets.Selection.Stop(__instance);
            Pages.Release(__instance);
            if (page.Ready) Patches.MemoryMaintenance.Retired(__instance,(int)page.Kind);
            Patches.FrameEvents.Visit(page.Id, (int)page.Kind, false);
            AmeLog.Info($"[Visit] retired={page.Id} page={(int)page.Kind} active={(int)Pages.Phase} live={Pages.Live} current={Pages.Current?.Id ?? 0}");
            if (!notify) return;
            var life = AmePluginHost.Lifecycle;
            var ev = new ProcessEvent(__instance.GetType().Name, -1, __instance);
            switch (page.Kind)
            {
                case GamePhase.Attract: life.NotifyAttractExited(ev); break;
                case GamePhase.MusicSelect: life.NotifyMusicSelectExited(ev); break;
                case GamePhase.Game: life.NotifyGameReleased(ev); break;
                case GamePhase.Result: life.NotifyResultExited(ev); break;
            }
        }

        private static void AfterAttractUpdate(AdvertiseProcess __instance)
        {
            if (!SideB && Pages.Showing(__instance))
                AmePluginHost.Lifecycle.NotifyAttractUpdated(new ProcessEvent(nameof(AdvertiseProcess), -1, __instance));
        }
        private static void AfterMusicSelectUpdate(MusicSelectProcess __instance)
        {
            if (SideB || !Pages.Showing(__instance)) return;
            if (Patches.MemoryMaintenance.CanPrefetch) Patches.ChartJackets.Browse(__instance);
            AmePluginHost.Lifecycle.NotifyMusicSelectUpdated(new ProcessEvent(nameof(MusicSelectProcess), -1, __instance));
        }
        private static void AfterMusicSelectNext(MusicSelectProcess __instance)
        {
            if (!SideB && Pages.Showing(__instance))
                AmePluginHost.Lifecycle.NotifyMusicSelectNext(new ProcessEvent(nameof(MusicSelectProcess), -1, __instance));
        }
        private static void AfterMusicSelectGameStart(MusicSelectProcess __instance)
        {
            if (!Pages.PrepareTrack(__instance) || SideB) return;
            Patches.ChartJackets.CancelSelection();
            AmePluginHost.Lifecycle.NotifyMusicSelectGameStarting(new ProcessEvent(nameof(MusicSelectProcess), -1, __instance));
        }
        private static void BeforeGameUpdate(out long __state) => __state = System.Diagnostics.Stopwatch.GetTimestamp();
        private static void AfterGameUpdate(GameProcess __instance, long __state)
        {
            if (SideB || !Pages.Showing(__instance)) return;
            Patches.PlayTiming.Tick(__state);
            AmePluginHost.Lifecycle.NotifyGameUpdated(new ProcessEvent(nameof(GameProcess), -1, __instance));
        }

        private static void AfterResultMonitorInit(ResultMonitor __instance, int __0)
        {
            var slots = ResultSlots;
            if (slots == null) return;
            slots.Monitors[__instance.GetInstanceID()] = __0;
            if (!SideB) AmePluginHost.Lifecycle?.NotifyResultMonitorInitialized(new ProcessEvent(nameof(ResultMonitor), __0, __instance));
        }

        private static void AfterResultSetStartData(ResultMonitor __instance, bool __5)
        {
            var hub = AmePluginHost.PartnerSlots;
            if (hub == null || !hub.HasRenderers || _resultNaviRoot == null) return;
            try
            {
                int instId = __instance.GetInstanceID();
                var slots = ResultSlots;
                if (slots == null || !slots.Monitors.TryGetValue(instId, out int monitor)) return;
                slots.Remove(instId);

                int partnerId = Singleton<UserDataManager>.Instance.GetUserData(monitor).Detail.EquipPartnerID;
                string tier = "Clear";
                try
                {
                    var gp = Singleton<GamePlayManager>.Instance;
                    if (gp != null)
                    {
                        uint ach = gp.GetAchivement(monitor);
                        bool ap = gp.GetComboType(monitor) >= PlayComboflagID.AllPerfect;
                        tier = !__5 ? "Fail" : (ap || ach >= 1000000u ? "Top" : (ach >= 970000u ? "Good" : "Clear"));
                    }
                }
                catch { }

                var layout = hub.ResolveLayout(new PartnerSlotLayoutRequest(PartnerSlotKind.Result, monitor, partnerId));
                var navi = _resultNavi != null ? _resultNavi(__instance) : null;
                var ctx = new PartnerSlotContext(
                    PartnerSlotKind.Result, monitor, partnerId, _resultNaviRoot(__instance),
                    navi != null ? navi.gameObject : null, tier, layout,
                    _resultTimeline != null ? (object)_resultTimeline(__instance) : __instance);
                var attached = hub.TryAttach(ctx);
                if (attached != null) slots.Active[instId] = attached;
            }
            catch (Exception ex) { AmeLog.Warn("[AmeKernelHooks] Result partner error", ex); }
        }

        private static void AfterPartnerRoomCreate(PartnerRoom __instance, int __0)
        {
            var hub = AmePluginHost.PartnerSlots;
            if (hub == null || !hub.HasRenderers || _roomNaviRoot == null) return;
            try
            {
                int instId = __instance.GetInstanceID();
                var slots = RoomSlots;
                if (slots == null) return;
                slots.Remove(instId);
                var monBase = __instance.GetComponentInParent<MonitorBase>();
                int monitor = monBase != null ? monBase.MonitorIndex : 0;
                var layout = hub.ResolveLayout(new PartnerSlotLayoutRequest(PartnerSlotKind.PartnerRoom, monitor, __0));
                var navi = _roomNavi != null ? _roomNavi(__instance) : null;
                var ctx = new PartnerSlotContext(
                    PartnerSlotKind.PartnerRoom, monitor, __0, _roomNaviRoot(__instance),
                    navi != null ? navi.gameObject : null, layoutOverride: layout, nativeContext: __instance);
                var attached = hub.TryAttach(ctx);
                if (attached != null) slots.Active[instId] = attached;
            }
            catch (Exception ex) { AmeLog.Warn("[AmeKernelHooks] PartnerRoom error", ex); }
        }

        private static void PostfixGetPartner(DataManager __instance, int id, ref Manager.MaiStudio.PartnerData __result)
        {
            if (__result != null || id <= 0 || id == 1 || _inPartnerFallback || __instance == null) return;
            _inPartnerFallback = true;
            try { __result = __instance.GetPartner(1); }
            finally { _inPartnerFallback = false; }
        }

        private static bool PrefixGetPlateTexture(string filename, ref Texture2D __result)
        {
            var hub = AmePluginHost.AssetOverrides;
            if (hub == null || string.IsNullOrEmpty(filename)) return true;
            int id = -1;
            var m = PlateIdRx.Match(filename);
            if (m.Success) int.TryParse(m.Groups[1].Value, out id);
            var tex = hub.ResolveTexture(new AssetRequest(AssetSlot.PlateTexture, id, filename));
            if (tex == null) return true;
            __result = tex;
            return false;
        }

        private static bool PrefixGetPartnerTextureByPath(string __0, ref Texture2D __result)
        {
            var hub = AmePluginHost.AssetOverrides;
            if (hub == null || string.IsNullOrEmpty(__0)) return true;
            int id = -1;
            var m = PartnerIdRx.Match(__0);
            if (m.Success) int.TryParse(m.Groups[1].Value, out id);
            var tex = hub.ResolveTexture(new AssetRequest(AssetSlot.PartnerTexture, id, __0));
            if (tex == null) return true;
            __result = tex;
            return false;
        }

        private static bool PrefixGetPartnerTextureById(int __0, ref Texture2D __result)
        {
            var hub = AmePluginHost.AssetOverrides;
            if (hub == null) return true;
            var tex = hub.ResolveTexture(new AssetRequest(AssetSlot.PartnerTexture, __0, ""));
            if (tex == null) return true;
            __result = tex;
            return false;
        }

        private static bool PrefixGetPartnerResultTexture(int __0, ref Texture2D __result)
        {
            var hub = AmePluginHost.AssetOverrides;
            if (hub == null) return true;
            var tex = hub.ResolveTexture(new AssetRequest(AssetSlot.PartnerResultTexture, __0, ""));
            if (tex == null) return true;
            __result = tex;
            return false;
        }

        private static bool PrefixGetTabTitleSprite(string __0, ref Sprite __result)
        {
            var hub = AmePluginHost.AssetOverrides;
            if (hub == null || string.IsNullOrEmpty(__0)) return true;
            var sp = hub.ResolveSprite(new AssetRequest(AssetSlot.TabTitleSprite, -1, __0));
            if (sp == null) return true;
            __result = sp;
            return false;
        }
    }
}
