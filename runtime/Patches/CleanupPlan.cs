using System;

namespace AmeRuntime.Patches
{
    // Unknown counters use -1. These domains overlap and must not be summed.
    internal struct MemorySample
    {
        internal long Managed, Unity, Driver, Private, WorkingSet, Available, Video, VideoBudget;
        internal long MonoReserved, UnityReserved, CommitAvailable;
        internal const long MiB = 1024L * 1024L;
        [Flags] internal enum Scarcity { None=0, Commit=1, Ram=2, Vram=4 }
        internal Scarcity Pressure =>
            (CommitAvailable >= 0 && CommitAvailable < 1024 * MiB ? Scarcity.Commit : 0) |
            (Available >= 0 && Available < 1024 * MiB ? Scarcity.Ram : 0) |
            (Video >= 0 && VideoBudget > 0 && Video >= VideoBudget - VideoBudget / 8 ? Scarcity.Vram : 0);
        internal bool Tight => Pressure != Scarcity.None;
        // Do not restart speculative work at the first reading above the
        // pressure boundary. Main-path loading never depends on this gate.
        internal bool Prefetch(bool active) => !Tight &&
            Available >= (active ? 1024L : 1536L) * MiB &&
            CommitAvailable >= (active ? 1536L : 2048L) * MiB;

        internal int CoverBudget => Tight ? 24 : Available > 0 && Available < 3072 * MiB ? 48 : 96;
        internal static long Growth(long before, long after) => before < 0 || after < 0 ? 0 : Math.Max(0, after - before);
        public override string ToString() =>
            $"managed={Managed} unity={Unity} driver={Driver} private={Private} working={WorkingSet} available={Available} vram={Video} videoBudget={VideoBudget} monoReserved={MonoReserved} unityReserved={UnityReserved} commitAvailable={CommitAvailable}";
    }

    // Only arbitrate the game's existing unload requests. Never enable the GC,
    // force a collection on a timer, or postpone a duplicate into gameplay.
    internal sealed class CleanupPlan
    {
        internal enum Action { Run, Playing, InFlight, Reuse, ManagedOnly }
        internal enum Trigger { None, First, LowMemory, Tight, Managed, Unity, Private, Video, Pages }
        internal Trigger Reason { get; private set; }
        private Action Run(Trigger reason) { Reason=reason; return Action.Run; }

        private MemorySample _last;
        // Only a completed engine unload may move the native baseline. A
        // collection does not retire Unity objects, pages or VRAM by itself.
        private long _managedAtCollection;
        private int _retired;
        private bool _baseline, _pressure;
        internal bool Pending { get; private set; }
        internal int Completed { get; private set; }
        internal int Merged { get; private set; }
        internal void Retired() { if (_retired < 1000) ++_retired; }
        internal void LowMemory() => _pressure = true;

        // A low system-wide free count can persist across multiple game
        // callbacks. Repeating the just-completed unload for an unchanged
        // resident set cannot free another process's memory. Reconsider
        // after two owners retire, any fresh advisory, lost headroom or
        // meaningful growth. Unknown key counters keep the original path.
        private bool SamePressure(MemorySample current)
        {
            if (_retired >= 2 || (_last.Pressure & current.Pressure) != current.Pressure ||
                _last.Unity <= 0 || current.Unity <= 0 || _last.Private <= 0 || current.Private <= 0)
                return false;
            if (Falling(_last.Available, current.Available) ||
                Falling(_last.CommitAvailable, current.CommitAvailable) ||
                (_last.VideoBudget > 0 && current.VideoBudget > 0 &&
                 Falling(_last.VideoBudget - _last.Video, Math.Max(0, current.VideoBudget - current.Video))))
                return false;
            const long delta = 16 * MemorySample.MiB;
            return MemorySample.Growth(_last.Managed, current.Managed) < delta &&
                MemorySample.Growth(_last.Unity, current.Unity) < delta &&
                MemorySample.Growth(_last.Private, current.Private) < 2 * delta &&
                MemorySample.Growth(_last.Video, current.Video) < delta;
        }

        private static bool Falling(long before, long after) =>
            before > 0 && after >= 0 && after < 1024 * MemorySample.MiB && after < before - before/4;

        internal Action Decide(bool disabled, MemorySample sample)
        {
            Reason=Trigger.None;
            if (disabled) return Action.Playing;
            if (Pending) { ++Merged; return Action.InFlight; }
            // A page transition is a chance to maintain memory, not proof
            // of pressure. The game performs a managed collection on release.
            // Compare retained growth to the previous completed Unity unload.
            if (!_baseline) return Run(Trigger.First);
            if (_pressure) return Run(Trigger.LowMemory);
            if (sample.Tight)
            {
                if (!SamePressure(sample)) return Run(Trigger.Tight);
                ++Merged;
                return Action.Reuse;
            }
            bool known=sample.Unity>0 && _last.Unity>0 && sample.Private>0 && _last.Private>0 &&
                       sample.Available>0;
            // Without a reliable footprint keep the conservative policy.
            bool capacity=known && sample.Available>=3L*1024*MemorySample.MiB;
            // Private commit includes the managed and Unity allocators' unused
            // arenas. A large reservation alone does not justify an unload
            // on entry to every song. Limit its headroom to 1/8 of available
            // physical RAM, never more than 512 MiB. Live limits still apply.
            long privateLimit = capacity
                ? Math.Min(512 * MemorySample.MiB, sample.Available / 8)
                : 160 * MemorySample.MiB;
            long managedGrowth=MemorySample.Growth(_last.Managed,sample.Managed);
            if (managedGrowth >= 112 * MemorySample.MiB)
                return Run(Trigger.Managed);
            if (MemorySample.Growth(_last.Unity,sample.Unity) >= (capacity ? 160 : 96)*MemorySample.MiB)
                return Run(Trigger.Unity);
            if (MemorySample.Growth(_last.Private,sample.Private) >= privateLimit)
                return Run(Trigger.Private);
            if (MemorySample.Growth(_last.Video,sample.Video) >= (capacity ? 160 : 96)*MemorySample.MiB)
                return Run(Trigger.Video);
            if (_retired >= (capacity ? 20 : known ? 8 : 3))
                return Run(Trigger.Pages);
            // On this build the stock call is UnloadUnusedAssets followed
            // by Collect. Transient Mono allocations alone do not warrant
            // the engine traversal. Keep the original collection when the
            // managed budget is crossed, with conservative fallback if the
            // other domains cannot be checked.
            if (!capacity && MemorySample.Growth(_managedAtCollection,sample.Managed) >= 48 * MemorySample.MiB)
            {
                if (!known || sample.CommitAvailable < 1536 * MemorySample.MiB || sample.MonoReserved <= 0)
                    return Run(Trigger.Managed);
                Reason=Trigger.Managed;
                ++Merged;
                return Action.ManagedOnly;
            }
            ++Merged;
            return Action.Reuse;
        }

        internal void Submitted()
        {
            Pending = true;
            _pressure = false;
            _retired = 0;
        }

        internal void Complete(MemorySample sample)
        {
            if (!Pending) return;
            Pending = false;
            ++Completed;
            _last = sample;
            _managedAtCollection = sample.Managed;
            _baseline = true;
        }

        internal void Collected(long managed)
        {
            if (_baseline && !Pending && managed >= 0) _managedAtCollection = managed;
        }

        internal void Failed() { Pending = false; _baseline = false; }
    }
}
