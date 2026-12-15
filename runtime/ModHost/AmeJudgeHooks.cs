using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Ame.Api.Unity;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Monitor;
using Process;
using UnityEngine;
using Type = System.Type;
using JudgeGrade = Ame.Api.Unity.JudgeGrade;
using static NoteJudge;

namespace AmeRuntime.ModHost
{
    internal static class AmeJudgeHooks
    {
        internal static readonly EventSlot<Action<NoteJudgement>> Judged = new EventSlot<Action<NoteJudgement>>();
        internal static readonly EventSlot<Action<NoteCompletion>> Completed = new EventSlot<Action<NoteCompletion>>();
        internal static readonly EventSlot<Action<TrackSummary>> TrackDone = new EventSlot<Action<TrackSummary>>();

        private static bool _installed;
        private static readonly ConditionalWeakTable<TouchHoldC, object> ReportedTouchHolds =
            new ConditionalWeakTable<TouchHoldC, object>();
        private static readonly object Marker = new object();
        private static readonly string[] BtnLabels = { "1", "2", "3", "4", "5", "6", "7", "8" };

        private static Func<NoteBase, int> _noteButton;
        private static AccessTools.FieldRef<HoldNote, bool> _holdHeadJudged;
        private static AccessTools.FieldRef<TouchHoldC, bool> _touchHoldHeadJudged;

        private static bool HasJudged => Judged.Snapshot.Length > 0;
        private static bool HasCompleted => Completed.Snapshot.Length > 0;
        private static bool HasTrackDone => TrackDone.Snapshot.Length > 0;

        internal static void Install(Harmony h)
        {
            if (_installed || h == null) return;
            _installed = true;

            try
            {
                var btnGetter = AccessTools.PropertyGetter(typeof(NoteBase), "ButtonId");
                if (btnGetter != null)
                    _noteButton = (Func<NoteBase, int>)Delegate.CreateDelegate(typeof(Func<NoteBase, int>), btnGetter);
                _holdHeadJudged = AccessTools.FieldRefAccess<HoldNote, bool>("HeadJudged");
                _touchHoldHeadJudged = AccessTools.FieldRefAccess<TouchHoldC, bool>("HeadJudged");
            }
            catch (Exception ex) { AmeLog.Warn("[JudgeHooks] Field accessor init partial", ex); }

            PatchPost(h, Declared(typeof(NoteBase), "Judge"), nameof(AfterTapOrTouchJudge));
            PatchPost(h, Declared(typeof(TouchNoteB), "Judge"), nameof(AfterTapOrTouchJudge));

            PatchPost(h, Declared(typeof(HoldNote), "JudgeHoldHead"), nameof(AfterHoldHeadJudge));
            PatchPost(h, Declared(typeof(BreakHoldNote), "JudgeHoldHead"), nameof(AfterHoldHeadJudge));
            PatchPost(h, Declared(typeof(TouchHoldC), "JudgeHoldHead"), nameof(AfterHoldHeadJudge));

            var chain = Declared(typeof(TouchHoldC), "SetTouchHoldChainPlayResult", typeof(bool));
            if (chain != null)
            {
                try
                {
                    h.Patch(chain,
                        prefix: new HarmonyMethod(typeof(AmeJudgeHooks), nameof(BeforeTouchHoldChain)),
                        postfix: new HarmonyMethod(typeof(AmeJudgeHooks), nameof(AfterTouchHoldChain)));
                }
                catch (Exception ex) { AmeLog.Warn("[JudgeHooks] TouchHoldChain patch", ex); }
            }

            var thInit = Declared(typeof(TouchHoldC), nameof(TouchHoldC.Initialize), typeof(NoteData));
            if (thInit != null)
            {
                try { h.Patch(thInit, prefix: new HarmonyMethod(typeof(AmeJudgeHooks), nameof(BeforeTouchHoldInit))); }
                catch (Exception ex) { AmeLog.Warn("[JudgeHooks] TouchHoldInit patch", ex); }
            }

            foreach (var t in new[] { typeof(NoteBase), typeof(BreakNote), typeof(HoldNote), typeof(BreakHoldNote), typeof(TouchNoteB), typeof(TouchHoldC) })
                PatchPost(h, Declared(t, "EndNote"), nameof(AfterEndNote));

            PatchPost(h, Declared(typeof(SlideRoot), "SetPlayResult"), nameof(AfterSlideResult));
            PatchPost(h, Declared(typeof(ResultProcess), "OnStart"), nameof(AfterResultStart));
            AmeLog.Info("[AmeJudgeHooks] Installed single-source judgement/completion/result hooks.");
        }

