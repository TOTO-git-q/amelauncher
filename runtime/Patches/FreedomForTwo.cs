using System;
using System.Reflection;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Monitor;
using Monitor.ModeSelect;
using Process;
using Process.ModeSelect;
using Type = System.Type;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// FREEDOM mode for two players. The game offers it to one, because the empty cabinet is where it keeps the clock:
    /// that screen shows the time left, ends the mode when it runs out and takes the card that ends it early.
    /// </summary>
    internal static class FreedomForTwo
    {
        private static readonly AccessTools.FieldRef<GenericProcess, GenericMonitor[]> Timers = AccessTools.FieldRefAccess<GenericProcess, GenericMonitor[]>("_monitors");
        private static readonly AccessTools.FieldRef<NextTrackProcess, NextTrackMonitor[]> Tracks = AccessTools.FieldRefAccess<NextTrackProcess, NextTrackMonitor[]>("_monitors");
        private static readonly AccessTools.FieldRef<NextTrackProcess, NextTrackProcess.NextTrackMode> Next = AccessTools.FieldRefAccess<NextTrackProcess, NextTrackProcess.NextTrackMode>("_mode");

        internal static void Install(Harmony h)
        {
            void Patch(Type type, string name, string before, string after = null, Type[] args = null) =>
                h.Patch(AccessTools.DeclaredMethod(type, name, args) ?? throw new MissingMethodException(type.Name, name),
                    before == null ? null : new HarmonyMethod(typeof(FreedomForTwo), before), after == null ? null : new HarmonyMethod(typeof(FreedomForTwo), after));

            Patch(typeof(ModeSelectMonitor), nameof(ModeSelectMonitor.SetModeSelectTypeDisable), nameof(Offered));
            Patch(typeof(GenericProcess), nameof(GenericProcess.SetVisibleTimer), nameof(TimerForBoth), args: new[] { typeof(int), typeof(bool) });
            Patch(typeof(GameManager), nameof(GameManager.UpdateGameTimer), nameof(Counting), nameof(Ends));
            Patch(typeof(NextTrackProcess), nameof(NextTrackProcess.ProcessingProcess), nameof(BeforeTimeUp), nameof(TimeUpForBoth));
            Patch(typeof(PleaseWaitProcess), "FreedomModeAimeReaderUpdate", nameof(CardEndsIt));
        }

        private static bool Two
        {
            get
            {
                var users = Singleton<UserDataManager>.Instance;
                return users.GetUserData(0).IsEntry && users.GetUserData(1).IsEntry;
            }
        }

        // A new card starts with the tutorial credit, alone or not; that rule stays.
        private static bool Offered(int id)
        {
            if (id != (int)ModeSelectMonitor.ModeSelectType.ModeSelectTypeFreedom || !Two || GameManager.IsEventMode) return true;
            for (int player = 0; player < 2; player++)
                if (Singleton<UserDataManager>.Instance.GetUserData(player).UserType == UserData.UserIDType.New) return true;
            return false;
        }

        private static bool TimerForBoth(GenericProcess __instance, int monitorId, bool isVisible)
        {
            if (!GameManager.IsFreedomMode || !Two) return true;
            Timers(__instance)[monitorId].SetVisibleTimer(isVisible);
            return false;
        }

        private static void Counting(out bool __state) => __state = GameManager.IsFreedomCountDown;

        /// <summary>The clock has just run out: the track that is on is the last one.</summary>
        internal static void Ends(bool __state)
        {
            if (__state && !GameManager.IsFreedomCountDown && GameManager.IsFreedomMode) GameManager.IsFreedomTimeUp = true;
        }

        private static void BeforeTimeUp(bool ___isAddAnim, out bool __state) => __state = ___isAddAnim;

        private static void TimeUpForBoth(NextTrackProcess __instance, bool ___isAddAnim, bool __state)
        {
            if (!__state && ___isAddAnim && Next(__instance) == NextTrackProcess.NextTrackMode.FreedomTimeup && Two) Tracks(__instance)[1].PlayAnimIn();
        }

        // Parted, a card on the reader is somebody logging in, not somebody leaving.
        private static bool CardEndsIt() => !DualSide.Seeded;
    }
}
