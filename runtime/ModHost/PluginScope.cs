using System;
using System.Collections.Generic;
using System.IO;
using Ame.Packages;
using Api = Ame.Api;

namespace AmeRuntime.ModHost
{
    internal interface ITrackedRegistration { Action Released { set; } }

    // One owner per activation. No callback for a failed/retired activation can
    // run again, even if an event dispatcher is iterating an older snapshot.
    internal sealed partial class PluginScope : Api.IPluginContext, Api.IVisitContext, Api.IHitFeedback,
        Api.IMountedResources, Api.IPluginSettings, IDisposable
    {
        private readonly List<IDisposable> _owned = new List<IDisposable>();
        private readonly AmeModSettingsStore _settings;
        private readonly Action _disable;
        private bool _closed;
        internal bool Faulted { get; private set; }
        internal ModUnit Unit { get; }
        internal string PackageRoot { get; }
        internal AmeModSettingsStore Settings => _settings;
        public string Id => Unit.Id;
        public string DataDirectory { get; }

        internal PluginScope(ModUnit unit, string assets, Action disable, Action<IReadOnlyDictionary<string, string>> changed)
        {
            Unit = unit;
            _disable = disable;
            DataDirectory = PackagePaths.Under(assets, "data/" + Id);
            Directory.CreateDirectory(DataDirectory);
            var content = PackagePaths.Under(unit.Folder, "content");
            PackageRoot = Directory.Exists(content) ? content : assets;
            var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in unit.Spec.Settings)
                if (s.Default != null) defaults[s.Key] = s.Default;
            _settings = new AmeModSettingsStore(Id, unit.Spec.SettingsSection, defaults, changed == null ? null : Guard(changed));
        }

        public string ResourcePath(string relative) =>
            PackagePaths.Under(PackagePaths.Under(Unit.Folder, "content"), relative);
        public string Get(string key, string fallback = null) => _settings.GetString(key, fallback);
        public bool Set(string key, string value) =>
            !string.IsNullOrWhiteSpace(key) && TrySet(new Dictionary<string, string> { [key] = value });

        public bool HasExplicitValue(string key) => !_closed && _settings.HasExplicitValue(key);

        public bool TrySet(IReadOnlyDictionary<string, string> updates)
        {
            if (_closed || Faulted || updates == null) return false;
            foreach (string key in updates.Keys)
                if (string.IsNullOrWhiteSpace(key) || string.Equals("enable", key, StringComparison.OrdinalIgnoreCase))
                    return false;
            return _settings.TrySet(updates).Status == SinMod.Api.SettingsWriteStatus.Saved;
        }

        // Both adapter contracts observe the same launch-mount policy.
        internal string MountedRoot
        {
            get
            {
                var content = PackagePaths.Under(Unit.Folder, "content");
                if (Directory.Exists(content)) return PackageRoot;
                foreach (string path in Unit.Spec.DataPaths ?? Array.Empty<string>())
                    if (Directory.Exists(PackagePaths.Under(PackageRoot, path))) return PackageRoot;
                return AppDomain.CurrentDomain.BaseDirectory;
            }
        }

        public string MountedPath(string declaredPath)
        {
            if (_closed || Faulted || string.IsNullOrEmpty(declaredPath)) return null;
            foreach (string path in Unit.Spec.DataPaths ?? Array.Empty<string>())
                if (PackagePaths.Names.Equals(path, declaredPath)) return PackagePaths.Under(MountedRoot, path);
            return null;
        }
        public void Log(string text) => AmeLog.Info("[Mod:" + Id + "] " + text);
        public int MusicId => AmePluginHost.PlayState.CurrentMusicId;
        public int Difficulty(int player) => AmePluginHost.PlayState.GetDifficulty(player);
        public bool ButtonHeld(int player, int button) => AmePluginHost.InputFeed.IsButtonHeld(player, button);
        public ulong TouchMask(int player) => AmePluginHost.InputFeed.GetTouchMask(player);
        public bool IsOffline => AmePluginHost.DeviceState.IsOfflineMode;
        public Api.Phase Phase => ToPhase(AmePluginHost.Lifecycle.CurrentPhase);
        private static Api.Phase ToPhase(SinMod.Api.GamePhase value)
        {
            switch (value)
            {
                case SinMod.Api.GamePhase.Boot: return Api.Phase.Boot;
                case SinMod.Api.GamePhase.Attract: return Api.Phase.Attract;
                case SinMod.Api.GamePhase.Entry: return Api.Phase.Entry;
                case SinMod.Api.GamePhase.MusicSelect: return Api.Phase.MusicSelect;
                case SinMod.Api.GamePhase.TrackStart: return Api.Phase.TrackStart;
                case SinMod.Api.GamePhase.Game: return Api.Phase.Game;
                case SinMod.Api.GamePhase.Result: return Api.Phase.Result;
                case SinMod.Api.GamePhase.Logout: return Api.Phase.Logout;
                case SinMod.Api.GamePhase.Test: return Api.Phase.Test;
                default: return Api.Phase.Other;
            }
        }
        internal static Api.Visit Describe(PageFlow.Page page) =>
            page==null ? default : new Api.Visit(page.Id,ToPhase(page.Kind),page.Session?.Id ?? 0,page.Song?.Id ?? 0);
        public Api.Visit Current => Describe(AmePluginHost.Lifecycle.Pages.Current);
        // Optional work shares the same budget and gameplay gate as host prefetch.
        public bool CanPrepare => !_closed && !Faulted && Patches.MemoryMaintenance.CanPrefetch;
        public IDisposable OnVisit(Action<Api.Visit,Api.VisitChange> callback) =>
            Track(AmePluginHost.Lifecycle.Visits.Subscribe(Guard(callback)));
        public IDisposable OwnFor(Api.Lifetime lifetime,long expectedOwner,IDisposable resource)
        {
            if (resource==null) throw new ArgumentNullException(nameof(resource));
            var page=AmePluginHost.Lifecycle.Pages.Current;
            var group=lifetime==Api.Lifetime.Page ? page?.Local : lifetime==Api.Lifetime.Track ? page?.Song :
                lifetime==Api.Lifetime.Session ? page?.Session : null;
            CallbackDisposable token=null;
            token=new CallbackDisposable(() =>
            {
                group?.Forget(token);
                resource.Dispose();
            });
            bool plugin=lifetime==Api.Lifetime.Plugin && expectedOwner==0;
            if (_closed || Faulted || (!plugin && (group==null || group.Id!=expectedOwner || !group.Add(token))))
            {
                token.Dispose();
                return token;
            }
            return Track(token);
        }

