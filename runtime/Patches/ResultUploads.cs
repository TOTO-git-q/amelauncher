using System;
using System.Collections.Generic;

namespace AmeRuntime.Patches
{
    // Called on the game's main thread. Playlog receipts and profile receipts
    // have different meanings, even though they share an ordered transport.
    internal sealed class ResultUploads
    {
        private readonly Queue<Action> _pending = new Queue<Action>();
        private readonly HashSet<string> _scheduled = new HashSet<string>();
        private readonly HashSet<string> _savedLogs = new HashSet<string>();
        private Action _resume;
        private bool _busy;
        private int _generation;

        internal void Reset()
        {
            ++_generation;
            _busy = false;
            _pending.Clear();
            _scheduled.Clear();
            _savedLogs.Clear();
            _resume = null;
        }

        internal void Enqueue(int player, int track, Func<bool, Action<bool>, Action> prepare)
        {
            string key = player + ":" + track;
            if (!_scheduled.Add(key)) return;
            Prepare(false);
            Prepare(true);

            void Prepare(bool snapshot)
            {
                int generation = _generation;
                string label = $"[ScoreAutoSave] player={player} track={track} kind={(snapshot ? "profile" : "playlog")}";
                bool finished = false;
                void Finish(bool ok)
                {
                    if (finished || generation != _generation) return;
                    finished = true;
                    if (ok && !snapshot) _savedLogs.Add(key);
                    if (ok) AmeLog.Info(label + " ok=True");
                    else AmeLog.Warn(label + " ok=False; native final save still required");
                    _busy = false;
                    Pump();
                }

                try
                {
                    Action start = prepare(snapshot, Finish);
                    _pending.Enqueue(() =>
                    {
                        try { start(); }
                        catch (Exception ex) { AmeLog.Warn(label + " send failed", ex); Finish(false); }
                    });
                }
                catch (Exception ex) { AmeLog.Warn(label + " preparation failed", ex); }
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
