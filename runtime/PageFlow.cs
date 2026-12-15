using System;
using System.Collections.Generic;
using SinMod.Api;

namespace AmeRuntime
{
    // Unity runs these callbacks on one thread. Registration, readiness and
    // release are three different events. The old screen can be drawn until
    // LateUpdate, after its successor's first Update.
    internal sealed class PageFlow : IDisposable
    {
        // A group has one current owner plus a claim for each related page.
        // Retiring the owner closes admission but preserves outstanding pages.
        internal sealed class Group
        {
            internal readonly long Id;
            private int _claims = 1;
            private bool _retired;
            private List<IDisposable> _leases;
            internal Group(long id) => Id = id;
            internal void Claim() => ++_claims;
            internal bool Add(IDisposable value)
            {
                if (_retired) return false;
                (_leases ??= new List<IDisposable>()).Add(value);
                return true;
            }
            internal void Forget(IDisposable value) => _leases?.Remove(value);
            internal void Retire()
            {
                if (_retired) return;
                _retired = true;
                Return();
            }
            internal void Return()
            {
                if (_claims == 0 || --_claims != 0 || _leases == null) return;
                while (_leases.Count > 0)
                {
                    int i = _leases.Count - 1;
                    var value = _leases[i];
                    _leases.RemoveAt(i);
                    try { value.Dispose(); }
                    catch (Exception ex) { AmeLog.Warn("[Flow] lifetime release", ex); }
                }
                _leases = null;
            }
        }

        internal sealed class Page
        {
            internal readonly long Id;
            internal readonly long Began = System.Diagnostics.Stopwatch.GetTimestamp();
            internal readonly GamePhase Kind;
            internal object Owner { get; private set; }
            internal bool Ready { get; set; }
            internal bool PreparingTrack { get; set; }
            internal Group Session, Song;
            internal readonly Group Local;
            internal bool Closed => Owner == null;
            private List<IDisposable> _resources;

            internal Page(object owner, long id, GamePhase kind)
            {
                Owner = owner;
                Id = id;
                Local = new Group(id);
                Kind = kind;
            }

            // Values with the same meaning (e.g. monitor 0) in two visits
            // must still have separate lifetimes.
            internal T Own<T>(T resource) where T : class, IDisposable
            {
                if (resource == null) return null;
                if (Closed) { resource.Dispose(); return null; }
                (_resources ??= new List<IDisposable>()).Add(resource);
                return resource;
            }

            internal T Resource<T>() where T : class, IDisposable, new()
            {
                if (_resources != null)
                    foreach (var item in _resources) if (item is T existing) return existing;
                return Closed ? null : Own(new T());
            }

            internal void Close()
            {
                Owner = null;
                Local.Retire();
                if (_resources == null) return;
                for (int i = _resources.Count - 1; i >= 0; --i)
                    try { _resources[i].Dispose(); }
                    catch (Exception e) { AmeLog.Warn("[Flow] resource release", e); }
                _resources.Clear();
            }
        }

        // This player uses conservative GC. A conditional table can keep the
        // entire screen graph alive, even after explicit release. Only live
        // pages own instances. Guard late callbacks with bounded weak identities.
        private readonly WeakReference[] _closed = new WeakReference[64];
        private int _nextClosed;
        private readonly List<Page> _live = new List<Page>(6);
        private readonly Action<GamePhase, GamePhase> _changed;
        private readonly Dictionary<GamePhase,long> _published = new Dictionary<GamePhase,long>();
        private long _serial, _latestReady;
        private Group _session, _track;
        private bool _started;
        private readonly Action<Page,bool> _visits;
        private int _critical;
        private bool _disposed;

        internal PageFlow(Action<GamePhase, GamePhase> changed,Action<Page,bool> visits=null)
        {
            _changed=changed;
            _visits=visits;
        }
        internal Page Current { get; private set; }
        internal GamePhase Phase { get; private set; } = GamePhase.Boot;
        internal int Live => _live.Count;
        internal long Session { get; private set; }
        internal long Track { get; private set; }
        internal bool CanMaintain => !_disposed && _critical == 0 && Current?.PreparingTrack != true;
        internal bool Showing(object owner) => owner != null && ReferenceEquals(Current?.Owner, owner);
        private static bool Critical(GamePhase phase) => phase == GamePhase.Game || phase == GamePhase.TrackStart;

