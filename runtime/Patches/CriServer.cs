using HarmonyLib;

namespace AmeRuntime.Patches
{
    // CRI's server thread applies every sound start, stop and pause on its own tick. The game's scene asks for
    // 120 Hz, so each sound waits 0-8.3 ms past the call that started it, a different wait every time; 480 Hz
    // leaves 0-2.1 ms. Whatever keeps a stock average (MusicClock's start offset, AnswerSound's landing) adds back
    // the mean wait this removes, so the averages stay where the stock game puts them.
    internal static class CriServer
    {
        internal static float StockHz { get; private set; }
        internal static float Hz { get; private set; }

        // Mean tick wait removed against the scene's rate, in ms; 0 while the rate is unknown or unchanged.
        internal static double SavedMeanWaitMs => StockHz > 0 && Hz > 0 ? 500.0 / StockHz - 500.0 / Hz : 0;

        internal static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(CriWareInitializer), "InitializeAtom"),
                prefix: new HarmonyMethod(typeof(CriServer), nameof(Configure)));
        }

        // CriWareInitializer.InitializeAtom prefix: the config it is about to hand to CRI.
        private static void Configure(CriAtomConfig __0)
        {
            if (__0 == null) return;
            StockHz = Hz = __0.serverFrequency;
            int want = AmeRuntimeConfig.Current.Audio.CriServerHz;
            if (want > StockHz) Hz = __0.serverFrequency = want;
            AmeLog.Info(Hz == StockHz ? $"[Audio] CRI server {StockHz:0} Hz (scene rate)"
                                      : $"[Audio] CRI server {StockHz:0} -> {Hz:0} Hz");
        }
    }
}
