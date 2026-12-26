using System;
using System.Runtime.InteropServices;

namespace AmeRuntime
{
    // Exact 64-byte ABI match to ExoskeletonState in native/ame_kernel.cpp
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct ExoStateV6
    {
        public uint AbiVersion;         // 1
        public uint Flags;              // bit0=ACTIVE, bit1=VIDEO_PACED, bit2=SINGULARITY, bit3=AUDIO_ARMED, bit4=AUDIO_EXCL, bit5=RT_BOOST, bit6=TEARING
        public uint PacerMode;          // 0=singularity, 1=scanline, 2=waitable, 3=native
        public uint PresentCount;
        public uint LastJitUs;
        public uint AudioBufferFrames;
        public uint AudioSampleRate;
        public uint AudioBits;
        public uint AudioChannels;
        public uint LastAudioUs;
        public uint Reserved0;
        public uint Reserved1;
        public uint Reserved2;
        public uint Reserved3;
        public uint Reserved4;
        public uint Reserved5;

        public bool IsActive         => (Flags & (1u << 0)) != 0;
        public bool IsVideoPaced     => (Flags & (1u << 1)) != 0;
        public bool IsSingularity    => (Flags & (1u << 2)) != 0;
        public bool IsAudioArmed     => (Flags & (1u << 3)) != 0;
        public bool IsAudioExclusive => (Flags & (1u << 4)) != 0;
        public bool IsRtBoost        => (Flags & (1u << 5)) != 0;
        public bool IsTearingActive  => (Flags & (1u << 6)) != 0;
        public bool IsDualScreen     => (Flags & (1u << 7)) != 0;
        public float AudioLatencyMs  => AudioSampleRate > 0 ? (AudioBufferFrames * 1000f / AudioSampleRate) : 0f;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct PlaybackTimeline
    {
        internal uint Version, Bytes;
        internal long Sample, Frequency;
        internal long HidReport, ButtonRead, TouchRead, AudioWrite, FrameSubmit, DisplaySample;
        internal uint ButtonSamples, ButtonUs, TouchSamples, TouchUs;
        internal uint InputOver16, InputOver33, HidAdded, HidRemoved;
        internal uint AudioLost, AudioRecovered, AudioActive, AudioErrors;
        internal uint DisplayValid, DisplayStale, DisplayBreaks, DisplayFrames;
        internal uint DisplayRefreshes, DisplayExtra, DisplayLag, DisplayLead;
        internal uint PresentFallbacks, DisplayRecoveries;

        internal bool Available => Version == 1 && Bytes == 160 && Frequency > 0 && Sample > 0;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct PlaybackSnapshot
    {
        internal ExoStateV6 Video;
        internal uint AudioFrames, AudioWrites, AudioFailures, EmptyPolls;
        internal uint HidReports, HidGap8, HidGap16, SlowScans;
        internal PlaybackTimeline Clock;
    }

    public static class ExoskeletonLink
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int QueryStateDelegate(ref PlaybackSnapshot state, uint cbSize);
        private static readonly uint SnapshotSize = (uint)Marshal.SizeOf(typeof(PlaybackSnapshot));

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void SetBootHoldDelegate(int active);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandleW(string moduleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr module, string procName);

        private static bool _resolved;
        private static IntPtr _kernelMod;
        private static QueryStateDelegate _query;
        private static SetBootHoldDelegate _setBootHold;
        private static SetBootHoldDelegate _lockDualCanvas;

        public static IntPtr KernelHandle
        {
            get { EnsureResolved(); return _kernelMod; }
        }

        public static bool IsKernelLoaded
        {
            get { EnsureResolved(); return _query != null; }
        }

        public static IntPtr GetKernelProc(string name)
        {
            EnsureResolved();
            return _kernelMod != IntPtr.Zero ? GetProcAddress(_kernelMod, name) : IntPtr.Zero;
        }

        private static void EnsureResolved()
        {
            if (_resolved) return;
            _resolved = true;
            try
            {
                _kernelMod = GetModuleHandleW("ame_kernel.dll");
                if (_kernelMod == IntPtr.Zero) return;
                IntPtr pQuery = GetProcAddress(_kernelMod, "ExoskeletonQueryState");
                if (pQuery != IntPtr.Zero)
                    _query = (QueryStateDelegate)Marshal.GetDelegateForFunctionPointer(pQuery, typeof(QueryStateDelegate));
                IntPtr pHold = GetProcAddress(_kernelMod, "ExoskeletonSetBootHold");
                if (pHold != IntPtr.Zero)
                    _setBootHold = (SetBootHoldDelegate)Marshal.GetDelegateForFunctionPointer(pHold, typeof(SetBootHoldDelegate));
                IntPtr pDualLock = GetProcAddress(_kernelMod, "ExoskeletonLockDualCanvas");
                if (pDualLock != IntPtr.Zero)
                    _lockDualCanvas = (SetBootHoldDelegate)Marshal.GetDelegateForFunctionPointer(pDualLock, typeof(SetBootHoldDelegate));
            }
            catch { }
        }

        public static bool TryQuery(out ExoStateV6 state)
        {
            bool ok = TrySample(out var snapshot);
            state = snapshot.Video;
            return ok;
        }

        internal static bool TrySample(out PlaybackSnapshot state)
        {
            state = default;
            EnsureResolved();
            if (_query == null) return false;
            try { return _query(ref state, SnapshotSize) != 0 && state.Video.AbiVersion == 1; }
            catch { return false; }
        }

        public static void SetBootHold(bool hold)
        {
            EnsureResolved();
            try { _setBootHold?.Invoke(hold ? 1 : 0); } catch { }
        }

        public static void LockDualCanvas(bool locked)
        {
            EnsureResolved();
            try { _lockDualCanvas?.Invoke(locked ? 1 : 0); } catch { }
        }
    }
}
