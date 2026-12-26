using System;
using System.Diagnostics;

namespace AmeRuntime.Patches
{
    // One sample per game update. Quantiles describe the game thread; native counters
    // describe consecutive successful Present calls, not photons or input latency.
    internal static class PlayTiming
    {
        private static readonly FrameDistribution Total = new FrameDistribution();
        private static long _last;
        private static int _gc, _buttons, _touches, _hidFrames;
        private static int _focusChecks, _background;
        private static int _frontTicks, _frontLate, _backTicks, _backLate, _streak, _longestStreak;
        private static bool _front;
        private static long _nextFocusCheck;
        private static PlaybackSnapshot _begin, _playing, _handoff;
        private static bool _hasPlaying;
        private static bool _hasHandoff;
        private static bool _tracking, _hadBase;
        private static uint _buses;

        private static object _owner;
        private static int _gcActiveStart, _gcActiveEnd, _gcRelease;
        private static long _performanceStart;
        private static readonly FrameDistribution Opening = new FrameDistribution();
        private static readonly FrameDistribution Remainder = new FrameDistribution();

        // What a song needs whichever side plays it. The report around it is side A's alone.
        internal static void StartClocks()
        {
            NoteMotion.Begin();
            MusicClock.Begin();
            AnswerSound.Begin();
        }

        internal static void StopClocks()
        {
            NoteMotion.End();
            MusicClock.End();
            AnswerSound.End();
        }

        internal static void Start(object instance)
        {
            if (ReferenceEquals(_owner, instance)) return;
            if (_tracking) Finish(false);
            _owner = instance;
            try {
                Total.Clear();
                _last = 0;
                _buttons = _touches = _hidFrames = 0;
                _focusChecks = _background = 0;
                _frontTicks=_frontLate=_backTicks=_backLate=_streak=_longestStreak=0;
                _nextFocusCheck = 0;
                _buses = 0;
                _hadBase = ExoskeletonLink.TrySample(out _begin) && _begin.Video.IsActive;
                _hasPlaying = false;
                _hasHandoff = false;
                _gc = GC.CollectionCount(0);
                _gcActiveStart = _gcActiveEnd = _gcRelease = -1;
                _performanceStart = 0;
                Opening.Clear();
                Remainder.Clear();
                StartClocks();
                _tracking = true;
                MemoryMaintenance.Ready();
                FrameEvents.Song(1);
            } catch (Exception ex) { _tracking = false; AmeLog.Warn("[Timing] start", ex); }
        }

        internal static void Tick(long began)
        {
            if (!_tracking) return;
            long now = Stopwatch.GetTimestamp();
            // The first interval can run from loading into gameplay. Preserve it in
            // "game" and "entry". Do not remove late frames by duration or guess
            // where the transition ends if the native boundary is unavailable.
            if (_hadBase && !_hasPlaying && !_hasHandoff && Total.Count < 8)
                _hasPlaying = ExoskeletonLink.TrySample(out _playing)
                    && _playing.Video.Reserved0 != _begin.Video.Reserved0;
            if (_hasPlaying && _gcActiveStart < 0)
            {
                _gcActiveStart = GC.CollectionCount(0);
                _performanceStart = now;
                FrameEvents.Song(2);
            }
            // Sample process ownership once per second, outside the render thread.
            // Never query the name, title or contents of any other application.
            if (!_hasHandoff && now>=_nextFocusCheck)
            {
                _nextFocusCheck = now + Stopwatch.Frequency;
                _focusChecks++;
                _front=DisplayAndTiming.IsForeground();
                if (!_front) _background++;
            }
            uint live = AmePulseBridge.ActiveBuses;
            _buses |= live;
            if ((live & (AmePulseBridge.BUS_HID_ADX | AmePulseBridge.BUS_HID_IO4 | AmePulseBridge.BUS_HID_CUSTOM)) != 0) _hidFrames++;
            if (AmePulseBridge.AnyButton) _buttons++;
            if (AmePulseBridge.AnyTouch) _touches++;
            if (_last != 0 && now >= _last) {
                long us = (now - _last) * 1000000L / Stopwatch.Frequency;
                Total.Add(us);
                if (!_hasHandoff)
                {
                    if (_performanceStart > 0 && _last >= _performanceStart)
                        (now - _performanceStart < Stopwatch.Frequency * 20L ? Opening : Remainder).Add(us);
                    // Attribute each interval to the latest one-second focus
                    // sample without examining other processes or taking focus.
                    if (_front) _frontTicks++; else _backTicks++;
                    if (us>25000)
                    {
                        if (_front) _frontLate++; else _backLate++;
                        if (++_streak>_longestStreak) _longestStreak=_streak;
                    }
                    else _streak=0;
                }
            }
            FrameEvents.Update(began, now, _last, Total.Count, _front);
            _last = now;
        }

