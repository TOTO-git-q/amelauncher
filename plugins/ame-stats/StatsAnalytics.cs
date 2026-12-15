using System;
using System.Collections.Generic;
using System.Reflection;
using Ame.Api.Unity;
using DB;
using Manager;
using Manager.MaiStudio;
using Manager.UserDatas;

namespace AmeStats
{
    internal sealed class RadarRecommendation
    {
        public int MusicId;
        public int Difficulty;
        public string Title;
        public double LevelDecimal;
        public uint CurrentAchievement;
        public uint TargetAchievement;
        public uint RemainingAchievement;
        public string NextRank;
        public int RatingGain;
        public uint TargetSingleRate;
        public bool IsNewVersion;
    }

    internal readonly struct MissStretch
    {
        public readonly double StartMs;
        public readonly double EndMs;
        public readonly int MissCount;
        public readonly int GreatOrWorseCount;
        public readonly double LossWeight;

        public MissStretch(double startMs, double endMs, int missCount, int greatOrWorseCount, double lossWeight)
        {
            StartMs = startMs;
            EndMs = endMs;
            MissCount = missCount;
            GreatOrWorseCount = greatOrWorseCount;
            LossWeight = lossWeight;
        }
    }

    internal readonly struct RecordedNoteEvent
    {
        public readonly int NoteIndex;
        public readonly double ChartMs;
        public readonly NoteKind Kind;
        public readonly string Position;
        public readonly JudgeGrade Grade;
        public readonly double ErrorMs;
        public readonly bool IsBreak;
        public readonly bool IsEx;
        public readonly float AdjustMs;
        public readonly float JudgeFrames;
        public readonly bool Timeout;

        public RecordedNoteEvent(int noteIndex, double chartMs, NoteKind kind, string position,
            JudgeGrade grade, double errorMs, bool isBreak, bool isEx, float adjustMs, float judgeFrames, bool timeout)
        {
            NoteIndex = noteIndex;
            ChartMs = chartMs;
            Kind = kind;
            Position = position ?? "";
            Grade = grade;
            ErrorMs = errorMs;
            IsBreak = isBreak;
            IsEx = isEx;
            AdjustMs = adjustMs;
            JudgeFrames = judgeFrames;
            Timeout = timeout;
        }
    }

    internal struct TrackTimingAnalysis
    {
        public int HitCount;
        public double MeanErrorMs;
        public double BiweightCenterMs;
        public double StdDevMs;
        public double MadSpreadMs;
        public double ButtonMeanMs;
        public double TouchMeanMs;
        public double TouchVsButtonMs;
        public double SuggestedDeltaBFrames;
        public double WorstStretchStartMs;
        public double WorstStretchEndMs;
        public List<MissStretch> Stretches;
    }

    /// <summary>
    /// Pure statistics &amp; rating math compiled directly into AmeStats.dll (zero SinMod.Core.dll dependency).
    /// Implements Tukey biweight robust timing center, MAD spread, touch-vs-button offset gap,
    /// loss-weighted sliding-window worst stretch detection, and B50 next-rank rating-gain radar.
    /// </summary>
    internal static class StatsAnalytics
    {
        private const double FrameMs = 1000.0 / 60.0;
        private const double StretchWindowMs = 5000.0;

        private static readonly ConstructorInfo RateWithCombo =
            typeof(UserRate).GetConstructor(new[] { typeof(int), typeof(int), typeof(uint), typeof(uint), typeof(PlayComboflagID) });
        private static readonly ConstructorInfo RateWithoutCombo =
            typeof(UserRate).GetConstructor(new[] { typeof(int), typeof(int), typeof(uint), typeof(uint) });

        internal static bool RatingAvailable => RateWithCombo != null || RateWithoutCombo != null;

        internal static UserRate CreateRate(int id, int difficulty, uint achievement, uint version, PlayComboflagID combo)
        {
            return (UserRate)(RateWithCombo != null
                ? RateWithCombo.Invoke(new object[] { id, difficulty, achievement, version, combo })
                : RateWithoutCombo.Invoke(new object[] { id, difficulty, achievement, version }));
        }

        internal static bool IsEligibleChart(int musicId, int difficulty) =>
            musicId > 0 && musicId < 100000 && difficulty >= 0 && difficulty <= (int)MusicDifficultyID.ReMaster;

