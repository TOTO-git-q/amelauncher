using System;

namespace Ame.Api
{
    /// <summary>Ownership is independent from which screen is now visible.</summary>
    public enum Lifetime { Page, Track, Session, Plugin }
    public enum VisitChange { Ready, Released }

    /// <summary>Immutable IDs local to one game process. Zero means absent.</summary>
    public readonly struct Visit
    {
        public long Id { get; }
        public Phase Phase { get; }
        public long Session { get; }
        public long Track { get; }
        public Visit(long id,Phase phase,long session,long track)
        { Id=id;Phase=phase;Session=session;Track=track; }

        public long Owner(Lifetime lifetime)
        {
            switch(lifetime)
            {
                case Lifetime.Page:return Id;
                case Lifetime.Track:return Track;
                case Lifetime.Session:return Session;
                default:return 0;
            }
        }
    }

    /// <summary>Optional capability. Check "context is IVisitContext"; the
    /// original IPluginContext ABI stays unchanged. Main thread only.</summary>
    public interface IVisitContext
    {
        Visit Current { get; }
        bool CanPrepare { get; }
        // Released describes the departing instance even if a successor
        // already owns Current. Re-entering the same phase gets a new ID.
        IDisposable OnVisit(Action<Visit,VisitChange> callback);
        // The earliest of owner retirement, plugin shutdown and early Dispose
        // wins. A stale or absent expected owner immediately returns the
        // resource. No async completion can attach to the next user's screen.
        IDisposable OwnFor(Lifetime lifetime,long expectedOwner,IDisposable resource);
    }
}
