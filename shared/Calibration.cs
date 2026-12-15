using System;
#if !AME_DESKTOP
using AmeRuntime;
#endif

namespace Ame.Packages
{
    // Session-only deltas. No raw device name, serial, global configuration
    // or credentials cross this boundary.
    internal sealed class Calibration
    {
        [JsonKey("adjust")] public float adjust {get;set;}=float.NaN;
        [JsonKey("judge")] public float judge {get;set;}=float.NaN;
        [JsonKey("touch")] public float touch {get;set;}=float.NaN;
        internal bool Valid => Math.Abs(adjust)<=12 && Math.Abs(judge)<=12 && Math.Abs(touch)<=200;
    }
}
