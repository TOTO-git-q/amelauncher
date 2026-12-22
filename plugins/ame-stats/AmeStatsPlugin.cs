using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Ame.Api;
using Ame.Api.Unity;

namespace AmeStats
{
    public sealed class AmeStatsPlugin : IPlugin
    {
        private readonly object _trackGate = new object();
        private readonly List<RecordedNoteEvent> _activeTrackNotes = new List<RecordedNoteEvent>(2048);
        private readonly HashSet<int> _judgedNoteIndices = new HashSet<int>();
        private readonly List<Task> _pendingWrites = new List<Task>();

        private IPluginContext _host;
        private IKernelStatus _kernel;
        private INoteJudgements _judgements;
        private IVisitContext _visits;

        private PlaylogStore _store;
        private volatile bool _enabled;
        private bool _recordingGame;

        public void OnLoad(IPluginContext host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _kernel = host as IKernelStatus;
            _judgements = host as INoteJudgements;
            _visits = host as IVisitContext;
        }

        public void OnEnable()
        {
            if (_host == null) return;
            _enabled = true;

            string savesDir = ResolveSavesDirectory(_host, _kernel);
            _store = new PlaylogStore(savesDir);

            ResetTrackBuffer(recording: _host.Phase == Phase.Game);

            if (_judgements != null)
            {
                _host.Own(_judgements.OnNoteJudged(OnNoteJudged));
                _host.Own(_judgements.OnNoteCompleted(OnNoteCompleted));
                _host.Own(_judgements.OnTrackCompleted(OnTrackCompleted));
            }

            if (_visits != null)
            {
                _host.Own(_visits.OnVisit(OnVisit));
                var cur = _visits.Current;
                if (cur.Phase == Phase.MusicSelect || cur.Phase == Phase.Result)
                    TrySnapshotPlayer(cur.Phase.ToString());
            }
        }

        public void OnDisable()
        {
            _enabled = false;
            ResetTrackBuffer(recording: false);

            Task[] inflight;
            lock (_pendingWrites)
            {
                inflight = _pendingWrites.ToArray();
                _pendingWrites.Clear();
            }
            if (inflight.Length > 0)
            {
                try { Task.WaitAll(inflight, TimeSpan.FromMilliseconds(1200)); }
                catch { }
            }
            _store = null;
        }

        private void OnVisit(Visit visit, VisitChange change)
        {
            if (!_enabled) return;

            if (change == VisitChange.Ready)
            {
                if (visit.Phase == Phase.Game || visit.Phase == Phase.TrackStart)
                {
                    ResetTrackBuffer(recording: true);
                }
                else if (visit.Phase == Phase.MusicSelect || visit.Phase == Phase.Result)
                {
                    TrySnapshotPlayer(visit.Phase.ToString());
                }
            }
            else if (change == VisitChange.Released && visit.Phase == Phase.Result)
            {
                ResetTrackBuffer(recording: false);
            }
        }

        private void OnNoteJudged(NoteJudgement hit)
        {
            if (!_enabled || hit.Player != 0) return;

            lock (_trackGate)
            {
                if (!_recordingGame) _recordingGame = true;
                if (hit.NoteIndex >= 0) _judgedNoteIndices.Add(hit.NoteIndex);
                _activeTrackNotes.Add(new RecordedNoteEvent(
                    noteIndex: hit.NoteIndex,
                    chartMs: hit.ChartMs,
                    kind: hit.Kind,
                    position: hit.Position,
                    grade: hit.Grade,
                    errorMs: hit.ErrorMs,
                    isBreak: hit.IsBreak,
                    isEx: hit.IsEx,
                    adjustMs: hit.AdjustMs,
                    judgeFrames: hit.JudgeFrames,
                    timeout: hit.Grade == JudgeGrade.TooLate));
            }
        }