        internal Page Begin(object instance, GamePhase kind)
        {
            if (_disposed || instance == null || Find(instance) != null) return null;
            foreach (var previous in _closed)
                if (previous != null && ReferenceEquals(previous.Target, instance)) return null;
            var page = new Page(instance, ++_serial, kind);
            _live.Add(page);
            if (Critical(kind)) ++_critical;
            return page;
        }

        internal Page Find(object instance)
        {
            if (instance != null)
                for (int i = _live.Count - 1; i >= 0; --i)
                    if (ReferenceEquals(_live[i].Owner, instance)) return _live[i];
            return null;
        }

        internal Page Newest(GamePhase kind)
        {
            for (int i = _live.Count - 1; i >= 0; --i)
                if (_live[i].Kind == kind) return _live[i];
            return null;
        }

        internal bool Latest(Page page) => page != null && page.Ready &&
            _published.TryGetValue(page.Kind,out long id) && id == page.Id;

        internal bool Show(Page page)
        {
            if (page == null || page.Ready || page.Closed || Find(page.Owner) != page) return false;
            if (page.Id <= _latestReady) { Release(page.Owner); return false; }
            _latestReady = page.Id;
            _published[page.Kind] = page.Id;
            page.Ready = true;
            Current = page;
            var oldSession=_session;
            var oldTrack=_track;
            if (page.Kind==GamePhase.Entry || page.Kind==GamePhase.Attract)
            {
                _session=null;
                _track=null;
            }
            if (page.Kind==GamePhase.MusicSelect || page.Kind==GamePhase.Logout)
                _track=null;
            if (_session==null && (page.Kind==GamePhase.Entry || page.Kind==GamePhase.MusicSelect || Critical(page.Kind)))
                _session=new Group(++Session);
            if (page.Kind==GamePhase.TrackStart || (page.Kind==GamePhase.Game && (_track==null || _started)))
            {
                _track=new Group(++Track);
                _started=false;
            }
            if (page.Kind==GamePhase.Game || page.Kind==GamePhase.Result) _started=true;
            page.Session=_session;
            page.Session?.Claim();
            if (Critical(page.Kind) || page.Kind==GamePhase.Result)
            {
                page.Song=_track;
                page.Song?.Claim();
            }
            Change(page.Kind);
            if (Current==page) _visits?.Invoke(page,true);
            if (oldTrack!=_track) oldTrack?.Retire();
            if (oldSession!=_session) oldSession?.Retire();
            return Current == page;
        }

        internal bool PrepareTrack(object instance)
        {
            // An intent closes the preparation window, but does not publish
            // a page that might still fail to start or be cancelled.
            if (!Showing(instance) || Current.Kind != GamePhase.MusicSelect || Current.PreparingTrack) return false;
            Current.PreparingTrack = true;
            return true;
        }

        internal bool Release(object instance)
        {
            var page = Find(instance);
            if (page == null) return false;
            bool shown = page == Current;
            if (shown) Current = null;
            _live.Remove(page);
            _closed[_nextClosed] = new WeakReference(instance);
            _nextClosed = (_nextClosed + 1) % _closed.Length;
            if (Critical(page.Kind))
            {
                --_critical;
                if (!page.Ready && Current != null && Current.PreparingTrack && page.Id > Current.Id)
                    Current.PreparingTrack = false;
            }
            // Close first. A callback may synchronously enter a successor.
            page.Close();
            if (page.Ready) _visits?.Invoke(page,false);
            if (shown && page.Kind==GamePhase.Logout && page.Session==_session)
            {
                _session=null;
                page.Session?.Retire();
            }
            page.Song?.Return();
            page.Session?.Return();
            page.Song=page.Session=null;
            if (shown && Current == null && !_disposed) Change(GamePhase.Other);
            return true;
        }

        private void Change(GamePhase next)
        {
            var previous = Phase;
            if (next == previous) return;
            Phase = next;
            _changed?.Invoke(previous, next);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            while (_live.Count != 0) Release(_live[_live.Count - 1].Owner);
            _track?.Retire();
            _session?.Retire();
            _track=_session=null;
            Array.Clear(_closed,0,_closed.Length);
            Phase = GamePhase.Other;
        }
    }
}
