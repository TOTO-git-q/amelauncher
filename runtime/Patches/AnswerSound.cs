using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using DB;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Monitor.Game;
using NotesManager = Manager.NotesManager;

namespace AmeRuntime.Patches
{
    // Stock GameCtrl.UpdateCtrl reserves the answer sound on the first frame whose score time passes note + 33 ms
    // and sends it at the end of that frame; CRI starts it on its next server tick. That is 0-17 ms of frame wait
    // plus 0-8 ms of tick wait, different for every note. Here each answer is sent up to two frames early with CRI's
    // pre-delay set to the exact time left, aimed where the stock sound lands on average, so only the server-tick
    // phase is left (0-2 ms at CriServer's 480 Hz). A note this does not take is left to the stock path.
    internal static class AnswerSound
    {
        private const int AnswerCue = 88;        // the cue GameSingleCueCtrl.PlayJudgeSe sends for an answer
        private const double StockLate = 33.0;   // stock fires once score time passes note + 33 ms
        private const int Monitors = 4;

        private static FieldInfo _noteMng, _noteRoot, _ansVolume, _stopwatch, _startGap, _isPlaying;
        private static bool _on;
        private static double _pendingDelay = -1;
        private static readonly HashSet<CriAtomExPlayer> Delayed = new HashSet<CriAtomExPlayer>();
        [PerSide] private static double[] LastSent = new double[Monitors];
        [PerSide] private static double _frameMs, _procMs, _delaySum;
        [PerSide] private static int _sent, _merged, _late;

        internal static void Install(Harmony h)
        {
            if (!AmeRuntimeConfig.Current.Timing.AnswerOnTime) { AmeLog.Info("[Answer] stock per-frame answer sound"); return; }
            _noteMng = AccessTools.Field(typeof(GameCtrl), "NoteMng");
            _noteRoot = AccessTools.Field(typeof(GameCtrl), "_NoteRoot");
            _ansVolume = AccessTools.Field(typeof(GameSingleCueCtrl), "AnsVolume");
            _stopwatch = AccessTools.Field(typeof(NotesManager), "_stopwatch");
            _startGap = AccessTools.Field(typeof(NotesManager), "_msecStartGap");
            _isPlaying = AccessTools.Field(typeof(NotesManager), "_isPlaying");
            if (_noteMng == null || _noteRoot == null || _ansVolume == null || _stopwatch == null || _startGap == null || _isPlaying == null)
            {
                AmeLog.Info("[Answer] game fields not found, stock answer sound kept");
                return;
            }
            // The delay hook first: without it an early send would sound early.
            h.Patch(AccessTools.Method(typeof(SoundCtrl), "Play"),
                transpiler: new HarmonyMethod(typeof(AnswerSound), nameof(HookStart)));
            h.Patch(AccessTools.Method(typeof(GameCtrl), "UpdateCtrl"),
                prefix: new HarmonyMethod(typeof(AnswerSound), nameof(Schedule)));
            _on = true;
            AmeLog.Info("[Answer] answer sound sent ahead with CRI pre-delay");
        }

        // SoundCtrl.Play: BeforeStart(player) runs right before its one CriAtomExPlayer.Start.
        private static IEnumerable<CodeInstruction> HookStart(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo start = AccessTools.Method(typeof(CriAtomExPlayer), nameof(CriAtomExPlayer.Start), System.Type.EmptyTypes);
            MethodInfo hook = AccessTools.Method(typeof(AnswerSound), nameof(BeforeStart));
            int matches = 0;
            foreach (var ins in instructions)
            {
                if (ins.Calls(start))
                {
                    matches++;
                    var dup = new CodeInstruction(OpCodes.Dup);
                    dup.labels.AddRange(ins.labels);
                    dup.blocks.AddRange(ins.blocks);
                    ins.labels.Clear();
                    ins.blocks.Clear();
                    yield return dup;
                    yield return new CodeInstruction(OpCodes.Call, hook);
                }
                yield return ins;
            }
            if (matches != 1) throw new NotSupportedException($"SoundCtrl.Play has {matches} CRI start calls, expected 1");
        }

        // Pre-delay is a player parameter: it stays on that player until set again.
        private static void BeforeStart(CriAtomExPlayer player)
        {
            try
            {
                if (_pendingDelay >= 0)
                {
                    player.SetPreDelayTime((float)_pendingDelay);
                    Delayed.Add(player);
                    _pendingDelay = -1;
                }
                else if (Delayed.Count > 0 && Delayed.Remove(player)) player.SetPreDelayTime(0f);
            }
            catch (Exception ex) { _pendingDelay = -1; _on = false; AmeLog.Warn("[Answer] pre-delay failed; stock answer sound from here", ex); }
        }

