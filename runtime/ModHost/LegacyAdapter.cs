using System;
using HarmonyLib;
using SinMod.Api;
using SinMod.Api.Feeds;
using SinMod.Api.Input;
using SinMod.Api.Mounts;
using UnityEngine;
using Host = AmeRuntime.ModHost.AmePluginHost;

namespace AmeRuntime.ModHost
{
    // The only component that hands legacy plugins a SinMod context.
    // Never expose a shared registrar without tracking the returned lease.
    internal sealed class LegacyAdapter : IPluginContext, IGameLifecycle, IFocusStack,
        IActionRegistry, IJudgeFeed, IInputFeed, IAssetOverride, IPartnerSlot, IOverlayMenu, INativeOptions
    {
        private readonly PluginScope _scope;
        public string PluginId => _scope.Id;
        public string PluginDirectory => _scope.Unit.Folder;
        public string DataDirectory => _scope.DataDirectory;
        public string GamePackageDirectory { get; }
        public Harmony Harmony { get; }
        public IPluginLogger Log { get; }
        public ISettingsStore Settings => _scope.Settings;
        public IGameLifecycle Lifecycle => this;
        public IFocusStack Focus => this;
        public IActionRegistry Actions => this;
        public IJudgeFeed Judge => this;
        public IInputFeed Input => this;
        public IPlayState PlayState => Host.PlayState;
        public IDeviceState Device => Host.DeviceState;
        public INativeOptions NativeOptions => this;
        public IOverlayMenu OverlayMenu => this;
        public IAssetOverride Assets => this;
        public IPartnerSlot PartnerSlots => this;

        internal LegacyAdapter(PluginScope scope)
        {
            _scope = scope;
            GamePackageDirectory = scope.MountedRoot;
            Harmony = new Harmony("amelauncher.mod." + PluginId);
            _scope.Own(new CallbackDisposable(Harmony.UnpatchSelf));
            Log = new AmePluginLogger(PluginId);
        }

        public IDisposable RegisterUpdate(Action callback, UpdatePhase phase = UpdatePhase.Update) =>
            _scope.OnFrame(callback, phase == UpdatePhase.OnGui ? Ame.Api.Frame.Gui :
                                    phase == UpdatePhase.LateUpdate ? Ame.Api.Frame.LateUpdate : Ame.Api.Frame.Update);
        public GamePhase CurrentPhase => Host.Lifecycle.CurrentPhase;
        public bool IsInGameplay => Host.Lifecycle.IsInGameplay;
        public IDisposable OnProcessAdded(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnProcessAdded(_scope.Guard(h)));
        public IDisposable OnPhaseChanged(Action<GamePhase, GamePhase> h) => _scope.Track(Host.Lifecycle.OnPhaseChanged(_scope.Guard(h)));
        public IDisposable OnAttractEntered(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnAttractEntered(_scope.Guard(h)));
        public IDisposable OnAttractUpdated(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnAttractUpdated(_scope.Guard(h)));
        public IDisposable OnAttractExited(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnAttractExited(_scope.Guard(h)));
        public IDisposable OnEntryStarted(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnEntryStarted(_scope.Guard(h)));
        public IDisposable OnMusicSelectEntered(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnMusicSelectEntered(_scope.Guard(h)));
        public IDisposable OnMusicSelectUpdated(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnMusicSelectUpdated(_scope.Guard(h)));
        public IDisposable OnMusicSelectNext(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnMusicSelectNext(_scope.Guard(h)));
        public IDisposable OnMusicSelectGameStarting(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnMusicSelectGameStarting(_scope.Guard(h)));
        public IDisposable OnMusicSelectExited(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnMusicSelectExited(_scope.Guard(h)));
        public IDisposable OnGameStarted(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnGameStarted(_scope.Guard(h)));
        public IDisposable OnGameUpdated(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnGameUpdated(_scope.Guard(h)));
        public IDisposable OnGameReleased(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnGameReleased(_scope.Guard(h)));
        public IDisposable OnResultEntered(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnResultEntered(_scope.Guard(h)));
        public IDisposable OnResultMonitorInitialized(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnResultMonitorInitialized(_scope.Guard(h)));
        public IDisposable OnResultExited(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnResultExited(_scope.Guard(h)));
        public IDisposable OnLogoutUploading(Action<ProcessEvent> h) => _scope.Track(Host.Lifecycle.OnLogoutUploading(_scope.Guard(h)));

        public bool IsCaptured(int player) => Host.FocusStack.IsCaptured(player);
        public bool AnyCaptured => Host.FocusStack.AnyCaptured;
        public IFocusLease Acquire(FocusRequest request) => _scope.Track(Host.FocusStack.Acquire(request));
        public IDisposable RegisterHandler(string id, Action<ActionInvocation> handler) =>
            _scope.Track(Host.Actions.RegisterHandler(id, _scope.Guard(handler)));
        public bool TryInvoke(string id, int player = 0) => Host.Actions.TryInvoke(id, player);
        public IDisposable SubscribeJudged(Action<JudgedNoteSnapshot> handler) =>
            _scope.Track(Host.JudgeFeed.SubscribeJudged(_scope.Guard(handler)));
        public IDisposable SubscribeEnded(Action<EndedNoteSnapshot> handler) =>
            _scope.Track(Host.JudgeFeed.SubscribeEnded(_scope.Guard(handler)));
        public IDisposable SubscribeTrackEnded(Action handler) =>
            _scope.Track(Host.JudgeFeed.SubscribeTrackEnded(_scope.Guard(handler)));
        public IDisposable SubscribeEdge(Action<InputEdgeSnapshot> handler) =>
            _scope.Track(Host.InputFeed.SubscribeEdge(_scope.Guard(handler)));
        public bool IsButtonHeld(int player, int button) => _scope.ButtonHeld(player, button);
        public ulong GetTouchMask(int player) => _scope.TouchMask(player);
        public IDisposable RegisterTexture(AssetSlot slot, int priority, Func<AssetRequest, Texture2D> resolve) =>
            _scope.Track(Host.AssetOverrides.RegisterTexture(slot, priority, _scope.Protect(resolve)));
        public IDisposable RegisterSprite(AssetSlot slot, int priority, Func<AssetRequest, Sprite> resolve) =>
            _scope.Track(Host.AssetOverrides.RegisterSprite(slot, priority, _scope.Protect(resolve)));
        public IDisposable RegisterRenderer(int priority, Func<PartnerSlotContext, IPartnerInstance> attach) =>
            _scope.Track(Host.PartnerSlots.RegisterRenderer(priority, _scope.Protect(attach)));
        public IDisposable RegisterLayoutOverride(PartnerSlotKind slot, int priority, Func<PartnerSlotLayoutRequest, PartnerSlotLayout> provider) =>
            _scope.Track(Host.PartnerSlots.RegisterLayoutOverride(slot, priority, _scope.Protect(provider)));
        public IPartnerSlotHostHandle PublishSlot(PartnerSlotContext context, Action<bool> changed = null) =>
            _scope.Track(Host.PartnerSlots.PublishSlot(context, changed == null ? null : _scope.Guard(changed)));
        public IDisposable RegisterEntry(OverlayMenuEntrySpec spec) => _scope.Track(Host.OverlayMenu.RegisterEntry(spec));
        public IDisposable AddCategory(string key, string title) => _scope.Track(Host.NativeOptions.AddCategory(key, title));
        public IDisposable RegisterOption(string category, NativeOptionSpec spec) =>
            _scope.Track(Host.NativeOptions.RegisterOption(category, spec));
        public IDisposable LockNativeOption(string category, string name, Func<bool> when, string reason) =>
            _scope.Track(Host.NativeOptions.LockNativeOption(category, name, when, reason));
    }
}