        private static MethodInfo Declared(Type t, string name, params Type[] args) =>
            args == null || args.Length == 0
                ? t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                : t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, args, null);

        private static void PatchPost(Harmony h, MethodInfo target, string hook)
        {
            if (target == null) return;
            try
            {
                var hm = new HarmonyMethod(typeof(AmeJudgeHooks), hook) { priority = Priority.Last };
                h.Patch(target, postfix: hm);
            }
            catch (Exception ex) { AmeLog.Warn($"[JudgeHooks] Patch {target.DeclaringType?.Name}.{target.Name}", ex); }
        }

        private static JudgeGrade MapGrade(ETiming timing)
        {
            switch (timing)
            {
                case ETiming.TooFast: return JudgeGrade.TooFast;
                case ETiming.FastGood: return JudgeGrade.FastGood;
                case ETiming.FastGreat3rd: return JudgeGrade.FastGreat3rd;
                case ETiming.FastGreat2nd: return JudgeGrade.FastGreat2nd;
                case ETiming.FastGreat: return JudgeGrade.FastGreat;
                case ETiming.FastPerfect2nd: return JudgeGrade.FastPerfect2nd;
                case ETiming.FastPerfect: return JudgeGrade.FastPerfect;
                case ETiming.Critical: return JudgeGrade.Critical;
                case ETiming.LatePerfect: return JudgeGrade.LatePerfect;
                case ETiming.LatePerfect2nd: return JudgeGrade.LatePerfect2nd;
                case ETiming.LateGreat: return JudgeGrade.LateGreat;
                case ETiming.LateGreat2nd: return JudgeGrade.LateGreat2nd;
                case ETiming.LateGreat3rd: return JudgeGrade.LateGreat3rd;
                case ETiming.LateGood: return JudgeGrade.LateGood;
                case ETiming.TooLate: return JudgeGrade.TooLate;
                default: return JudgeGrade.None;
            }
        }

        private static NoteKind Classify(NoteBase note)
        {
            if (note is BreakHoldNote) return NoteKind.BreakHoldHead;
            if (note is HoldNote) return NoteKind.HoldHead;
            if (note is TouchHoldC) return NoteKind.TouchHoldHead;
            if (note is TouchNoteB) return NoteKind.Touch;
            if (note is BreakNote) return NoteKind.Break;
            return note.ExNote ? NoteKind.ExTap : NoteKind.Tap;
        }

        private static void GetWindow(EJudgeType type, out float lowMs, out float highMs)
        {
            switch (type)
            {
                case EJudgeType.Touch:
                    lowMs = -150f; highMs = 150f; break;
                case EJudgeType.SlideOut:
                    lowMs = -233.33f; highMs = 233.33f; break;
                case EJudgeType.Break:
                    lowMs = -100f; highMs = 100f; break;
                default:
                    lowMs = -100f; highMs = 100f; break;
            }
        }

        private static NoteData LookupChartNote(NoteBase note)
        {
            try
            {
                var list = NotesManager.Instance(note.MonitorId)?.getReader()?.GetNoteList();
                int idx = note.GetNoteIndex();
                if (list == null || idx < 0) return null;
                if (idx < list.Count && list[idx].indexNote == idx) return list[idx];
                for (int i = 0; i < list.Count; i++)
                    if (list[i].indexNote == idx) return list[i];
            }
            catch { }
            return null;
        }

