using System;
using System.Collections.Generic;

namespace AmeHud
{
    /// <summary>
    /// Per-track timing distribution: Tukey biweight M-estimate of location, MAD x 1.4826 robust spread,
    /// and Silverman Gaussian kernel density over +-150ms at 1ms resolution. Zero allocations on Compute() once warmed.
    /// </summary>
    internal sealed class OffsetStats
    {
        public const int RangeMs = 150;
        public const int Bins = 2 * RangeMs + 1;
        private const int MaxKernelRadius = 75;

        private readonly List<float> _xs = new List<float>(2048);
        private float[] _sorted = new float[0];
        private float[] _dev = new float[0];
        private readonly float[] _hist = new float[Bins];
        private readonly float[] _kernel = new float[MaxKernelRadius + 1];
        private float _kernelH = -1f;
        private int _kernelRadius;

        public readonly float[] Density = new float[Bins];

        public int Count => _xs.Count;
        public float Centre { get; private set; }
        public float Spread { get; private set; }
        public float Bandwidth { get; private set; }
        public float DensityMax { get; private set; }
        public int Early { get; private set; }
        public int Late { get; private set; }
        public bool Dirty { get; private set; }

        public static readonly OffsetStats[] Live = { new OffsetStats(), new OffsetStats() };
        public static readonly OffsetStats[] Finished = { null, null };

        public void Add(float ms)
        {
            if (float.IsNaN(ms) || float.IsInfinity(ms)) return;
            _xs.Add(ms);
            Dirty = true;
        }

        public void Clear()
        {
            _xs.Clear();
            Array.Clear(Density, 0, Bins);
            Centre = Spread = Bandwidth = DensityMax = 0f;
            Early = Late = 0;
            Dirty = false;
        }

        public OffsetStats Copy()
        {
            var c = new OffsetStats();
            c._xs.AddRange(_xs);
            c.Compute();
            return c;
        }

        public void Compute()
        {
            Dirty = false;
            int n = _xs.Count;
            if (n == 0) { Clear(); return; }
            if (_sorted.Length < n) _sorted = new float[Math.Max(n, _sorted.Length * 2)];
            _xs.CopyTo(_sorted);
            Array.Sort(_sorted, 0, n);

            float median = Quantile(0.5f, n);
            if (_dev.Length < n) _dev = new float[_sorted.Length];
            for (int i = 0; i < n; i++) _dev[i] = Math.Abs(_sorted[i] - median);
            Array.Sort(_dev, 0, n);
            float mad = (n % 2 == 1) ? _dev[n / 2] : 0.5f * (_dev[n / 2 - 1] + _dev[n / 2]);
            float scale = Math.Max(mad * 1.4826f, 1f);
            Spread = mad * 1.4826f;
            Centre = Biweight(median, scale, n);

            const float frame = 16.666666f;
            int early = 0, late = 0;
            for (int i = 0; i < n; i++)
            {
                if (_sorted[i] < -frame) early++;
                else if (_sorted[i] > frame) late++;
            }
            Early = early;
            Late = late;

            double mean = 0, sq = 0;
            for (int i = 0; i < n; i++) mean += _sorted[i];
            mean /= n;
            for (int i = 0; i < n; i++) sq += (_sorted[i] - mean) * (_sorted[i] - mean);
            double sd = n > 1 ? Math.Sqrt(sq / (n - 1)) : 10.0;
            double iqr = Quantile(0.75f, n) - Quantile(0.25f, n);
            double a = iqr > 0 ? Math.Min(sd, iqr / 1.34) : sd;
            double h = 0.9 * Math.Max(a, 1.0) * Math.Pow(n, -0.2);
            h = Math.Max(6.0, Math.Min(h, 25.0));
            Bandwidth = (float)h;

            Array.Clear(_hist, 0, Bins);
            int minBin = Bins, maxBin = -1;
            for (int i = 0; i < n; i++)
            {
                int b = (int)Math.Round(_sorted[i]) + RangeMs;
                if (b < 0) b = 0; else if (b >= Bins) b = Bins - 1;
                _hist[b] += 1f;
                if (b < minBin) minBin = b;
                if (b > maxBin) maxBin = b;
            }

            int radius = BuildKernel((float)h);
            Array.Clear(Density, 0, Bins);
            for (int b = minBin; b <= maxBin; b++)
            {
                float count = _hist[b];
                if (count == 0f) continue;
                Density[b] += count * _kernel[0];
                int lo = Math.Max(0, b - radius);
                int hi = Math.Min(Bins - 1, b + radius);
                for (int dst = lo; dst < b; dst++)
                    Density[dst] += count * _kernel[b - dst];
                for (int dst = b + 1; dst <= hi; dst++)
                    Density[dst] += count * _kernel[dst - b];
            }

            float max = 0f;
            for (int b = 0; b < Bins; b++)
            {
                float v = Density[b];
                if (v > max) max = v;
            }
            DensityMax = max;
        }

        private int BuildKernel(float h)
        {
            if (_kernelRadius > 0 && Math.Abs(h - _kernelH) < 0.05f) return _kernelRadius;
            int radius = Math.Min(MaxKernelRadius, (int)Math.Ceiling(3.0 * h));
            double invTwoH2 = 1.0 / (2.0 * h * h);
            double sum = 1.0;
            _kernel[0] = 1f;
            for (int d = 1; d <= radius; d++)
            {
                double w = Math.Exp(-(d * d) * invTwoH2);
                _kernel[d] = (float)w;
                sum += 2.0 * w;
            }
            float invSum = (float)(1.0 / sum);
            for (int d = 0; d <= radius; d++) _kernel[d] *= invSum;
            _kernelH = h;
            _kernelRadius = radius;
            return radius;
        }

        private float Quantile(float q, int n)
        {
            float pos = q * (n - 1);
            int lo = (int)Math.Floor(pos), hi = Math.Min(lo + 1, n - 1);
            return _sorted[lo] + (pos - lo) * (_sorted[hi] - _sorted[lo]);
        }

        private float Biweight(float start, float scale, int n)
        {
            const double c = 4.685;
            double m = start;
            for (int it = 0; it < 30; it++)
            {
                double sw = 0, swx = 0;
                for (int i = 0; i < n; i++)
                {
                    double u = (_sorted[i] - m) / (c * scale);
                    if (u <= -1 || u >= 1) continue;
                    double w = (1 - u * u) * (1 - u * u);
                    sw += w;
                    swx += w * _sorted[i];
                }
                if (sw <= 0) break;
                double next = swx / sw;
                if (Math.Abs(next - m) < 0.01) { m = next; break; }
                m = next;
            }
            return (float)m;
        }
    }
}
