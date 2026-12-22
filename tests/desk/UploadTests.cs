using System;
using System.Collections.Generic;
using System.Linq;
using AmeRuntime.Patches;
using DeskTests;

// What ResultUploads.cs needs from the runtime, kept here instead of shown on the game's screen.
namespace AmeRuntime
{
    internal static class AmeLog
    {
        internal static readonly List<string> Lines = new List<string>();
        internal static void Info(string text) => Lines.Add(text);
        internal static void Warn(string text) => Lines.Add("! " + text);
        internal static void Warn(string text, Exception ex) => Lines.Add("! " + text + ": " + ex.Message);
    }
}

namespace AmeRuntime.Patches
{
    internal static class ScoreSaveTip
    {
        internal static string Shown = "";
        private static string _done;
        private static bool _busy;                         // as in the game: the first answer to a round stays on the screen
        internal static void Saving(string text, string done) { _busy = true; Shown = text; _done = done ?? _done; }
        internal static void Settled(bool ok) { if (_busy) Shown = ok ? _done ?? "saved" : "failed"; _busy = false; _done = null; }
        internal static void Hide() { _busy = false; Shown = ""; _done = null; }
    }
}

namespace DeskTests
{
    /// <summary>The order of the uploads after each song, and what the final settlement may skip.</summary>
    internal static class UploadTests
    {
        internal static void Run()
        {
            Order();
            Broken();
            Carried();
        }

        private static void Order()
        {
            var q = new ResultUploads();
            var answers = new List<Action<bool>>();
            var started = new List<bool>();                 // true for a profile, false for a playlog
            int resumed = 0;
            void Song(int player, int track) => q.Enqueue(player, track, (profile, done) =>
            {
                answers.Add(done);
                return () => started.Add(profile);
            });

            Song(0, 0); Song(0, 0); Song(1, 0);
            Check.That(answers.Count == 4 && started.Count == 0, "both packets are frozen at once, each song only once");
            q.Pump();
            Check.That(started.Count == 1 && !started[0], "the playlog goes first");
            Check.That(q.WaitForPending(() => resumed++), "the final settlement waits");
            answers[0](true); answers[0](true);
            Check.That(started.Count == 2 && started[1] && resumed == 0, "then the profile; a second answer changes nothing");
            answers[1](false);
            Check.That(started.Count == 3 && !started[2], "a failed profile does not hold up the next song");
            answers[2](false);
            Check.That(started.Count == 4 && started[3] && resumed == 0, "nor a failed playlog its profile");
            answers[3](true);
            Check.That(resumed == 1 && !q.WaitForPending(() => resumed++), "the settlement goes on once all are answered");
            Check.That(q.NextUnsent(0, 0) == 1 && q.NextUnsent(1, 0) == 0, "and sends again exactly the playlog that failed");
            Song(0, 1); q.Pump(); answers[4](true); answers[5](true);
            Check.Same(2, q.NextUnsent(0, 0), "two songs confirmed");
            Song(0, 2); q.Pump();
            Check.That(q.WaitForPending(() => resumed++), "a third one is on its way");
            q.Reset(); Song(0, 0); q.Pump(); answers[6](true);
            Check.That(q.NextUnsent(0, 0) == 0 && started.Count == 8, "an answer from the last credit does not count for this one");
            answers[8](true); answers[9](true);
            Check.That(q.NextUnsent(0, 0) == 1 && resumed == 1, "this credit's answers do");
        }

        private static void Broken()
        {
            var q = new ResultUploads();
            int resumed = 0;
            q.Enqueue(0, 0, (profile, done) =>
            {
                if (!profile) throw new InvalidOperationException("cannot be built");
                return () => done(true);
            });
            q.Enqueue(0, 1, (profile, done) => () =>
            {
                if (profile) throw new InvalidOperationException("cannot be sent");
                done(true);
            });
            q.Pump();
            Check.That(q.NextUnsent(0, 0) == 0 && q.NextUnsent(0, 1) == 2, "a packet that breaks counts as not sent, the others still go");
            Check.That(!q.WaitForPending(() => resumed++), "and nothing is left waiting");
            Check.Same("failed", ScoreSaveTip.Shown, "the player is told");
        }

        /// <summary>Bests made on other channels go as one profile, before the first song of the credit.</summary>
        private static void Carried()
        {
            var q = new ResultUploads();
            q.Reset();
            AmeRuntime.AmeLog.Lines.Clear();
            Action<bool> answer = null;
            var order = new List<string>();
            q.EnqueueProfile("[ScoreLedger] carried=2 kind=profile", "补传 2 首新高中…", "已补传 2 首新高", done => { answer = done; return () => order.Add("carried"); });
            Check.Same("补传 2 首新高中…", ScoreSaveTip.Shown, "the player sees what is being sent");
            q.Pump();
            q.Enqueue(0, 0, (profile, done) => () => { order.Add(profile ? "profile" : "playlog"); done(true); });
            q.Pump();
            Check.Same("carried", string.Join(" ", order), "the first song waits for the carried bests");
            answer(true);
            Check.Same("carried playlog profile", string.Join(" ", order), "then goes by itself");
            Check.That(AmeRuntime.AmeLog.Lines.Contains("[ScoreLedger] carried=2 kind=profile ok=True"), "the log names the answer");
            Check.Same("已补传 2 首新高", ScoreSaveTip.Shown, "and the player sees that it arrived");
            Check.Same(1, q.NextUnsent(0, 0), "a carried profile is no playlog");

            q.Reset();
            q.EnqueueProfile("[ScoreLedger] carried=1 kind=profile", "…", "…", done => { answer = done; return () => { }; });
            q.Pump();
            var stale = answer;
            q.Reset();
            stale(true);
            Check.That(!q.WaitForPending(() => { }) && AmeRuntime.AmeLog.Lines.Count(l => l.Contains("carried=1")) == 0, "an answer after the credit ended is not taken for a receipt");
        }
    }
}