        internal static void MarkHandoff()
        {
            if (_tracking && !_hasHandoff && Total.Count > 30)
            {
                _hasHandoff = ExoskeletonLink.TrySample(out _handoff);
                if (_hasHandoff) { _gcActiveEnd = GC.CollectionCount(0); FrameEvents.Song(3); }
            }
        }

        // No formatting, logging or allocation in Tick. A missing physical
        // input sample is unknown, never a measured zero-latency response.
        private static void ReportPipeline(PlaybackTimeline a, PlaybackTimeline b)
        {
            if (!a.Available || !b.Available || b.Sample < a.Sample || a.Frequency != b.Frequency) return;
            uint buttons = b.ButtonSamples - a.ButtonSamples, touches = b.TouchSamples - a.TouchSamples;
            string response = $"buttonBatches={buttons} touchBatches={touches}";
            if (buttons != 0) response += $" buttonMeanUs={(b.ButtonUs-a.ButtonUs)/buttons}";
            if (touches != 0) response += $" touchMeanUs={(b.TouchUs-a.TouchUs)/touches}";
            // Absolute QPC values stay in the process. These ages share one
            // end-of-play sample and are not estimates of physical latency.
            string Age(string key,long stamp)
            {
                if (stamp<=0 || stamp>b.Sample) return "";
                long delta=b.Sample-stamp;
                return delta>long.MaxValue/1000000L ? "" : $" {key}={delta*1000000L/b.Frequency}";
            }
            response+=Age("hidAgeUs",b.HidReport)+Age("audioAgeUs",b.AudioWrite)+
                      Age("submitAgeUs",b.FrameSubmit)+Age("refreshAgeUs",b.DisplaySample);
            AmeLog.Info($"[Timing] pipeline {response} inputOver16={b.InputOver16-a.InputOver16} inputOver33={b.InputOver33-a.InputOver33}" +
                $" hidAdded={b.HidAdded-a.HidAdded} hidRemoved={b.HidRemoved-a.HidRemoved}" +
                $" audioLost={b.AudioLost-a.AudioLost} audioRecovered={b.AudioRecovered-a.AudioRecovered} audioActive={b.AudioActive} audioErrors={b.AudioErrors-a.AudioErrors}" +
                $" audioLostTotal={b.AudioLost} audioRecoveredTotal={b.AudioRecovered}" +
                $" dxValid={b.DisplayValid-a.DisplayValid} dxStale={b.DisplayStale-a.DisplayStale} dxBreaks={b.DisplayBreaks-a.DisplayBreaks}" +
                $" dxFrames={b.DisplayFrames-a.DisplayFrames} dxRefreshes={b.DisplayRefreshes-a.DisplayRefreshes} dxLag={b.DisplayLag-a.DisplayLag} dxLead={b.DisplayLead-a.DisplayLead}" +
                $" fallbacks={b.PresentFallbacks-a.PresentFallbacks} recoveries={b.DisplayRecoveries-a.DisplayRecoveries}");
        }

