using System;
using System.Collections.Generic;
using System.Globalization;
using MAI2.Util;
using Manager;
using SinMod.Api;
using SinMod.Api.Feeds;
using SinMod.Api.Input;
using SinMod.Api.Mounts;
using UnityEngine;
using Presentation = Ame.Api.Unity;

namespace AmeRuntime.ModHost
{
    internal sealed class CallbackDisposable : IDisposable, ITrackedRegistration
    {
        private Action _onDispose;
        public Action Released { private get; set; }
        internal CallbackDisposable(Action onDispose) => _onDispose = onDispose;
        public void Dispose()
        {
            var a = _onDispose;
            _onDispose = null;
            var release = Released;
            Released = null;
            try { a?.Invoke(); }
            finally { release?.Invoke(); }
        }
    }

    internal sealed class EventSlot<T>
    {
        private static readonly T[] Empty = Array.Empty<T>();
        private readonly List<T> _list = new List<T>();
        private T[] _snap = Empty;
        internal T[] Snapshot => _snap;

        internal IDisposable Subscribe(T handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            _list.Add(handler);
            _snap = _list.ToArray();
            return new CallbackDisposable(() =>
            {
                if (_list.Remove(handler))
                    _snap = _list.Count == 0 ? Empty : _list.ToArray();
            });
        }
    }

    internal sealed class AmeLifecycle : IGameLifecycle
    {
        internal PageFlow Pages { get; }
        internal readonly EventSlot<Action<Ame.Api.Visit,Ame.Api.VisitChange>> Visits =
            new EventSlot<Action<Ame.Api.Visit,Ame.Api.VisitChange>>();
        internal AmeLifecycle() => Pages = new PageFlow(Transition,VisitChanged);
        private void VisitChanged(PageFlow.Page page,bool ready)
        {
            if (Visits.Snapshot.Length==0) return;
            var visit=PluginScope.Describe(page);
            foreach(var notify in Visits.Snapshot)
                try { notify(visit, ready ? Ame.Api.VisitChange.Ready : Ame.Api.VisitChange.Released); }
                catch(Exception ex) { AmeLog.Warn("[Lifecycle] visit callback",ex); }
        }
        private readonly EventSlot<Action<ProcessEvent>> _processAdded = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<GamePhase, GamePhase>> _phaseChanged = new EventSlot<Action<GamePhase, GamePhase>>();
        private readonly EventSlot<Action<ProcessEvent>> _attractEntered = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _attractUpdated = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _attractExited = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _entryStarted = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _musicSelectEntered = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _musicSelectUpdated = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _musicSelectNext = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _musicSelectGameStarting = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _musicSelectExited = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _gameStarted = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _gameUpdated = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _gameReleased = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _resultEntered = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _resultMonitorInitialized = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _resultExited = new EventSlot<Action<ProcessEvent>>();
        private readonly EventSlot<Action<ProcessEvent>> _logoutUploading = new EventSlot<Action<ProcessEvent>>();

        public GamePhase CurrentPhase => Pages.Phase;
        public bool IsInGameplay => Pages.Phase == GamePhase.Game;

        private void Transition(GamePhase prev, GamePhase next)
        {
            if (next == GamePhase.Game) AmePluginHost.FocusStack?.ReleasePluginModalsForGameplay();
            var snap = _phaseChanged.Snapshot;
            for (int i = 0; i < snap.Length; i++)
                try { snap[i](prev, next); } catch (Exception ex) { AmeLog.Warn("[Lifecycle] PhaseChanged error", ex); }
        }

        private static void Emit(EventSlot<Action<ProcessEvent>> slot, ProcessEvent ev)
        {
            var snap = slot.Snapshot;
            for (int i = 0; i < snap.Length; i++)
                try { snap[i](ev); } catch (Exception ex) { AmeLog.Warn("[Lifecycle] Event error", ex); }
        }

        internal readonly EventSlot<Action<Presentation.VisualMoment,Ame.Api.Visit,object>> Visuals =
            new EventSlot<Action<Presentation.VisualMoment,Ame.Api.Visit,object>>();

