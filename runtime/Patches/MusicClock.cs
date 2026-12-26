using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MAI2.Util;
using Manager;
using NotesManager = Manager.NotesManager;

namespace AmeRuntime.Patches
{
    // The score clock is a stopwatch started by StartPlay(0). The music is a prepared CRI voice unpaused on the first
    // 60 Hz frame after 91 ms, and CRI applies that unpause on its own server tick (the scene sets 120 Hz; see
    // CriServer), so each song starts 0-8 ms apart from the last; a pause, or an audio dropout during a hitch, moves the two apart again. Nothing in the stock game
    // ever lines them up.
    //
    // The hold: SoundCtrl's own InitParam switch (unused by the stock build) creates the music player with CRI's
    // audio-synced timer. From the first audible frame, offset = score time - music time is held at this machine's
    // average stock start offset for the whole song: small drifts are slewed out, a jump after a dropout or pause is
    // stepped out at once. Judgement and drawing both read the score clock, so both follow what is heard.
    internal static class MusicClock
    {
        private const int Windows = 900;            // one-second windows, 15 minutes
        private const int MaxStalls = 32;
        private const int Recent = 15;              // frames in the median that steers the hold
        private const double Deadband = 2.0, SlewPerFrame = 0.25, StepAbove = 15.0, GiveUpAbove = 150.0;
        private const double MinStart = 40.0, MaxStart = 250.0;
        private static readonly double Ms = 1000.0 / Stopwatch.Frequency;

        private static FieldInfo _players, _lastPlayBack, _isPlaying, _startGap, _curMsec;
        private static bool _canHold;
        private static readonly double[] Scratch = new double[Recent];
        // one song's worth
        [PerSide] private static CriAtomExPlayback _playback;
        [PerSide] private static bool _armed, _started, _songHold, _holding;
        [PerSide] private static long _armQpc, _firstQpc, _lastQpc;
        [PerSide] private static double _startLagMs, _firstOffset, _target, _natural, _slewed;
        [PerSide] private static int _frames, _stalls, _lastWindow, _steps, _recentCount;
        [PerSide] private static string _holdNote;
        [PerSide] private static double[] RecentOffsets = new double[Recent];
        [PerSide] private static float[] Low = new float[Windows], High = new float[Windows], SyncSum = new float[Windows];
        [PerSide] private static int[] Count = new int[Windows], SyncCount = new int[Windows];
        [PerSide] private static float[] StallAt = new float[MaxStalls], StallMs = new float[MaxStalls];
        private static MusicStartStore _store;

        internal static void Install(Harmony h)
        {
            _players = AccessTools.Field(typeof(SoundCtrl), "_players");
            var playerObj = typeof(SoundCtrl).GetNestedType("PlayerObj", BindingFlags.NonPublic);
            _lastPlayBack = playerObj == null ? null : AccessTools.Field(playerObj, "LastPlayBack");
            _isPlaying = AccessTools.Field(typeof(NotesManager), "_isPlaying");
            _startGap = AccessTools.Field(typeof(NotesManager), "_msecStartGap");
            _curMsec = AccessTools.Field(typeof(NotesManager), "_curMSec");
            if (_players == null || _lastPlayBack == null) { AmeLog.Info("[Music] CRI player fields not found, music clock not measured"); return; }
            h.Patch(AccessTools.Method(typeof(SoundManager), nameof(SoundManager.StartMusic)),
                postfix: new HarmonyMethod(typeof(MusicClock), nameof(Arm)));
            // First among the timer's postfixes, so everything reading the score clock this frame sees the held value.
            h.Patch(AccessTools.DeclaredMethod(typeof(NotesManager), nameof(NotesManager.UpdateTimer), System.Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(MusicClock), nameof(Sample)) { priority = Priority.First });

            if (!AmeRuntimeConfig.Current.Timing.MusicLock || _isPlaying == null || _startGap == null || _curMsec == null)
            {
                AmeLog.Info("[Music] score clock runs free (stock); music offset measured only");
                return;
            }
            h.Patch(AccessTools.Method(typeof(SoundCtrl), "Initialize"),
                prefix: new HarmonyMethod(typeof(MusicClock), nameof(UseAudioSyncedTimer)));
            _store = new MusicStartStore(System.IO.Path.Combine(Boot.RootDir ?? "", "saves", "music-sync.json"));
            AmeLog.Info($"[Music] score clock held to the music ({_store.Describe()})");
        }

