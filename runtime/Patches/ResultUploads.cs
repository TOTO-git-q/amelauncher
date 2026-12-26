using System;
using System.Collections.Generic;

namespace AmeRuntime.Patches
{
    // Called on the game's main thread. Playlog receipts and profile receipts
    // have different meanings, even though they share an ordered transport.
    internal sealed class ResultUploads
    {
        private readonly Queue<Action> _pending = new Queue<Action>();
        private HashSet<string> _scheduled = new HashSet<string>();
        private HashSet<string> _savedLogs = new HashSet<string>();
        private Action _resume;
        private bool _busy, _roundFailed;
        private int _generation;

        internal void Reset()
        {
            ++_generation;
            _busy = false;
            _pending.Clear();
            _scheduled = new HashSet<string>();
            _savedLogs = new HashSet<string>();
            _resume = null;
            _roundFailed = false;
            ScoreSaveTip.Hide();
        }

        /// <summary>A queue of its own for a player who goes on alone, with one record of what this credit has sent.</summary>
        internal ResultUploads Branch() => new ResultUploads { _scheduled = _scheduled, _savedLogs = _savedLogs };

        internal void Enqueue(int player, int track, Func<bool, Action<bool>, Action> prepare)
        {
            string key = player + ":" + track;
            if (!_scheduled.Add(key)) return;
            string label = $"[ScoreAutoSave] player={player} track={track} kind=";
            ScoreSaveTip.Saving("成绩保存中…", null);
            Add(label + "playlog", done => prepare(false, done), () => _savedLogs.Add(key));
            Add(label + "profile", done => prepare(true, done), null);
        }

        // A profile upload with no playlog, e.g. bests carried over from an earlier session.
        internal void EnqueueProfile(string label, string tip, string doneTip, Func<Action<bool>, Action> prepare)
        {
            ScoreSaveTip.Saving(tip, doneTip);
            Add(label, prepare, null);
        }

        private void Add(string label, Func<Action<bool>, Action> prepare, Action accepted)
        {
            int generation = _generation;
            bool finished = false;
            void Finish(bool ok)
            {
                if (finished || generation != _generation) return;
                finished = true;
                if (ok) accepted?.Invoke();
                if (ok) AmeLog.Info(label + " ok=True");
                else AmeLog.Warn(label + " ok=False; native final save still required");
                _roundFailed |= !ok;
                _busy = false;
                Pump();
                if (_busy || _pending.Count != 0) return;
                ScoreSaveTip.Settled(!_roundFailed);
                _roundFailed = false;
            }

            try
            {
                Action start = prepare(Finish);
                _pending.Enqueue(() =>
                {
                    try { start(); }
                    catch (Exception ex) { AmeLog.Warn(label + " send failed", ex); Finish(false); }
                });
            }
            catch (Exception ex)
            {
                AmeLog.Warn(label + " preparation failed", ex);
                _roundFailed = true;
                if (_busy || _pending.Count != 0) return;
                ScoreSaveTip.Settled(false);
                _roundFailed = false;
            }
        }

        internal void Pump()
        {
            if (_busy) return;
            if (_pending.Count != 0)
            {
                _busy = true;
                _pending.Dequeue()();
                return;
            }
            var resume = _resume;
            _resume = null;
            if (resume != null) resume();
        }

        internal bool WaitForPending(Action resume)
        {
            if (!_busy && _pending.Count == 0) return false;
            _resume = resume;
            return true;
        }

        internal int NextUnsent(int player, int track)
        {
            while (_savedLogs.Contains(player + ":" + track)) ++track;
            return track;
        }
    }
}
