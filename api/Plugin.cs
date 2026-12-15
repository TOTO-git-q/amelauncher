using System;

namespace Ame.Api
{
    // Game-independent contract. No Unity, Harmony, launcher or third-party
    // references. Implementations execute in process and must be trusted.
    public interface IPlugin
    {
        void OnLoad(IPluginContext host);
        void OnEnable();
        void OnDisable();
    }

    public enum Phase { Boot, Attract, Entry, MusicSelect, TrackStart, Game, Result, Logout, Test, Other }
    public enum Frame { Update, LateUpdate, Gui }

    public interface IPluginContext
    {
        string Id { get; }
        string DataDirectory { get; }
        string ResourcePath(string relative);
        void Log(string message);
        string Get(string key, string fallback = null);
        bool Set(string key, string value);
        Phase Phase { get; }
        int MusicId { get; }
        int Difficulty(int player);
        bool IsOffline { get; }
        bool ButtonHeld(int player, int button);
        ulong TouchMask(int player);
        IDisposable OnPhaseChanged(Action<Phase, Phase> callback);
        IDisposable OnFrame(Action callback, Frame when = Frame.Update);
        // Dispose in reverse order on failed startup, disable and shutdown.
        void Own(IDisposable resource);
    }
}