        // SoundCtrl.Initialize prefix: the music player is created with CRI's audio-synced timer.
        private static void UseAudioSyncedTimer(object __0)
        {
            try
            {
                foreach (int voice in SideSound.MusicVoices)
                    AccessTools.Method(__0.GetType(), "AddUseSyncTimerPlayerID").Invoke(__0, new object[] { voice });
                _canHold = true;
                AmeLog.Info("[Music] music player created with CRI's audio-synced timer");
            }
            catch (Exception ex) { AmeLog.Warn("[Music] audio-synced timer not enabled; score clock runs free", ex); }
        }

        internal static void Begin()
        {
            _armed = _started = _holding = false;
            _frames = _stalls = _steps = _recentCount = 0;
            _slewed = 0;
            _holdNote = null;
            _lastWindow = -1;
            Array.Clear(Count, 0, Windows);
            Array.Clear(SyncCount, 0, Windows);
            Array.Clear(SyncSum, 0, Windows);
        }

        // StartMusic postfix. Only the play's own start counts: the score clock is already running then
        // (StartPlay came at least 91 ms earlier); movie track starts and attract screens call it too.
        private static void Arm()
        {
            try
            {
                if (_isPlaying != null && !(bool)_isPlaying.GetValue(null)) return;
                var players = _players.GetValue(Singleton<SoundCtrl>.Instance) as IDictionary;
                int voice = SideSound.MusicVoice;
                object player = players != null && players.Contains(voice) ? players[voice] : null;
                if (player == null) return;
                _playback = (CriAtomExPlayback)_lastPlayBack.GetValue(player);
                _armQpc = Stopwatch.GetTimestamp();
                _armed = true;
                _started = _holding = false;
                _songHold = _canHold;
                _recentCount = 0;
            }
            catch (Exception ex) { _armed = false; AmeLog.Warn("[Music] playback unavailable", ex); }
        }

        // NotesManager.UpdateTimer postfix: GetCurrentMsec is this frame's score time.
        // A failure here must never reach the game's timer update: stop for this song.
        private static void Sample()
        {
            if (!_armed) return;
            try
            {
                long audio = _playback.GetTimeSyncedWithAudio();
                if (_songHold) Hold(audio);
                Measure(audio);
            }
            catch (Exception ex) { _armed = false; AmeLog.Warn("[Music] stopped for this song", ex); }
        }

        private static void Hold(long audio)
        {
            if (Singleton<GamePlayManager>.Instance.IsPauseGame() || NotesManager.GetAddMSec() <= 0f) return;
            if (audio <= 0)
            {
                if (!_holding && (Stopwatch.GetTimestamp() - _armQpc) * Ms > 3000)
                {
                    _canHold = _songHold = false;
                    AmeLog.Warn("[Music] no audio-synced time 3 s after the music started; score clock runs free this session");
                }
                return;
            }
            double offset = NotesManager.GetCurrentMsec() - audio;
            if (!_holding)
            {
                if (offset < MinStart || offset > MaxStart) { StopHold($"start offset {offset:0.0} ms is outside {MinStart}-{MaxStart}"); return; }
                _holding = true;
                // Where the stock game would have started: CriServer's faster ticks start the music sooner on average.
                _natural = offset + CriServer.SavedMeanWaitMs;
                _target = _store.Songs == 0 ? _natural : _store.Mean;
                Shift(offset - _target);
                _holdNote = $"start {offset:0.0} -> {_target:0.0} ms";
                return;
            }

            RecentOffsets[_recentCount++ % Recent] = offset;
            if (_recentCount < Recent) return;
            Array.Copy(RecentOffsets, Scratch, Recent);
            Array.Sort(Scratch);
            double error = Scratch[Recent / 2] - _target, size = Math.Abs(error);
            if (size > GiveUpAbove) { StopHold($"music and score clock {error:0} ms apart at {audio / 1000.0:0.0} s"); return; }
            if (size > StepAbove)
            {
                Shift(error);
                _steps++;
                AmeLog.Info($"[Music] re-held at {audio / 1000.0:0.0} s: score clock moved {-error:+0.0;-0.0} ms to the music");
                return;
            }
            if (size <= Deadband) return;
            double step = Math.Sign(error) * Math.Min(size, SlewPerFrame);
            Shift(step);
            _slewed += Math.Abs(step);
        }