        internal static void Begin()
        {
            _frameMs = 1000.0 / 60;
            _procMs = 0;
            _sent = _merged = _late = 0;
            _delaySum = 0;
            for (int i = 0; i < Monitors; i++) LastSent[i] = double.MinValue;
        }

        internal static void End()
        {
            if (_sent + _merged == 0) return;
            AmeLog.Info($"[Answer] sent {_sent} ahead (mean pre-delay {(_sent > 0 ? _delaySum / _sent : 0):0.0} ms, {_late} late), " +
                        $"merged {_merged}; landing +{Landing():0.0} ms past note+33 (frame {_frameMs:0.0}, cri saves {CriServer.SavedMeanWaitMs:0.0})");
        }

        // Where the stock sound lands on average, past note + 33 ms: half a frame of waiting for the frame that sees
        // it, the time from that frame's timer read to its send, and the CRI tick wait this rate no longer has.
        private static double Landing() => _frameMs / 2 + _procMs + CriServer.SavedMeanWaitMs + AmeRuntimeConfig.Current.Gameplay.AnswerSoundOffsetMs;

        // The score time at this instant, by NotesManager.UpdateTimer's own formula.
        private static double ScoreNow()
        {
            var watch = (Stopwatch)_stopwatch.GetValue(null);
            if (watch == null) return NotesManager.GetCurrentMsec();
            return (float)(watch.ElapsedTicks / (double)Stopwatch.Frequency * 1000.0) + (float)_startGap.GetValue(null);
        }

        // GameCtrl.UpdateCtrl prefix: answers due within the next two frames are sent now and flagged, so the
        // stock loop that follows passes over them.
        private static void Schedule(GameCtrl __instance)
        {
            if (!_on) return;
            try
            {
                if (!(bool)_isPlaying.GetValue(null)) return;
                var root = (UnityEngine.GameObject)_noteRoot.GetValue(__instance);
                if (root == null || !root.activeSelf) return;
                var play = Singleton<GamePlayManager>.Instance;
                if (play.IsPauseGame()) return;
                int mon = __instance.MonitorIndex;
                if (mon < 0 || mon >= Monitors) return;
                var score = play.GetGameScore(mon, -1);
                if (score == null || score.IsTrackSkip) return;
                var volumes = (OptionVolumeAnswerSoundID[])_ansVolume.GetValue(Singleton<GameSingleCueCtrl>.Instance);
                if (volumes == null || volumes[mon] == 0) return;   // answer sound off: stock sends nothing either

                double cur = NotesManager.GetCurrentMsec(), now = ScoreNow(), step = NotesManager.GetAddMSec();
                if (step > 0 && step < 100) _frameMs += (step - _frameMs) * 0.05;
                double proc = now - cur;
                if (proc >= 0 && proc < 50) _procMs += (proc - _procMs) * 0.05;
                double landing = Landing(), lead = Math.Max(landing, 0) + 2 * _frameMs;

                var notes = ((NotesManager)_noteMng.GetValue(__instance)).getReader().GetNoteList();
                foreach (var note in notes)
                {
                    if (note == null || note.type.isAllSlide()) continue;
                    if (!note.playAnsSoundHead)
                    {
                        double due = note.time.msec + StockLate + landing;
                        if (due - now <= lead) { note.playAnsSoundHead = true; Send(mon, due, volumes[mon]); }
                    }
                    if (note.type.isHold() && !note.playAnsSoundTail)
                    {
                        double due = note.end.msec + StockLate + landing;
                        if (due - now <= lead) { note.playAnsSoundTail = true; Send(mon, due, volumes[mon]); }
                    }
                }
            }
            catch (Exception ex) { _on = false; AmeLog.Warn("[Answer] scheduling stopped; stock answer sound from here", ex); }
        }

        // Answers closer together than a frame are one sound, as the stock once-a-frame send makes them.
        private static void Send(int mon, double due, OptionVolumeAnswerSoundID volume)
        {
            if (Math.Abs(due - LastSent[mon]) < _frameMs) { _merged++; return; }
            LastSent[mon] = due;
            double delay = due - ScoreNow();
            if (delay < 0) { _late++; delay = 0; }
            _pendingDelay = delay;
            try { SoundManager.PlayGameSE((Mai2.Mai2Cue.Cue)AnswerCue, mon, OptionVolumeAnswerSoundIDEnum.GetValue(volume)); }
            finally { _pendingDelay = -1; }
            _sent++;
            _delaySum += delay;
        }
    }
}
