using System;

namespace Ame.Api
{
    [Flags]
    public enum HitBurst { None = 0, Perfect = 1, Critical = 2 }

    /// <summary>
    /// Optional visual capability. Only the burst for the given result is
    /// hidden. The game owns note judgement, timing, sound and score. Requests
    /// compose across plugins and are released on Dispose or plugin shutdown.
    /// </summary>
    public interface IHitFeedback
    {
        IDisposable HideBursts(HitBurst kinds);
    }
}