        // Moves the score clock by -delta from this frame on; the recent offsets move with it.
        private static void Shift(double delta)
        {
            if (delta == 0) return;
            _startGap.SetValue(null, (float)_startGap.GetValue(null) - (float)delta);
            _curMsec.SetValue(null, NotesManager.GetCurrentMsec() - (float)delta);
            for (int i = 0; i < Recent; i++) RecentOffsets[i] -= delta;
        }

        private static void StopHold(string why)
        {
            _songHold = false;
            AmeLog.Warn("[Music] hold off for this song: " + why);
        }

        private static void Measure(long synced)
        {
            long now = Stopwatch.GetTimestamp();
            if (!_playback.GetNumPlayedSamples(out long samples, out int rate) || rate <= 0 || samples <= 0) return;
            double note = NotesManager.GetCurrentMsec();
            double played = samples * 1000.0 / rate;
            double offset = note - played;
            FrameEvents.MusicClock((long)Math.Round(played * 1000), synced < 0 ? -1 : synced * 1000);
            if (!_started)
            {
                _started = true;
                _firstQpc = _lastQpc = now;
                _startLagMs = (now - _armQpc) * Ms;
                _firstOffset = offset;
            }
            double gap = (now - _lastQpc) * Ms;
            if (gap > 25 && _stalls < MaxStalls)
            {
                StallAt[_stalls] = (float)((_lastQpc - _firstQpc) * Ms / 1000);
                StallMs[_stalls++] = (float)gap;
            }
            _lastQpc = now;
            int w = (int)((now - _firstQpc) * Ms / 1000);
            if (w >= Windows) return;
            if (w != _lastWindow) { Low[w] = float.MaxValue; High[w] = float.MinValue; _lastWindow = w; }
            if (offset < Low[w]) Low[w] = (float)offset;
            if (offset > High[w]) High[w] = (float)offset;
            Count[w]++;
            if (synced > 0) { SyncSum[w] += (float)(note - synced); SyncCount[w]++; }
            _frames++;
        }

