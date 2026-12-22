using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AmeRuntime.Patches
{
    // Resolve once. The native ring uses QPC at publication time, so Unity,
    // presentation, controller and audio events share the same clock.
    internal static class FrameEvents
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void Write(uint kind, uint a, uint b, uint c, uint d);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int Budget(out long used, out long limit);
        [DllImport("kernel32.dll")]
        private static extern bool GetThreadTimes(IntPtr thread, out long create, out long exit, out long kernel, out long user);

        private static readonly Write Send = Resolve<Write>("AmeMarkFrame");
        private static readonly Budget Query = Resolve<Budget>("AmeQueryVideoBudget");
        private static long _lastTick, _lastCpu, _threadTime;
        private static bool _hasCpu;
        private static readonly long Frequency = Stopwatch.Frequency;

        private static T Resolve<T>(string export) where T : class
        {
            try
            {
                var proc = ExoskeletonLink.GetKernelProc(export);
                if (proc != IntPtr.Zero) return Marshal.GetDelegateForFunctionPointer(proc, typeof(T)) as T;
            }
            catch (Exception) { } // Older kernels keep the ordinary game path.
            return null;
        }

        internal static void Video(ref MemorySample sample)
        {
            if (Query != null && Query(out var used, out var limit) != 0 && used >= 0 && limit > 0)
            {
                sample.Video = used;
                sample.VideoBudget = limit;
            }
        }

        private static uint Us(long ticks) => ticks <= 0 ? 0u :
            ticks >= Frequency * 4200 ? uint.MaxValue : (uint)(ticks * 1000000L / Frequency);
        internal static void Update(long began, long now, long previous, int index, bool foreground)
        {
            Send?.Invoke(1, (uint)index, previous == 0 ? 0 : Us(now - previous),
                began == 0 ? 0 : Us(now - began), foreground ? 1u : 0u);
        }
        internal static void Visit(long id, int page, bool opened, long elapsed = 0) =>
            Send?.Invoke(2, (uint)id, (uint)page, opened ? 1u : 0u, (uint)Math.Min(uint.MaxValue, elapsed));
        internal static void Song(uint stage) => Send?.Invoke(3, stage, 0, 0, 0);
        internal static void Cleanup(uint stage, long us) => Send?.Invoke(4, stage, (uint)Math.Min(uint.MaxValue, us), 0, 0);

        internal static void Work(uint job, long us, int collections, int count) =>
            Send?.Invoke(7, job, (uint)Math.Min(uint.MaxValue, us), (uint)collections, (uint)count);

        // The original score clock is read once per timer update. Position
        // interpolation is separate from the clock used for timing judgements.
        internal static void NoteClock(float chartMs, float drawMs, uint mode)
        {
            if (Send==null || !(Math.Abs(chartMs)<2147000f && Math.Abs(drawMs)<2147000f))return;
            int chart=(int)Math.Round(chartMs*1000.0);
            int draw=(int)Math.Round(drawMs*1000.0);
            Send(6,(uint)UnityEngine.Time.frameCount,unchecked((uint)chart),unchecked((uint)draw),mode);
        }

        // Mode 4 of the score-clock record: where the music voice actually is,
        // sampled in the same timer update. Pair with mode 0-3 by Unity frame.
        internal static void MusicClock(long playedUs, long syncedUs)
        {
            if (Send==null || playedUs<0 || playedUs>int.MaxValue) return;
            uint synced=syncedUs<0 || syncedUs>int.MaxValue ? uint.MaxValue : (uint)syncedUs;
            Send(6,(uint)UnityEngine.Time.frameCount,(uint)playedUs,synced,4);
        }

        internal static void Tick(int phase)
        {
            if (Send == null) return;
            long now = Stopwatch.GetTimestamp();
            Send(5, (uint)UnityEngine.Time.frameCount, _lastTick == 0 ? 0 : Us(now - _lastTick), (uint)phase, 0);
            _lastTick = now;
            if (now - _lastCpu < Frequency) return;
            // CPU charged to the Unity main thread over the interval. It is
            // neither the elapsed update time nor total CPU use of the process.
            bool valid = GetThreadTimes(new IntPtr(-2), out _, out _, out long k, out long u);
            if (valid && _hasCpu && k + u >= _threadTime)
                Send(14, Us(now - _lastCpu), (uint)Math.Min(uint.MaxValue, (k + u - _threadTime) / 10), 0, 0);
            _threadTime = k + u;
            _lastCpu = now;
            _hasCpu = valid;
        }
    }
}
