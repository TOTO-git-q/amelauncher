using System;
using System.Reflection;
using HarmonyLib;
using Manager;
using Monitor.MusicSelect.ChainList;
using Process;
using UnityEngine;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// Displays exact chart constant decimal (e.g. 14.8) on song cards during MusicSelect.
    /// </summary>
    internal static class ChartDecimal
    {
        private static readonly FieldInfo SelectProcessField = typeof(MusicSelectDaisyChainList).GetField("SelectProcess", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo MonitorIndexField = typeof(MusicSelectDaisyChainList).GetField("MonitorIndex", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo DigitLevelField = typeof(MusicChainCardObejct).GetField("_digitLevel", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo DoubleDigitLevelField = typeof(MusicChainCardObejct).GetField("_doubleDigitLevel", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static void Install(Harmony h)
        {
            if (!AmeRuntimeConfig.Current.Gameplay.LevelDecimal) return;
            try
            {
                var setChain = AccessTools.Method(typeof(MusicSelectChainList), nameof(MusicSelectChainList.SetChainData));
                if (setChain != null)
                    h.Patch(setChain, postfix: new HarmonyMethod(typeof(ChartDecimal), nameof(SetChainDataPostfix)));
                AmeLog.Info("ChartDecimal installed.");
            }
            catch (Exception ex) { AmeLog.Warn("[ChartDecimal] Install error", ex); }
        }

        private static void SetChainDataPostfix(MusicSelectChainList __instance, MusicChainCardObejct card, int index, int difficulty)
        {
            try
            {
                if (card == null || SelectProcessField == null) return;
                var process = SelectProcessField.GetValue(__instance) as IMusicSelectProcess;
                var combined = process?.GetCombineMusic(index);
                if (combined == null) return;
                int id = combined.GetID(process.ScoreType);
                if (id == 2 || id == 3) return;
                var music = combined.musicSelectData[(int)process.ScoreType];
                if (music == null || music.ScoreData == null) return;
                if (difficulty < 0 && MonitorIndexField != null)
                {
                    int mon = (int)MonitorIndexField.GetValue(__instance);
                    difficulty = process.IsExtraFolder(index) ? music.Difficulty
                        : (process.IsLevelTab(index) ? process.GetDifficultyByLevel(index) : process.GetCurrentDifficulty(mon));
                }
                if (!process.IsRemasterEnable(index) && difficulty == 4) difficulty--;
                if (difficulty < 0 || difficulty >= music.ScoreData.Count) return;
                var notes = music.ScoreData[difficulty];
                if (notes == null || notes.level <= 0) return;

                string text = notes.level + "." + notes.levelDecimal;
                var counter = (notes.level >= 10 ? DoubleDigitLevelField : DigitLevelField)?.GetValue(card) as SpriteCounter;
                if (counter != null)
                    counter.ChangeText(text.PadLeft(4));
            }
            catch { }
        }
    }
}