        // Played samples advance in CRI mixing blocks, so a frame can read up to one block behind: the lower
        // envelope of each window is the played-sample offset. The synced column is score time - audio-synced time,
        // the quantity the hold keeps flat.
        internal static void End()
        {
            if (!_armed) return;
            _armed = false;
            if (_holding)
            {
                _store.Add(_natural);
                AmeLog.Info($"[Music] hold: {_holdNote}, re-held {_steps}x, slewed {_slewed:0.0} ms; {_store.Describe()}");
            }
            if (!_started) { AmeLog.Info("[Music] no played samples observed"); return; }
            try
            {
                int last = Math.Min(_lastWindow, Windows - 1);
                var lows = new System.Collections.Generic.List<float>(last + 1);
                for (int i = 0; i <= last; i++) if (Count[i] >= 10) lows.Add(Low[i]);
                if (lows.Count == 0) return;
                var sorted = lows.ToArray();
                Array.Sort(sorted);
                float Q(float p) => sorted[Math.Min(sorted.Length - 1, (int)(p * (sorted.Length - 1) + 0.5f))];
                var series = new StringBuilder();
                for (int i = 0; i <= last; i += 10)
                {
                    float lo = float.MaxValue, sync = 0; int n = 0;
                    for (int j = i; j < Math.Min(i + 10, last + 1); j++)
                    {
                        if (Count[j] >= 10 && Low[j] < lo) lo = Low[j];
                        if (SyncCount[j] > 0) { sync += SyncSum[j] / SyncCount[j]; n++; }
                    }
                    if (lo == float.MaxValue) continue;
                    series.Append(series.Length == 0 ? "" : " ").Append(i).Append("s:").Append(lo.ToString("0.0"));
                    if (n > 0) series.Append('/').Append((sync / n).ToString("0.0"));
                }
                var stalls = new StringBuilder();
                for (int i = 0; i < _stalls; i++)
                    stalls.Append(i == 0 ? "" : " ").Append(StallAt[i].ToString("0.0")).Append("s+").Append(StallMs[i].ToString("0"));
                AmeLog.Info($"[Music] frames={_frames} startLagMs={_startLagMs:0.0} firstOffsetMs={_firstOffset:0.0} " +
                    $"offsetMs p05={Q(.05f):0.0} p50={Q(.5f):0.0} p95={Q(.95f):0.0} range={sorted[sorted.Length - 1] - sorted[0]:0.0}");
                AmeLog.Info($"[Music] series(10s played/synced) {series}");
                if (_stalls > 0) AmeLog.Info($"[Music] stalls {stalls}");
            }
            catch (Exception ex) { AmeLog.Warn("[Music] summary", ex); }
        }
    }

    /// <summary>
    /// The stock start offset (score time - music time at the first audible frame) averaged over this machine's
    /// songs, so the held offset is where the stock game lands on average and the player's A/B keep their feel.
    /// Once 30 songs are in, the newest 30 weigh in.
    /// </summary>
    internal sealed class MusicStartStore
    {
        private const int Window = 30;
        private readonly string _path;
        internal int Songs { get; private set; }
        internal double Mean { get; private set; }

        internal MusicStartStore(string path)
        {
            _path = path;
            try
            {
                if (!System.IO.File.Exists(path)) return;
                var root = (JsonObject)AmeJson.Parse(System.IO.File.ReadAllText(path, Encoding.UTF8));
                if (root.TryGet("songs", out object s) && s is JsonNumber n && root.TryGet("startOffsetMs", out object m) && m is JsonNumber mean)
                {
                    Songs = int.Parse(n.Raw, CultureInfo.InvariantCulture);
                    Mean = double.Parse(mean.Raw, NumberStyles.Float, CultureInfo.InvariantCulture);
                }
            }
            catch (Exception ex) { Songs = 0; Mean = 0; AmeLog.Warn("[Music] music-sync.json unreadable, starting over", ex); }
        }

        internal string Describe() => Songs == 0 ? "first song sets the start offset" : $"start offset {Mean:0.0} ms from {Songs} song(s)";

        internal void Add(double natural)
        {
            Songs++;
            Mean += (natural - Mean) / Math.Min(Songs, Window);
            var root = new JsonObject();
            root.Set("songs", new JsonNumber(Songs.ToString(CultureInfo.InvariantCulture)));
            root.Set("startOffsetMs", new JsonNumber(Mean.ToString("0.000", CultureInfo.InvariantCulture)));
            string tmp = _path + ".tmp";
            try
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path));
                System.IO.File.WriteAllText(tmp, AmeJson.Write(root), new UTF8Encoding(false));
                if (System.IO.File.Exists(_path)) System.IO.File.Replace(tmp, _path, null, true);
                else System.IO.File.Move(tmp, _path);
            }
            catch (Exception ex) { AmeLog.Warn("[Music] music-sync.json save failed", ex); }
            finally { try { if (System.IO.File.Exists(tmp)) System.IO.File.Delete(tmp); } catch { } }
        }
    }
}