        internal static void Releasing(object instance)
        {
            if (_tracking && ReferenceEquals(_owner,instance) && _gcRelease < 0)
            {
                _gcRelease = GC.CollectionCount(0);
                MemoryMaintenance.ExitBegin();
            }
        }

        internal static void Finish(object instance, bool completed)
        {
            if (ReferenceEquals(_owner, instance)) Finish(completed);
        }

        internal static void Finish(bool completed)
        {
            _owner = null;
            if (!_tracking) return;
            _tracking = false;
            FrameEvents.Song(0);
            try {
                int gcFinish = GC.CollectionCount(0);
                MemoryMaintenance.ExitEnd();
                int gcPlaying = _gcActiveStart >= 0 && _gcActiveEnd >= _gcActiveStart ? _gcActiveEnd - _gcActiveStart : -1;
                int gcExit = _gcRelease < 0 ? -1 : gcFinish - _gcRelease;
                StopClocks();
                bool native = ExoskeletonLink.TrySample(out var sampled) && _hadBase;
                var _base = _begin.Video;
                var end = sampled.Video;
                string render = native
                    ? $"present={end.Reserved0-_base.Reserved0} over20={end.Reserved1-_base.Reserved1} over25={end.Reserved2-_base.Reserved2} over30={end.Reserved3-_base.Reserved3} over50={end.Reserved4-_base.Reserved4} failed={end.Reserved5-_base.Reserved5} portal={(end.IsSingularity?1:0)}"
                    : "present=unknown";
                AmeLog.Info($"[Timing] game complete={(completed?1:0)} ticks={Total.Count} p50Us={Total.Percentile(50)} p95Us={Total.Percentile(95)} p99Us={Total.Percentile(99)} maxUs={Total.Maximum} gc={gcFinish-_gc} {render} buses=0x{_buses:X} hidTicks={_hidFrames} buttonTicks={_buttons} touchTicks={_touches} focusChecks={_focusChecks} background={_background}");
                AmeLog.Info($"[Timing] collections activeGc={gcPlaying} releaseGc={gcExit} totalGc={gcFinish - _gc}");
                if (_hasPlaying && _hasHandoff)
                {
                    AmeLog.Info("[Timing] opening " + Opening);
                    AmeLog.Info("[Timing] remainder " + Remainder);
                }
                if (native)
                {
                    var stop = _hasHandoff ? _handoff : sampled;
                    AmeLog.Info($"[Timing] focus frontTicks={_frontTicks} frontLate={_frontLate} backTicks={_backTicks} backLate={_backLate} longestLate={_longestStreak}");
                    var start = _hasPlaying ? _playing : _begin;
                    if (_hasPlaying)
                        AmeLog.Info($"[Timing] entry present={start.Video.Reserved0-_base.Reserved0} over25={start.Video.Reserved2-_base.Reserved2} over50={start.Video.Reserved4-_base.Reserved4}");
                    AmeLog.Info($"[Timing] active handoff={(_hasHandoff?1:0)} separated={(_hasPlaying?1:0)} present={stop.Video.Reserved0-start.Video.Reserved0} over25={stop.Video.Reserved2-start.Video.Reserved2} over50={stop.Video.Reserved4-start.Video.Reserved4} audioFrames={stop.AudioFrames-start.AudioFrames} writes={stop.AudioWrites-start.AudioWrites} writeFailures={stop.AudioFailures-start.AudioFailures} emptyPolls={stop.EmptyPolls-start.EmptyPolls} reports={stop.HidReports-start.HidReports} gaps8={stop.HidGap8-start.HidGap8} gaps16={stop.HidGap16-start.HidGap16} slowScans={stop.SlowScans-start.SlowScans}");
                    ReportPipeline(start.Clock, stop.Clock);
                }
            } catch (Exception ex) { AmeLog.Warn("[Timing] finish", ex); }
        }
    }
}
