using System;
using System.Runtime.InteropServices;

namespace Ame.Platform
{
    // The commit limit and available physical memory are separate constraints.
    // Take a snapshot during a handoff or an explicit check, never per frame.
    internal struct MemoryHeadroom
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Status
        {
            internal uint Size, Load;
            internal ulong TotalPhysical, AvailablePhysical, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
        }
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref Status data);
        internal long Physical, Commit;
        internal const long MiB = 1024L * 1024L;

        internal static MemoryHeadroom Read()
        {
            var data = new Status { Size = (uint)Marshal.SizeOf(typeof(Status)) };
            return GlobalMemoryStatusEx(ref data)
                ? new MemoryHeadroom { Physical = (long)data.AvailablePhysical, Commit = (long)data.AvailablePage }
                : new MemoryHeadroom { Physical = -1, Commit = -1 };
        }

        // Below the observed footprint of a full local session leave the
        // decision to the user. Windows can still grow the page file.
        internal string BeforeStart => Commit >= 0 && Commit < 4096 * MiB ? "low-commit" :
            Physical >= 0 && Physical < 2048 * MiB ? "low-physical" :
            Commit < 0 || Physical < 0 ? "unknown" : "normal";
    }
}