        internal static int SimulateRatingGain(List<UserRate> oldRates, List<UserRate> newRates, UserRate target)
        {
            var list = target.OldFlag ? oldRates : newRates;
            if (list == null) return 0;
            int capacity = target.OldFlag ? UserRating.RatingListMax : UserRating.RatingNewListMax;
            var before = new List<uint>(list.Count);
            var after = new List<uint>(list.Count + 1);
            int existing = -1;
            for (int i = 0; i < list.Count; i++)
            {
                uint r = list[i].SingleRate;
                before.Add(r);
                after.Add(r);
                if (list[i].MusicId == target.MusicId && list[i].Level == target.Level)
                    existing = i;
            }
            if (existing >= 0)
                after[existing] = Math.Max(after[existing], target.SingleRate);
            else
                after.Add(target.SingleRate);

            before.Sort((a, b) => b.CompareTo(a));
            after.Sort((a, b) => b.CompareTo(a));

            long delta = 0;
            for (int i = 0; i < capacity; i++)
            {
                if (i < after.Count) delta += after[i];
                if (i < before.Count) delta -= before[i];
            }
            return (int)Math.Max(0L, delta);
        }

        internal static List<RadarRecommendation> ComputeTopRadar(UserData player, DataManager dm, int maxResults = 15)
        {
            var result = new List<RadarRecommendation>();
            if (!RatingAvailable || player == null || !player.IsEntry || player.IsGuest() || dm == null)
                return result;

            var clearRanksDict = dm.GetMusicClearRanks();
            if (clearRanksDict == null) return result;

            var ranks = new List<MusicClearRankData>();
            foreach (var kv in clearRanksDict)
            {
                if (kv.Value != null && !kv.Value.disable && kv.Value.achieve > 0)
                    ranks.Add(kv.Value);
            }
            ranks.Sort((a, b) => a.achieve.CompareTo(b.achieve));
            if (ranks.Count == 0) return result;

            var scoreDic = player.ScoreDic;
            var ratingList = player.RatingList;
            if (scoreDic == null || ratingList == null) return result;

            var oldRates = ratingList.RatingList != null ? new List<UserRate>(ratingList.RatingList) : new List<UserRate>();
            var newRates = ratingList.NewRatingList != null ? new List<UserRate>(ratingList.NewRatingList) : new List<UserRate>();

            var candidates = new List<RadarRecommendation>();
            int maxDiff = Math.Min(5, scoreDic.Length);
            for (int diff = 0; diff < maxDiff; diff++)
            {
                var map = scoreDic[diff];
                if (map == null) continue;
                foreach (var kv in map)
                {
                    int musicId = kv.Key;
                    var score = kv.Value;
                    if (score == null || (score.playcount == 0 && score.achivement == 0)) continue;
                    if (!IsEligibleChart(musicId, diff)) continue;

                    MusicClearRankData nextRank = null;
                    for (int r = 0; r < ranks.Count; r++)
                    {
                        if ((uint)ranks[r].achieve > score.achivement)
                        {
                            nextRank = ranks[r];
                            break;
                        }
                    }
                    if (nextRank == null) continue;

                    var music = dm.GetMusic(musicId);
                    var notes = music?.notesData;
                    if (notes == null || diff >= notes.Count || notes[diff] == null || !notes[diff].isEnable)
                        continue;

                    uint targetAch = (uint)nextRank.achieve;
                    var targetRate = CreateRate(musicId, diff, targetAch, (uint)music.version, score.combo);
                    int gain = SimulateRatingGain(oldRates, newRates, targetRate);
                    if (gain <= 0) continue;

                    var chart = notes[diff];
                    double lvDec = chart.level + chart.levelDecimal / 10.0;
                    candidates.Add(new RadarRecommendation
                    {
                        MusicId = musicId,
                        Difficulty = diff,
                        Title = music.name?.str ?? ("Music " + musicId),
                        LevelDecimal = lvDec,
                        CurrentAchievement = score.achivement,
                        TargetAchievement = targetAch,
                        RemainingAchievement = targetAch - score.achivement,
                        NextRank = nextRank.genreName ?? "",
                        RatingGain = gain,
                        TargetSingleRate = targetRate.SingleRate,
                        IsNewVersion = !targetRate.OldFlag
                    });
                }
            }

            candidates.Sort((a, b) =>
            {
                int g = b.RatingGain.CompareTo(a.RatingGain);
                if (g != 0) return g;
                int rem = a.RemainingAchievement.CompareTo(b.RemainingAchievement);
                if (rem != 0) return rem;
                return b.LevelDecimal.CompareTo(a.LevelDecimal);
            });

            int take = Math.Min(maxResults, candidates.Count);
            for (int i = 0; i < take; i++)
                result.Add(candidates[i]);

            return result;
        }