        internal void Visual(Presentation.VisualMoment moment, object owner = null)
        {
            var snapshot = Visuals.Snapshot;
            if (snapshot.Length == 0) return;
            var page = Pages.Find(owner);
            // Startup is signalled even when the process has not yet entered its page.
            // Live page signals must not be sent for an overlapping or departed owner.
            if (moment >= Presentation.VisualMoment.TitleUpdate && !Pages.Showing(owner)) return;
            var visit = PluginScope.Describe(page);
            foreach (var callback in snapshot) callback(moment, visit, owner);
        }

        internal void NotifyProcessAdded(ProcessEvent ev)
        {
            Emit(_processAdded, ev);
            var owner = ev.NativeInstance;
            if (owner == null || Visuals.Snapshot.Length == 0) return;
            string name = owner.GetType().Name;
            if (name == "PowerOnProcess" || name == "StartupProcess")
                Visual(Presentation.VisualMoment.StartupProgress, owner);
            else if (name == "WarningProcess")
                Visual(Presentation.VisualMoment.StartupFinished);
            else if (name == "AdvertiseProcess" || name == "FadeProcess" || name == "EntryProcess" ||
                name == "MusicSelectProcess" || name == "TrackStartProcess" || name == "GameProcess" ||
                name == "TestModeProcess" || name.IndexOf("Error", StringComparison.Ordinal) >= 0)
                Visual(Presentation.VisualMoment.StartupObscured);
        }
        internal void NotifyAttractEntered(ProcessEvent ev) => Emit(_attractEntered, ev);
        internal void NotifyAttractUpdated(ProcessEvent ev)
        {
            Emit(_attractUpdated, ev);
            Visual(Presentation.VisualMoment.TitleUpdate, ev.NativeInstance);
        }
        internal void NotifyAttractExited(ProcessEvent ev) => Emit(_attractExited, ev);
        internal void NotifyEntryStarted(ProcessEvent ev) => Emit(_entryStarted, ev);
        internal void NotifyMusicSelectEntered(ProcessEvent ev)
        {
            Emit(_musicSelectEntered, ev);
            Visual(Presentation.VisualMoment.SelectionReady, ev.NativeInstance);
        }
        internal void NotifyMusicSelectUpdated(ProcessEvent ev)
        {
            Emit(_musicSelectUpdated, ev);
            Visual(Presentation.VisualMoment.SelectionUpdate, ev.NativeInstance);
        }
        internal void NotifyMusicSelectNext(ProcessEvent ev)
        {
            Emit(_musicSelectNext, ev);
            Visual(Presentation.VisualMoment.SelectionAdvanced, ev.NativeInstance);
        }
        internal void NotifyMusicSelectGameStarting(ProcessEvent ev)
        {
            Emit(_musicSelectGameStarting, ev);
            Visual(Presentation.VisualMoment.SelectionCommitted, ev.NativeInstance);
        }
        internal void NotifyMusicSelectExited(ProcessEvent ev) => Emit(_musicSelectExited, ev);
        internal void NotifyGameStarted(ProcessEvent ev) => Emit(_gameStarted, ev);
        internal void NotifyGameUpdated(ProcessEvent ev) => Emit(_gameUpdated, ev);
        internal void NotifyGameReleased(ProcessEvent ev) => Emit(_gameReleased, ev);
        internal void NotifyResultEntered(ProcessEvent ev) => Emit(_resultEntered, ev);
        internal void NotifyResultMonitorInitialized(ProcessEvent ev) => Emit(_resultMonitorInitialized, ev);
        internal void NotifyResultExited(ProcessEvent ev) => Emit(_resultExited, ev);
        internal void NotifyLogoutUploading(ProcessEvent ev) => Emit(_logoutUploading, ev);