        private void OnNoteCompleted(NoteCompletion end)
        {
            if (!_enabled || end.Player != 0) return;

            // Record slides (which complete without OnNoteJudged) and unjudged timeout misses
            bool isSlide = end.Kind == NoteKind.Slide;
            bool isTimeoutMiss = end.Timeout || end.Grade == JudgeGrade.TooLate;
            if (!isSlide && !isTimeoutMiss) return;

            lock (_trackGate)
            {
                if (!isSlide && end.NoteIndex >= 0 && _judgedNoteIndices.Contains(end.NoteIndex))
                    return;

                if (end.NoteIndex >= 0) _judgedNoteIndices.Add(end.NoteIndex);
                double chartMs = !double.IsNaN(end.NoteChartMs) ? end.NoteChartMs : end.ChartMs;
                _activeTrackNotes.Add(new RecordedNoteEvent(
                    noteIndex: end.NoteIndex,
                    chartMs: chartMs,
                    kind: end.Kind,
                    position: end.Position,
                    grade: end.Grade,
                    errorMs: isSlide ? end.CompletionErrorMs : double.NaN,
                    isBreak: end.Kind == NoteKind.Break || end.Kind == NoteKind.BreakHoldHead,
                    isEx: end.Kind == NoteKind.ExTap,
                    adjustMs: 0f,
                    judgeFrames: 0f,
                    timeout: end.Timeout));
            }
        }

        private void OnTrackCompleted(TrackSummary summary)
        {
            if (!_enabled || summary.Player != 0 || _store == null) return;

            List<RecordedNoteEvent> capturedNotes;
            lock (_trackGate)
            {
                capturedNotes = new List<RecordedNoteEvent>(_activeTrackNotes);
                _activeTrackNotes.Clear();
                _judgedNoteIndices.Clear();
                _recordingGame = false;
            }

            DateTime nowUtc = DateTime.UtcNow;
            CapturedPlayerSnapshot playerSnap = null;
            List<RadarRecommendation> radar = null;
            try
            {
                playerSnap = PlaylogStore.CapturePlayerOnMainThread("Result", out radar);
            }
            catch (Exception e)
            {
                _host?.Log("Result snapshot capture warning: " + e.Message);
            }

            PlayOwner owner = null;
            try { owner = PlayOwner.Capture(playerSnap); }
            catch (Exception e) { _host?.Log("Result owner capture warning: " + e.Message); }

            var store = _store;
            EnqueueWrite(() =>
            {
                var analysis = StatsAnalytics.AnalyzeTrack(capturedNotes);
                store.CommitTrackAndPersist(nowUtc, summary, capturedNotes, analysis, radar, owner);
                if (playerSnap != null)
                    store.PersistSnapshotAndRadar(playerSnap, null);
            });
        }

        private void TrySnapshotPlayer(string phaseName)
        {
            if (!_enabled || _store == null) return;
            try
            {
                var snap = PlaylogStore.CapturePlayerOnMainThread(phaseName, out var radar);
                if (snap == null) return;
                var store = _store;
                EnqueueWrite(() => store.PersistSnapshotAndRadar(snap, radar));
            }
            catch (Exception e)
            {
                _host?.Log("Snapshot capture warning: " + e.Message);
            }
        }

        private void ResetTrackBuffer(bool recording)
        {
            lock (_trackGate)
            {
                _activeTrackNotes.Clear();
                _judgedNoteIndices.Clear();
                _recordingGame = recording;
            }
        }

        private void EnqueueWrite(Action work)
        {
            var host = _host;
            var task = Task.Run(() =>
            {
                try { work(); }
                catch (Exception e) { host?.Log("Playlog background write error: " + e.Message); }
            });

            lock (_pendingWrites)
            {
                _pendingWrites.RemoveAll(t => t.IsCompleted);
                _pendingWrites.Add(task);
            }
        }

        private static string ResolveSavesDirectory(IPluginContext host, IKernelStatus kernel)
        {
            if (kernel != null)
            {
                string saves = kernel.SampleTelemetry().SavesDirectory;
                if (!string.IsNullOrWhiteSpace(saves))
                    return saves;
            }
            if (host != null && !string.IsNullOrWhiteSpace(host.DataDirectory))
            {
                try { return Path.GetFullPath(Path.Combine(host.DataDirectory, "..", "..", "saves")); }
                catch { }
            }
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "saves");
        }
    }
}