        internal static TrackTimingAnalysis AnalyzeTrack(List<RecordedNoteEvent> events)
        {
            var analysis = new TrackTimingAnalysis
            {
                Stretches = new List<MissStretch>()
            };
            if (events == null || events.Count == 0) return analysis;

            var allErrors = new List<double>(events.Count);
            var buttonErrors = new List<double>(events.Count);
            var touchErrors = new List<double>(events.Count);

            for (int i = 0; i < events.Count; i++)
            {
                var ev = events[i];
                if (ev.Kind == NoteKind.Slide) continue;
                if (ev.Timeout || ev.Grade == JudgeGrade.None || ev.Grade == JudgeGrade.TooFast || ev.Grade == JudgeGrade.TooLate)
                    continue;
                if (double.IsNaN(ev.ErrorMs) || double.IsInfinity(ev.ErrorMs))
                    continue;

                allErrors.Add(ev.ErrorMs);
                if (ev.Kind == NoteKind.Touch || ev.Kind == NoteKind.TouchHoldHead)
                    touchErrors.Add(ev.ErrorMs);
                else
                    buttonErrors.Add(ev.ErrorMs);
            }

            analysis.HitCount = allErrors.Count;
            if (allErrors.Count > 0)
            {
                ComputeMomentsAndBiweight(allErrors, out double mean, out double stdDev, out double biweight, out double madSpread);
                analysis.MeanErrorMs = mean;
                analysis.StdDevMs = stdDev;
                analysis.BiweightCenterMs = biweight;
                analysis.MadSpreadMs = madSpread;

                // Positive errorMs = player hit LATE; increasing B shifts judge window later to reduce errorMs.
                double basisMs = allErrors.Count >= 5 ? biweight : mean;
                analysis.SuggestedDeltaBFrames = Math.Round(basisMs / FrameMs, 1);

                if (buttonErrors.Count > 0)
                {
                    ComputeMomentsAndBiweight(buttonErrors, out double bMean, out _, out double bBiw, out _);
                    analysis.ButtonMeanMs = buttonErrors.Count >= 5 ? bBiw : bMean;
                }
                if (touchErrors.Count > 0)
                {
                    ComputeMomentsAndBiweight(touchErrors, out double tMean, out _, out double tBiw, out _);
                    analysis.TouchMeanMs = touchErrors.Count >= 5 ? tBiw : tMean;
                }
                if (buttonErrors.Count >= 3 && touchErrors.Count >= 3)
                {
                    analysis.TouchVsButtonMs = analysis.TouchMeanMs - analysis.ButtonMeanMs;
                }
            }

            DetectMissStretches(events, analysis.Stretches, out double worstStart, out double worstEnd);
            analysis.WorstStretchStartMs = worstStart;
            analysis.WorstStretchEndMs = worstEnd;
            return analysis;
        }

        private static void ComputeMomentsAndBiweight(List<double> values,
            out double mean, out double stdDev, out double biweight, out double madSpread)
        {
            int n = values.Count;
            double sum = 0;
            for (int i = 0; i < n; i++) sum += values[i];
            mean = sum / n;

            double sq = 0;
            for (int i = 0; i < n; i++)
            {
                double d = values[i] - mean;
                sq += d * d;
            }
            stdDev = n > 1 ? Math.Sqrt(sq / (n - 1)) : 0.0;

            var sorted = values.ToArray();
            Array.Sort(sorted);
            double median = (n % 2 == 1) ? sorted[n / 2] : 0.5 * (sorted[n / 2 - 1] + sorted[n / 2]);

            var dev = new double[n];
            for (int i = 0; i < n; i++) dev[i] = Math.Abs(sorted[i] - median);
            Array.Sort(dev);
            double mad = (n % 2 == 1) ? dev[n / 2] : 0.5 * (dev[n / 2 - 1] + dev[n / 2]);
            madSpread = mad * 1.4826;
            double scale = Math.Max(madSpread, 1.0);

            const double c = 4.685;
            double m = median;
            for (int it = 0; it < 30; it++)
            {
                double sw = 0, swx = 0;
                for (int i = 0; i < n; i++)
                {
                    double u = (sorted[i] - m) / (c * scale);
                    if (u <= -1.0 || u >= 1.0) continue;
                    double w = (1.0 - u * u) * (1.0 - u * u);
                    sw += w;
                    swx += w * sorted[i];
                }
                if (sw <= 0.0) break;
                double next = swx / sw;
                if (Math.Abs(next - m) < 0.01) { m = next; break; }
                m = next;
            }
            biweight = m;
        }

