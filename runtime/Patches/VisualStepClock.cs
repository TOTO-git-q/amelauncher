using System;

namespace AmeRuntime.Patches
{
    // Phase-correct only the spatial interpolation on the verified 60 Hz
    // path. There is no queue, prediction of inputs or replacement game clock.
    internal struct VisualStepClock
    {
        internal const double Period = 1000.0 / 60;
        internal const double MaxCorrection = 3.0;
        internal float Source, Visual;
        internal bool Continuous;
        private bool _started;

        internal float Sample(float now)
        {
            double delta=(double)now-Source;
            double expected=Visual+Period;
            double error=now-expected;
            // A late CPU sample followed by an early one is still two
            // display steps. Compare phase, not the distance between two
            // noisy samples. Acquire within the combined correction range.
            // Once locked, the next refresh must be the nearest tick. A
            // pause, seek or skipped refresh always drops the old phase.
            double window=Continuous ? Period/2 : 2*MaxCorrection;
            Continuous=_started && delta>0 && Math.Abs(error)<window;
            float value=now;
            if (Continuous)
            {
                // Follow one twelfth of the innovation. A steady 59.94 Hz
                // input trails by ~0.18 ms, independent of song length.
                double correction=Math.Max(-MaxCorrection,Math.Min(MaxCorrection,error*(11.0/12)));
                value=(float)(now-correction);
            }
            Source=now;
            Visual=value;
            _started=true;
            return value;
        }
    }
}
