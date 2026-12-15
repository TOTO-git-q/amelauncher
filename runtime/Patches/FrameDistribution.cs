using System;

namespace AmeRuntime.Patches
{
    // Intervals in microseconds. Histograms have 0.1 ms bins, with an
    // overflow bucket at 100 ms. Max and late counts retain the full value.
    internal sealed class FrameDistribution
    {
        private readonly int[] _bins = new int[1001];
        private int _streak;
        internal int Count { get; private set; }
        internal long Maximum { get; private set; }
        internal int Late { get; private set; }
        internal int Longest { get; private set; }

        internal void Clear()
        {
            Count = Late = Longest = _streak = 0;
            Maximum = 0;
            Array.Clear(_bins,0,_bins.Length);
        }

        internal void Add(long us)
        {
            if (us < 0) return;
            ++Count;
            Maximum = Math.Max(Maximum, us);
            ++_bins[(Math.Min(100000L, us) + 99) / 100];
            if (us <= 25000) { _streak = 0; return; }
            ++Late;
            Longest = Math.Max(Longest, ++_streak);
        }

        internal int Percentile(int n)
        {
            if (Count == 0) return -1;
            long need = ((long)Count * n + 99) / 100;
            for (int i=0; i<_bins.Length; ++i)
                if ((need -= _bins[i]) <= 0) return i * 100;
            return 100000;
        }

        public override string ToString() => $"ticks={Count} p50Us={Percentile(50)} p95Us={Percentile(95)} p99Us={Percentile(99)} maxUs={Maximum} over25={Late} longestLate={Longest}";
    }
}