        public IDisposable HideBursts(Api.HitBurst kinds) => Track(AmePluginHost.Feedback.Hide(kinds));

        public IDisposable OnPhaseChanged(Action<Api.Phase, Api.Phase> callback)
        {
            if (callback == null) throw new ArgumentNullException(nameof(callback));
            return Track(AmePluginHost.Lifecycle.OnPhaseChanged(Guard<SinMod.Api.GamePhase, SinMod.Api.GamePhase>(
                (from, to) => callback(ToPhase(from), ToPhase(to)))));
        }
        public IDisposable OnFrame(Action callback, Api.Frame when = Api.Frame.Update) =>
            Track(AmePluginHost.RegisterFrame(Guard(callback), when));
        public void Own(IDisposable resource) => Track(resource);

        internal T Track<T>(T resource) where T : IDisposable
        {
            if (resource == null) throw new ArgumentNullException(nameof(resource));
            if (_closed)
            {
                resource.Dispose();
                throw new ObjectDisposedException(Id);
            }
            _owned.Add(resource);
            if (resource is ITrackedRegistration watch) watch.Released = () => _owned.Remove(resource);
            return resource;
        }

        private void Fault(Exception error)
        {
            if (Faulted || _closed) return;
            Faulted = true;
            AmeLog.Error("[ModHost] Callback failed: " + Id, error);
            AmePluginHost.RequestFaultCleanup();
        }
        internal Action Guard(Action call)
        {
            if (call == null) throw new ArgumentNullException(nameof(call));
            return () => { if (!_closed && !Faulted) try { call(); } catch (Exception e) { Fault(e); } };
        }
        internal Action<T> Guard<T>(Action<T> call)
        {
            if (call == null) throw new ArgumentNullException(nameof(call));
            return a => { if (!_closed && !Faulted) try { call(a); } catch (Exception e) { Fault(e); } };
        }
        internal Action<T, U> Guard<T, U>(Action<T, U> call)
        {
            if (call == null) throw new ArgumentNullException(nameof(call));
            return (a, b) => { if (!_closed && !Faulted) try { call(a, b); } catch (Exception e) { Fault(e); } };
        }
        internal Action<T,U,V> Guard<T,U,V>(Action<T,U,V> call)
        {
            if (call == null) throw new ArgumentNullException(nameof(call));
            return (a,b,c) => { if (!_closed && !Faulted) try { call(a,b,c); } catch (Exception e) { Fault(e); } };
        }

        internal Func<T, R> Protect<T, R>(Func<T, R> call)
        {
            if (call == null) throw new ArgumentNullException(nameof(call));
            return a =>
            {
                if (!_closed && !Faulted) try { return call(a); } catch (Exception e) { Fault(e); }
                return default;
            };
        }

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            try { _disable(); }
            catch (Exception e) { AmeLog.Warn("[ModHost] Stop failed: " + Id, e); }
            while (_owned.Count != 0)
            {
                int last = _owned.Count - 1;
                var item = _owned[last];
                _owned.RemoveAt(last);
                if (item is ITrackedRegistration watch) watch.Released = null;
                try { item.Dispose(); }
                catch (Exception e) { AmeLog.Warn("[ModHost] Cleanup failed: " + Id, e); }
            }
        }
    }
}