        public IDisposable OnProcessAdded(Action<ProcessEvent> h) => _processAdded.Subscribe(h);
        public IDisposable OnPhaseChanged(Action<GamePhase, GamePhase> h) => _phaseChanged.Subscribe(h);
        public IDisposable OnAttractEntered(Action<ProcessEvent> h) => _attractEntered.Subscribe(h);
        public IDisposable OnAttractUpdated(Action<ProcessEvent> h) => _attractUpdated.Subscribe(h);
        public IDisposable OnAttractExited(Action<ProcessEvent> h) => _attractExited.Subscribe(h);
        public IDisposable OnEntryStarted(Action<ProcessEvent> h) => _entryStarted.Subscribe(h);
        public IDisposable OnMusicSelectEntered(Action<ProcessEvent> h) => _musicSelectEntered.Subscribe(h);
        public IDisposable OnMusicSelectUpdated(Action<ProcessEvent> h) => _musicSelectUpdated.Subscribe(h);
        public IDisposable OnMusicSelectNext(Action<ProcessEvent> h) => _musicSelectNext.Subscribe(h);
        public IDisposable OnMusicSelectGameStarting(Action<ProcessEvent> h) => _musicSelectGameStarting.Subscribe(h);
        public IDisposable OnMusicSelectExited(Action<ProcessEvent> h) => _musicSelectExited.Subscribe(h);
        public IDisposable OnGameStarted(Action<ProcessEvent> h) => _gameStarted.Subscribe(h);
        public IDisposable OnGameUpdated(Action<ProcessEvent> h) => _gameUpdated.Subscribe(h);
        public IDisposable OnGameReleased(Action<ProcessEvent> h) => _gameReleased.Subscribe(h);
        public IDisposable OnResultEntered(Action<ProcessEvent> h) => _resultEntered.Subscribe(h);
        public IDisposable OnResultMonitorInitialized(Action<ProcessEvent> h) => _resultMonitorInitialized.Subscribe(h);
        public IDisposable OnResultExited(Action<ProcessEvent> h) => _resultExited.Subscribe(h);
        public IDisposable OnLogoutUploading(Action<ProcessEvent> h) => _logoutUploading.Subscribe(h);
    }

    internal sealed class AmePluginLogger : IPluginLogger
    {
        private readonly string _tag;
        internal AmePluginLogger(string id) => _tag = $"[Mod:{id}] ";
        public void Info(string message) => AmeLog.Info(_tag + message);
        public void Warn(string message) => AmeLog.Warn(_tag + message);
        public void Error(string message, Exception exception = null) => AmeLog.Error(_tag + message, exception);
    }

    internal sealed class AmeModSettingsStore : ISettingsStore
    {
        private readonly string _modId;
        private readonly string _section;
        private readonly Dictionary<string, string> _defaults;
        private readonly Action<IReadOnlyDictionary<string, string>> _onChanged;

        public string Section => _section;

        internal AmeModSettingsStore(string modId, string section, Dictionary<string, string> defaults, Action<IReadOnlyDictionary<string, string>> onChanged)
        {
            _modId = modId;
            _section = section ?? modId;
            _defaults = defaults ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _onChanged = onChanged;
        }

        private bool TryReadConfig(string key, out string val)
        {
            val = null;
            var mods = AmeRuntimeConfig.Current.Mods;
            if (mods == null) return false;
            if (mods.TryGetValue(_modId, out var dict) && dict != null && dict.TryGetValue(key, out val) && val != null)
                return true;
            if (!string.Equals(_section, _modId, StringComparison.OrdinalIgnoreCase) &&
                mods.TryGetValue(_section, out var secDict) && secDict != null && secDict.TryGetValue(key, out val) && val != null)
                return true;
            return false;
        }

        public bool HasExplicitValue(string key) => !string.IsNullOrWhiteSpace(key) && TryReadConfig(key, out _);

        public string GetString(string key, string fallback = "")
        {
            if (string.IsNullOrWhiteSpace(key)) return fallback;
            if (TryReadConfig(key, out string v)) return v;
            return _defaults.TryGetValue(key, out string d) ? d : fallback;
        }