        private static string FormatPosition(NoteBase note, NoteData data, out int btn)
        {
            btn = _noteButton != null ? _noteButton(note) : 0;
            string b = (uint)btn < (uint)BtnLabels.Length ? BtnLabels[btn] : "";
            if (data == null || !data.type.isTouch()) return b;
            if (data.touchArea == TouchSensorType.C) return "C";
            return data.touchArea.ToString() + b;
        }

        private static void EmitJudgement(NoteBase note, ETiming timing, float errorMs, EJudgeType type)
        {
            var subs = Judged.Snapshot;
            if (subs.Length == 0 || note == null) return;
            if (note is TouchHoldC th)
            {
                lock (ReportedTouchHolds)
                {
                    if (ReportedTouchHolds.TryGetValue(th, out _)) return;
                    ReportedTouchHolds.Add(th, Marker);
                }
            }

            var data = LookupChartNote(note);
            string pos = FormatPosition(note, data, out int btn);
            int each = data != null && data.isEach ? data.indexEach : -1;
            GetWindow(type, out float low, out float high);
            var opt = Singleton<GamePlayManager>.Instance?.GetGameScore(note.MonitorId, -1)?.UserOption;
            float adj = opt != null ? opt.GetAdjustMSec() : 0f;
            float jf = opt != null ? opt.GetJudgeTimingFrame() : 0f;
            var kind = Classify(note);
            bool isBreak = kind == NoteKind.Break || kind == NoteKind.BreakHoldHead;

            var ev = new NoteJudgement(note.MonitorId, kind, MapGrade(timing), errorMs, low, high,
                NotesManager.GetCurrentMsec(), Time.frameCount, note.GetNoteIndex(), btn, pos, each,
                isBreak, note.ExNote, adj, jf);

            for (int i = 0; i < subs.Length; i++)
                subs[i](ev);
        }

        private static void AfterTapOrTouchJudge(NoteBase __instance, bool __result, ETiming ___JudgeResult,
            float ___JudgeTimingDiffMsec, EJudgeType ___JudgeType)
        {
            if (__result && HasJudged)
                EmitJudgement(__instance, ___JudgeResult, ___JudgeTimingDiffMsec, ___JudgeType);
        }

        private static void AfterHoldHeadJudge(NoteBase __instance, bool __result, ETiming ___JudgeHeadResult,
            float ___JudgeTimingDiffMsec, EJudgeType ___JudgeType)
        {
            if (__result && HasJudged)
                EmitJudgement(__instance, ___JudgeHeadResult, ___JudgeTimingDiffMsec, ___JudgeType);
        }

        private static void BeforeTouchHoldChain(bool ___HeadJudged, out bool __state) => __state = !___HeadJudged;

        private static void AfterTouchHoldChain(TouchHoldC __instance, bool __state, bool ___HeadJudged,
            ETiming ___JudgeHeadResult, float ___JudgeTimingDiffMsec, EJudgeType ___JudgeType)
        {
            if (__state && ___HeadJudged && HasJudged)
                EmitJudgement(__instance, ___JudgeHeadResult, ___JudgeTimingDiffMsec, ___JudgeType);
        }

        private static void BeforeTouchHoldInit(TouchHoldC __instance)
        {
            if (__instance == null) return;
            lock (ReportedTouchHolds) ReportedTouchHolds.Remove(__instance);
        }