        private static double LossWeightFor(RecordedNoteEvent ev)
        {
            bool isMiss = ev.Timeout || ev.Grade == JudgeGrade.TooLate || ev.Grade == JudgeGrade.TooFast || ev.Grade == JudgeGrade.None;
            if (isMiss) return ev.IsBreak ? 10.0 : 5.0;

            switch (ev.Grade)
            {
                case JudgeGrade.FastGood:
                case JudgeGrade.LateGood:
                    return ev.IsBreak ? 6.0 : 2.5;
                case JudgeGrade.FastGreat:
                case JudgeGrade.FastGreat2nd:
                case JudgeGrade.FastGreat3rd:
                case JudgeGrade.LateGreat:
                case JudgeGrade.LateGreat2nd:
                case JudgeGrade.LateGreat3rd:
                    return ev.IsBreak ? 4.0 : 1.0;
                case JudgeGrade.FastPerfect:
                case JudgeGrade.FastPerfect2nd:
                case JudgeGrade.LatePerfect:
                case JudgeGrade.LatePerfect2nd:
                    return ev.IsBreak ? 0.5 : 0.0;
                default:
                    return 0.0;
            }
        }

        private static void DetectMissStretches(List<RecordedNoteEvent> events, List<MissStretch> stretches,
            out double worstStartMs, out double worstEndMs)
        {
            worstStartMs = 0.0;
            worstEndMs = 0.0;

            var lossy = new List<(double Ms, bool IsMiss, double Weight)>();
            for (int i = 0; i < events.Count; i++)
            {
                var ev = events[i];
                if (double.IsNaN(ev.ChartMs) || double.IsInfinity(ev.ChartMs) || ev.ChartMs < 0) continue;
                double w = LossWeightFor(ev);
                if (w <= 0.0) continue;
                bool isMiss = ev.Timeout || ev.Grade == JudgeGrade.TooLate || ev.Grade == JudgeGrade.TooFast || ev.Grade == JudgeGrade.None;
                lossy.Add((ev.ChartMs, isMiss, w));
            }

            if (lossy.Count == 0) return;
            lossy.Sort((a, b) => a.Ms.CompareTo(b.Ms));

            // 1) Group contiguous lossy clusters separated by <= 3000ms
            int clusterStart = 0;
            for (int i = 1; i <= lossy.Count; i++)
            {
                if (i == lossy.Count || lossy[i].Ms - lossy[i - 1].Ms > 3000.0)
                {
                    int misses = 0;
                    double weight = 0;
                    for (int k = clusterStart; k < i; k++)
                    {
                        if (lossy[k].IsMiss) misses++;
                        weight += lossy[k].Weight;
                    }
                    if (misses > 0 || weight >= 2.0)
                    {
                        stretches.Add(new MissStretch(
                            lossy[clusterStart].Ms,
                            lossy[i - 1].Ms,
                            misses,
                            i - clusterStart,
                            weight));
                    }
                    clusterStart = i;
                }
            }

            // 2) Sliding window of StretchWindowMs (5.0s) to locate the highest-density worst stretch
            double bestWeight = -1.0;
            int left = 0;
            double winWeight = 0.0;
            for (int right = 0; right < lossy.Count; right++)
            {
                winWeight += lossy[right].Weight;
                while (left < right && lossy[right].Ms - lossy[left].Ms > StretchWindowMs)
                {
                    winWeight -= lossy[left].Weight;
                    left++;
                }
                if (winWeight > bestWeight)
                {
                    bestWeight = winWeight;
                    worstStartMs = lossy[left].Ms;
                    worstEndMs = lossy[right].Ms;
                }
            }
        }
    }
}