        public bool GetBool(string key, bool fallback = false)
        {
            string raw = GetString(key, null);
            if (raw == null) return fallback;
            string s = raw.Trim();
            if (s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
            if (s == "0" || s.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        public int GetInt(string key, int fallback = 0)
        {
            string raw = GetString(key, null);
            return raw != null && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
        }

        public float GetFloat(string key, float fallback = 0f)
        {
            string raw = GetString(key, null);
            return raw != null && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
        }

        public SettingsWriteResult TrySet(IReadOnlyDictionary<string, string> updates)
        {
            if (updates == null || updates.Count == 0) return new SettingsWriteResult(SettingsWriteStatus.Saved);
            bool ok = AmeRuntimeConfig.TryUpdateModSettings(_modId, updates);
            if (ok) _onChanged?.Invoke(updates);
            return new SettingsWriteResult(ok ? SettingsWriteStatus.Saved : SettingsWriteStatus.IoError);
        }
    }

    internal sealed class AmeFocusStack : IFocusStack
    {
        private sealed class Lease : IFocusLease, ITrackedRegistration
        {
            private readonly AmeFocusStack _stack;
            internal readonly FocusRequest Req;
            public Action Released { private get; set; }
            internal void Retire() { Active = false; Released?.Invoke(); Released = null; }
            internal bool Active = true;
            public int Player => Req.Player;
            public bool IsActive => Active;
            public bool IsTop => Active && _stack.IsTopLease(this);
            internal Lease(AmeFocusStack stack, FocusRequest req) { _stack = stack; Req = req; }
            public void Dispose() => _stack.Release(this);
        }

        private readonly List<Lease> _leases = new List<Lease>();

        public bool IsCaptured(int player) => _leases.Exists(l => l.Active && l.Req.Player == player);
        public bool AnyCaptured => _leases.Exists(l => l.Active);

        private bool IsTopLease(Lease lease)
        {
            for (int i = _leases.Count - 1; i >= 0; i--)
                if (_leases[i].Active && _leases[i].Req.Player == lease.Req.Player)
                    return ReferenceEquals(_leases[i], lease);
            return false;
        }

        public IFocusLease Acquire(FocusRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var lease = new Lease(this, request);
            _leases.Add(lease);
            _leases.Sort((a, b) => a.Req.Priority.CompareTo(b.Req.Priority));
            return lease;
        }

        private void Release(Lease lease)
        {
            if (!lease.Active) return;
            lease.Retire();
            _leases.Remove(lease);
        }

        internal void ReleasePluginModalsForGameplay()
        {
            for (int i = _leases.Count - 1; i >= 0; i--)
            {
                if (_leases[i].Req.Priority <= FocusPriority.SinModOverlay)
                {
                    var l = _leases[i];
                    l.Retire();
                    _leases.RemoveAt(i);
                    try { l.Req.OnPreempted?.Invoke(); } catch { }
                }
            }
        }
    }

    internal sealed class AmeActionRegistry : IActionRegistry
    {
        private readonly Dictionary<string, List<Action<ActionInvocation>>> _handlers =
            new Dictionary<string, List<Action<ActionInvocation>>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Presentation.ActionBindingInfo> _described =
            new List<Presentation.ActionBindingInfo>();

        public IDisposable RegisterHandler(string actionId, Action<ActionInvocation> handler) =>
            RegisterDescribed(actionId, actionId, "", handler);

        internal IDisposable RegisterDescribed(string actionId, string label, string ownerId, Action<ActionInvocation> handler)
        {
            if (string.IsNullOrWhiteSpace(actionId) || handler == null) return new CallbackDisposable(null);
            if (!_handlers.TryGetValue(actionId, out var list))
            {
                list = new List<Action<ActionInvocation>>();
                _handlers[actionId] = list;
            }
            list.Add(handler);
            var info = new Presentation.ActionBindingInfo(actionId, string.IsNullOrWhiteSpace(label) ? actionId : label, ownerId ?? "");
            _described.Add(info);
            return new CallbackDisposable(() =>
            {
                _described.Remove(info);
                if (list.Remove(handler) && list.Count == 0) _handlers.Remove(actionId);
            });
        }

        /// <summary>An action of the host itself. Plugins do not find it among the registered ones.</summary>
        internal void RegisterOwn(string actionId, Action handler) =>
            _handlers.Add(actionId, new List<Action<ActionInvocation>> { _ => handler() });

        internal bool HasHandler(string actionId) =>
            !string.IsNullOrWhiteSpace(actionId) &&
            !string.Equals(actionId, "none", StringComparison.OrdinalIgnoreCase) &&
            _handlers.TryGetValue(actionId, out var list) && list.Count > 0;

        internal IReadOnlyList<Presentation.ActionBindingInfo> GetRegisteredActions() => _described.ToArray();

        public bool TryInvoke(string actionId, int player = 0)
        {
            if (string.IsNullOrWhiteSpace(actionId) || string.Equals(actionId, "none", StringComparison.OrdinalIgnoreCase) ||
                !_handlers.TryGetValue(actionId, out var list) || list.Count == 0)
                return false;
            var ev = new ActionInvocation(actionId, player, PhysicalTrigger.CustomKey);
            foreach (var h in list.ToArray())
                try { h(ev); } catch (Exception ex) { AmeLog.Warn($"[Actions] Handler {actionId} error", ex); }
            return true;
        }
    }

    internal sealed class AmeJudgeFeed : IJudgeFeed
    {
        private readonly EventSlot<Action<JudgedNoteSnapshot>> _judged = new EventSlot<Action<JudgedNoteSnapshot>>();
        private readonly EventSlot<Action<EndedNoteSnapshot>> _ended = new EventSlot<Action<EndedNoteSnapshot>>();
        private readonly EventSlot<Action> _trackEnded = new EventSlot<Action>();

        public IDisposable SubscribeJudged(Action<JudgedNoteSnapshot> handler) => _judged.Subscribe(handler);
        public IDisposable SubscribeEnded(Action<EndedNoteSnapshot> handler) => _ended.Subscribe(handler);
        public IDisposable SubscribeTrackEnded(Action handler) => _trackEnded.Subscribe(handler);
    }

    internal sealed class AmeInputFeed : IInputFeed
    {
        private readonly EventSlot<Action<InputEdgeSnapshot>> _edges = new EventSlot<Action<InputEdgeSnapshot>>();
        public IDisposable SubscribeEdge(Action<InputEdgeSnapshot> handler) => _edges.Subscribe(handler);

        public bool IsButtonHeld(int player, int buttonIndex)
        {
            try { return InputManager.GetButtonPush(player, (InputManager.ButtonSetting)buttonIndex); }
            catch { return false; }
        }

        public ulong GetTouchMask(int player)
        {
            try
            {
                var tp = InputManager.TpNow;
                return tp != null && (uint)player < (uint)tp.Length ? tp[player] : 0UL;
            }
            catch { return 0UL; }
        }
    }

    internal sealed class AmePlayState : IPlayState
    {
        public bool IsAutoPlay => GameManager.IsAutoPlay();
        public bool IsPractice => false;
        public bool IsPartyPlay => false;
        public int CurrentMusicId => GameManager.SelectMusicID != null && GameManager.SelectMusicID.Length > 0 ? GameManager.SelectMusicID[0] : -1;
        public int GetDifficulty(int player) => GameManager.SelectDifficultyID != null && (uint)player < (uint)GameManager.SelectDifficultyID.Length ? GameManager.SelectDifficultyID[player] : 0;

        public bool IsLoggedIn(int player)
        {
            try
            {
                var u = Singleton<UserDataManager>.Instance?.GetUserData(player);
                return u != null && u.IsEntry && !u.IsGuest();
            }
            catch { return false; }
        }

        public int GetEquipPartnerId(int player)
        {
            try
            {
                var u = Singleton<UserDataManager>.Instance?.GetUserData(player);
                return u?.Detail?.EquipPartnerID ?? 0;
            }
            catch { return 0; }
        }
    }

    internal sealed class AmeDeviceState : IDeviceState
    {
        public bool IsStandalone => true;
        public bool IsOfflineMode => string.Equals(AmeRuntimeConfig.Current.Network?.Mode, "offline", StringComparison.OrdinalIgnoreCase);
        public bool IsExclusiveAudio => ExoskeletonLink.TryQuery(out var s) && s.IsAudioExclusive;
        public int AudioSampleRate => ExoskeletonLink.TryQuery(out var s) && s.AudioSampleRate > 0 ? (int)s.AudioSampleRate : 48000;
        public string GameVersion => "1.70";
        public string IoMode => Patches.AmePulseBridge.IsActive ? "AmePulse(" + Patches.AmePulseBridge.ActiveBusSummary + ")" : "Keyboard";
    }

    internal sealed class AmeNativeOptionsStub : INativeOptions
    {
        public IDisposable AddCategory(string categoryKey, string titleKey) => new CallbackDisposable(null);
        public IDisposable RegisterOption(string categoryKey, NativeOptionSpec spec) => new CallbackDisposable(null);
        public IDisposable LockNativeOption(string categoryKey, string nativeRecordName, Func<bool> when, string reasonKey) => new CallbackDisposable(null);
    }

    internal sealed class AmeOverlayMenu : IOverlayMenu
    {
        private readonly List<OverlayMenuEntrySpec> _entries = new List<OverlayMenuEntrySpec>();
        public IDisposable RegisterEntry(OverlayMenuEntrySpec spec)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            _entries.Add(spec);
            return new CallbackDisposable(() => _entries.Remove(spec));
        }
    }

    internal sealed class AmeAssetOverrideHub : IAssetOverride
    {
        private sealed class TexEntry { internal AssetSlot Slot; internal int Priority; internal long Seq; internal Func<AssetRequest, Texture2D> Fn; }
        private sealed class SprEntry { internal AssetSlot Slot; internal int Priority; internal long Seq; internal Func<AssetRequest, Sprite> Fn; }
        private readonly List<TexEntry> _tex = new List<TexEntry>();
        private readonly List<SprEntry> _spr = new List<SprEntry>();
        private long _seq;

        public IDisposable RegisterTexture(AssetSlot slot, int priority, Func<AssetRequest, Texture2D> resolver)
        {
            if (resolver == null) throw new ArgumentNullException(nameof(resolver));
            var e = new TexEntry { Slot = slot, Priority = priority, Seq = ++_seq, Fn = resolver };
            _tex.Add(e);
            _tex.Sort((a, b) => { int c = b.Priority.CompareTo(a.Priority); return c != 0 ? c : a.Seq.CompareTo(b.Seq); });
            return new CallbackDisposable(() => _tex.Remove(e));
        }

        public IDisposable RegisterSprite(AssetSlot slot, int priority, Func<AssetRequest, Sprite> resolver)
        {
            if (resolver == null) throw new ArgumentNullException(nameof(resolver));
            var e = new SprEntry { Slot = slot, Priority = priority, Seq = ++_seq, Fn = resolver };
            _spr.Add(e);
            _spr.Sort((a, b) => { int c = b.Priority.CompareTo(a.Priority); return c != 0 ? c : a.Seq.CompareTo(b.Seq); });
            return new CallbackDisposable(() => _spr.Remove(e));
        }

        internal Texture2D ResolveTexture(AssetRequest req)
        {
            for (int i = 0; i < _tex.Count; i++)
            {
                if (_tex[i].Slot != req.Slot) continue;
                try { var t = _tex[i].Fn(req); if (t != null) return t; }
                catch (Exception ex) { AmeLog.Warn("[Assets] Texture resolver error", ex); }
            }
            return null;
        }

        internal Sprite ResolveSprite(AssetRequest req)
        {
            for (int i = 0; i < _spr.Count; i++)
            {
                if (_spr[i].Slot != req.Slot) continue;
                try { var s = _spr[i].Fn(req); if (s != null) return s; }
                catch (Exception ex) { AmeLog.Warn("[Assets] Sprite resolver error", ex); }
            }
            return null;
        }
    }

    internal sealed class AmePartnerSlotHub : IPartnerSlot
    {
        private sealed class RendererEntry { internal int Priority; internal long Seq; internal Func<PartnerSlotContext, IPartnerInstance> Attach; }
        private sealed class LayoutEntry { internal PartnerSlotKind Slot; internal int Priority; internal long Seq; internal Func<PartnerSlotLayoutRequest, PartnerSlotLayout> Provider; }

        private sealed class PublishedHandle : IPartnerSlotHostHandle, ITrackedRegistration
        {
            private readonly AmePartnerSlotHub _hub;
            private readonly PartnerSlotContext _ctx;
            private readonly Action<bool> _onChanged;
            public Action Released { private get; set; }
            private IPartnerInstance _current;
            private bool _disposed;

            public bool HasCustomPartner => !_disposed && _current != null;
            public GameObject PartnerRoot => !_disposed && _current != null ? _current.RootObject : null;
            private IPartnerTransitionController Trans => _current as IPartnerTransitionController;
            private IPartnerReactionReceiver Recv => _current as IPartnerReactionReceiver;

            public bool CanPlayTransition(string g) { try { return Trans != null && Trans.CanPlayTransition(g); } catch { return false; } }
            public bool PlayTransition(string g) { try { return Trans != null && Trans.PlayTransition(g); } catch { return false; } }
            public bool IsTransitionPlaying(string g) { try { return Trans != null && Trans.IsTransitionPlaying(g); } catch { return false; } }
            public void EmitSelectEvent(PartnerSelectEvent ev) { try { Recv?.OnSelectEvent(ev); } catch { } }
            public void EmitPhaseChanged(PartnerSelectPhase p) { try { Recv?.OnPhaseChanged(p); } catch { } }
            public void EmitLayoutUpdated(PartnerSlotLayout l) { try { Recv?.OnLayoutUpdated(l); } catch { } }
            public void EmitCountdown() { try { Recv?.OnCountdown(); } catch { } }
            public void EmitLookAt(float x, float y, float s) { try { Recv?.OnLookAt(x, y, s); } catch { } }
            public void EmitNod() { try { Recv?.OnNod(); } catch { } }
            public void EmitSelectSongReaction() { try { Recv?.OnSelectSongReaction(); } catch { } }
            public void EmitTouchArea(string a) { try { Recv?.OnTouchArea(a); } catch { } }

            internal PublishedHandle(AmePartnerSlotHub hub, PartnerSlotContext ctx, Action<bool> onChanged)
            {
                _hub = hub; _ctx = ctx; _onChanged = onChanged;
                Rebind();
            }

            internal void Rebind()
            {
                if (_disposed) return;
                bool had = _current != null;
                if (_current != null) { try { _current.Dispose(); } catch { } _current = null; }
                _current = _hub.TryAttach(_ctx);
                bool has = _current != null;
                if (had != has) { try { _onChanged?.Invoke(has); } catch { } }
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _hub._published.Remove(this);
                Released?.Invoke();
                Released = null;
                if (_current != null) { try { _current.Dispose(); } catch { } _current = null; }
            }
        }

        private readonly List<RendererEntry> _renderers = new List<RendererEntry>();
        private readonly List<LayoutEntry> _layouts = new List<LayoutEntry>();
        private readonly List<PublishedHandle> _published = new List<PublishedHandle>();
        private long _seq;

        internal bool HasRenderers => _renderers.Count > 0;

        public IDisposable RegisterRenderer(int priority, Func<PartnerSlotContext, IPartnerInstance> attach)
        {
            if (attach == null) throw new ArgumentNullException(nameof(attach));
            var e = new RendererEntry { Priority = priority, Seq = ++_seq, Attach = attach };
            _renderers.Add(e);
            _renderers.Sort((a, b) => { int c = b.Priority.CompareTo(a.Priority); return c != 0 ? c : a.Seq.CompareTo(b.Seq); });
            RebindAll();
            return new CallbackDisposable(() => { _renderers.Remove(e); RebindAll(); });
        }

        public IDisposable RegisterLayoutOverride(PartnerSlotKind slot, int priority, Func<PartnerSlotLayoutRequest, PartnerSlotLayout> provider)
        {
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            var e = new LayoutEntry { Slot = slot, Priority = priority, Seq = ++_seq, Provider = provider };
            _layouts.Add(e);
            _layouts.Sort((a, b) => { int c = b.Priority.CompareTo(a.Priority); return c != 0 ? c : a.Seq.CompareTo(b.Seq); });
            return new CallbackDisposable(() => _layouts.Remove(e));
        }

        public IPartnerSlotHostHandle PublishSlot(PartnerSlotContext context, Action<bool> onCustomPartnerChanged = null)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            var handle = new PublishedHandle(this, context, onCustomPartnerChanged);
            _published.Add(handle);
            return handle;
        }

        internal PartnerSlotLayout ResolveLayout(PartnerSlotLayoutRequest req)
        {
            for (int i = 0; i < _layouts.Count; i++)
            {
                if (_layouts[i].Slot != req.Slot) continue;
                try { var l = _layouts[i].Provider(req); if (l != null) return l; }
                catch (Exception ex) { AmeLog.Warn("[PartnerSlots] Layout error", ex); }
            }
            return null;
        }

        internal IPartnerInstance TryAttach(PartnerSlotContext ctx)
        {
            for (int i = 0; i < _renderers.Count; i++)
            {
                try { var inst = _renderers[i].Attach(ctx); if (inst != null) return inst; }
                catch (Exception ex) { AmeLog.Warn("[PartnerSlots] Renderer attach error", ex); }
            }
            return null;
        }

        private void RebindAll()
        {
            foreach (var h in _published.ToArray()) h.Rebind();
        }
    }
}