        private static void AfterEndNote(NoteBase __instance, bool __runOriginal)
        {
            var subs = Completed.Snapshot;
            if (!__runOriginal || subs.Length == 0 || __instance == null) return;
            var data = LookupChartNote(__instance);
            ETiming timing = __instance.GetJudgeResult();
            ETiming head = timing;
            if (__instance is HoldNote hold) head = hold.GetJudgeHeadResult();
            else if (__instance is BreakHoldNote bhold) head = bhold.GetJudgeHeadResult();
            else if (__instance is TouchHoldC thold) head = thold.GetJudgeHeadResult();

            bool headJudged = (__instance is HoldNote bh && _holdHeadJudged != null && _holdHeadJudged(bh)) ||
                              (__instance is TouchHoldC th && _touchHoldHeadJudged != null && _touchHoldHeadJudged(th));
            string pos = FormatPosition(__instance, data, out _);
            int each = data != null && data.isEach ? data.indexEach : -1;
            double noteMs = data != null ? data.time.msec : double.NaN;

            var ev = new NoteCompletion(__instance.MonitorId, Classify(__instance), MapGrade(timing),
                NotesManager.GetCurrentMsec(), noteMs, Time.frameCount, __instance.GetNoteIndex(),
                pos, each, headJudged, head == ETiming.TooLate, double.NaN);

            for (int i = 0; i < subs.Length; i++) subs[i](ev);
        }

        private static void AfterSlideResult(SlideRoot __instance, bool __runOriginal, NoteData ___NoteData,
            int ___NoteIndex, float ___JudgeTimingDiffMsec)
        {
            var subs = Completed.Snapshot;
            if (!__runOriginal || subs.Length == 0 || __instance == null) return;
            ETiming timing = __instance.GetJudgeResult();
            bool timeout = timing == ETiming.TooLate;
            string pos = (uint)__instance.ButtonId < (uint)BtnLabels.Length ? BtnLabels[__instance.ButtonId] : "";
            int each = ___NoteData != null && ___NoteData.isEach ? ___NoteData.indexEach : -1;
            double noteMs = ___NoteData != null ? ___NoteData.time.msec : double.NaN;
            double err = timeout || timing == ETiming.End || GameManager.IsAutoPlay() ? double.NaN : ___JudgeTimingDiffMsec;

            var ev = new NoteCompletion(__instance.MonitorId, NoteKind.Slide, MapGrade(timing),
                NotesManager.GetCurrentMsec(), noteMs, Time.frameCount, ___NoteIndex,
                pos, each, false, timeout, err);

            for (int i = 0; i < subs.Length; i++) subs[i](ev);
        }

        private static void AfterResultStart()
        {
            var subs = TrackDone.Snapshot;
            if (subs.Length == 0) return;
            try
            {
                var gpm = Singleton<GamePlayManager>.Instance;
                var score = gpm?.GetGameScore(0);
                if (score == null) return;

                int musicId = GameManager.SelectMusicID != null && GameManager.SelectMusicID.Length > 0 ? GameManager.SelectMusicID[0] : -1;
                int diff = GameManager.SelectDifficultyID != null && GameManager.SelectDifficultyID.Length > 0 ? GameManager.SelectDifficultyID[0] : 0;
                string title = "";
                int lvDec = 0;
                var md = Singleton<DataManager>.Instance?.GetMusic(musicId);
                if (md != null)
                {
                    title = md.name?.str ?? "";
                    if (md.notesData != null && (uint)diff < (uint)md.notesData.Count && md.notesData[diff] != null)
                        lvDec = md.notesData[diff].level * 10 + md.notesData[diff].levelDecimal;
                }

                uint achv = (uint)GameManager.ConvAchiveDecimalToInt(score.GetAchivement());
                uint dx = score.GetDeluxeScoreAll();
                uint maxDx = (uint)(score.SessionInfo.notesData != null ? score.SessionInfo.notesData.maxNotes * 3 : 0);
                uint combo = score.MaxCombo;
                bool auto = GameManager.IsAutoPlay();
                bool offline = string.Equals(AmeRuntimeConfig.Current.Network?.Mode, "offline", StringComparison.OrdinalIgnoreCase);

                var summary = new TrackSummary(0, musicId, diff, title, lvDec, achv, dx, maxDx, combo, auto, offline,
                    score.Fast, score.Late,
                    score.CriticalNum, score.PerfectNum, score.GreatNum, score.GoodNum, score.MissNum);

                for (int i = 0; i < subs.Length; i++) subs[i](summary);
            }
            catch (Exception ex) { AmeLog.Warn("[JudgeHooks] Result summary error", ex); }
        }
    }
}
