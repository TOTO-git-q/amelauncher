using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Ame.Api.Unity;
using MAI2.Util;
using Manager;
using Manager.UserDatas;

namespace AmeStats
{
    internal sealed class ChartRollingSummary
    {
        public int MusicId;
        public int Difficulty;
        public string Title = "";
        public double LevelDecimal;
        public int PlayCount;
        public uint BestAchievement;
        public uint BestDxScore;
        public uint MaxDxScore;
        public string LastPlayedUtc = "";
        public double MeanErrorMs;
        public double StdDevMs;
        public double SuggestedDeltaBFrames;
        public double TouchVsButtonMs;
        public double WorstStretchStartMs;
        public double WorstStretchEndMs;
    }

    internal sealed class SnapshotB50Row
    {
        public int Rank;
        public int MusicId;
        public int Level;
        public string Title;
        public double LevelDecimal;
        public uint Achievement;
        public uint DeluxscoreMax;
        public uint MaxDxScore;
        public int ComboStatus;
        public int SyncStatus;
        public int ScoreRank;
        public uint RomVersion;
        public uint SingleRate;
        public bool IsNew;
    }

    internal sealed class SnapshotMusicDetailRow
    {
        public int MusicId;
        public int Level;
        public uint Achievement;
        public uint DeluxscoreMax;
        public int ComboStatus;
        public int SyncStatus;
        public int ScoreRank;
        public uint PlayCount;
    }

    internal sealed class PlayOwner
    {
        public ulong UserId;
        public bool IsGuest;
        public string ServerHost;

        // Main thread only. Host only: the path of a game server address can carry a token.
        internal static PlayOwner Capture(CapturedPlayerSnapshot snap)
        {
            if (snap == null) return null;
            string host = "";
            try
            {
                string uri = Singleton<OperationManager>.Instance?.GetBaseUri();
                if (!string.IsNullOrEmpty(uri) && Uri.TryCreate(uri, UriKind.Absolute, out var parsed)) host = parsed.Host;
            }
            catch { }
            return new PlayOwner { UserId = snap.UserId, IsGuest = snap.IsGuest, ServerHost = host };
        }
    }

    internal sealed class CapturedPlayerSnapshot
    {
        public string CapturedAtUtc;
        public string Phase;
        public bool IsGuest;
        public ulong UserId;
        public string PlayerName;
        public uint Rating;
        public uint HighestRating;
        public uint OldRating;
        public uint NewRating;
        public int PlayCount;
        public int CurrentPlayCount;
        public string LastPlayDate;
        public int EquipIconId;
        public int EquipPlateId;
        public int EquipTitleId;
        public int EquipPartnerId;
        public int EquipFrameId;
        public List<SnapshotB50Row> StandardTop35 = new List<SnapshotB50Row>(35);
        public List<SnapshotB50Row> DxTop15 = new List<SnapshotB50Row>(15);
        public List<SnapshotB50Row> CombinedB50 = new List<SnapshotB50Row>(50);
        public List<SnapshotMusicDetailRow> MusicDetails = new List<SnapshotMusicDetailRow>(512);
    }

    /// <summary>
    /// Thread-safe persistence store for:
    /// 1) &lt;SavesDirectory&gt;/playlog/plays/&lt;timestamp&gt;_&lt;musicId&gt;_&lt;diff&gt;.json (rolling 20 plays)
    /// 2) &lt;SavesDirectory&gt;/playlog/summaries.json (per-chart summaries + top 15 B50 rating-gain radar)
    /// 3) &lt;SavesDirectory&gt;/playlog/player_snapshot.json (live B50 + full ScoreDic constellation for AmeLauncher)
    /// </summary>
    internal sealed class PlaylogStore
    {
        private const int MaxRetainedPlayLogs = 20;
        private const double FrameMs = 1000.0 / 60.0;

        private readonly object _ioGate = new object();
        private readonly string _playlogDir;
        private readonly string _playsDir;
        private readonly string _summariesPath;
        private readonly string _snapshotPath;

        private readonly Dictionary<string, ChartRollingSummary> _charts =
            new Dictionary<string, ChartRollingSummary>(StringComparer.Ordinal);
        private List<RadarRecommendation> _latestRadar = new List<RadarRecommendation>();
        private bool _loadedExisting;

        internal PlaylogStore(string savesDir)
        {
            _playlogDir = Path.Combine(savesDir, "playlog");
            _playsDir = Path.Combine(_playlogDir, "plays");
            _summariesPath = Path.Combine(_playlogDir, "summaries.json");
            _snapshotPath = Path.Combine(_playlogDir, "player_snapshot.json");

            Directory.CreateDirectory(_playlogDir);
            Directory.CreateDirectory(_playsDir);
            LoadExistingSummaries();
        }

        private void LoadExistingSummaries()
        {
            lock (_ioGate)
            {
                if (_loadedExisting) return;
                _loadedExisting = true;
                if (!File.Exists(_summariesPath)) return;

                try
                {
                    string raw = File.ReadAllText(_summariesPath, Encoding.UTF8);
                    var root = MinimalJsonReader.ParseObject(raw);
                    if (root == null || !root.TryGetValue("charts", out var chartsObj)) return;
                    if (!(chartsObj is Dictionary<string, object> chartsMap)) return;

                    foreach (var kv in chartsMap)
                    {
                        if (!(kv.Value is Dictionary<string, object> d)) continue;
                        int mid = ReadInt(d, "musicId");
                        int diff = ReadInt(d, "difficulty");
                        if (mid <= 0) continue;
                        string key = ChartKey(mid, diff);
                        _charts[key] = new ChartRollingSummary
                        {
                            MusicId = mid,
                            Difficulty = diff,
                            Title = ReadStr(d, "title"),
                            LevelDecimal = ReadDouble(d, "levelDecimal"),
                            PlayCount = Math.Max(0, ReadInt(d, "playCount")),
                            BestAchievement = (uint)Math.Max(0.0, ReadDouble(d, "bestAchievement")),
                            BestDxScore = (uint)Math.Max(0.0, ReadDouble(d, "bestDxScore")),
                            MaxDxScore = (uint)Math.Max(0.0, ReadDouble(d, "maxDxScore")),
                            LastPlayedUtc = ReadStr(d, "lastPlayedUtc"),
                            MeanErrorMs = ReadDouble(d, "meanErrorMs"),
                            StdDevMs = ReadDouble(d, "stdDevMs"),
                            SuggestedDeltaBFrames = ReadDouble(d, "suggestedDeltaBFrames"),
                            TouchVsButtonMs = ReadDouble(d, "touchVsButtonMs"),
                            WorstStretchStartMs = ReadDouble(d, "worstStretchStartMs"),
                            WorstStretchEndMs = ReadDouble(d, "worstStretchEndMs")
                        };
                    }
                }
                catch { }
            }
        }

        internal static CapturedPlayerSnapshot CapturePlayerOnMainThread(string phaseName, out List<RadarRecommendation> radar)
        {
            radar = null;
            var udm = Singleton<UserDataManager>.Instance;
            var user = udm?.GetUserData(0);
            if (user == null || !user.IsEntry) return null;

            var dm = Singleton<DataManager>.Instance;
            var detail = user.Detail;
            if (detail == null) return null;

            var snap = new CapturedPlayerSnapshot
            {
                CapturedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                Phase = phaseName ?? "MusicSelect",
                IsGuest = user.IsGuest(),
                UserId = detail.UserID,
                PlayerName = detail.UserName ?? "",
                Rating = detail.Rating,
                HighestRating = detail.HighestRating,
                OldRating = detail.OldRating,
                NewRating = detail.NewRating,
                PlayCount = detail.PlayCount,
                CurrentPlayCount = detail.CurrentPlayCount,
                LastPlayDate = detail.LastPlayDate ?? "",
                EquipIconId = detail.EquipIconID,
                EquipPlateId = detail.EquipPlateID,
                EquipTitleId = detail.EquipTitleID,
                EquipPartnerId = detail.EquipPartnerID,
                EquipFrameId = detail.EquipFrameID
            };

            var scoreDic = user.ScoreDic;
            if (scoreDic != null)
            {
                for (int lvl = 0; lvl < scoreDic.Length; lvl++)
                {
                    var bucket = scoreDic[lvl];
                    if (bucket == null) continue;
                    foreach (var kv in bucket)
                    {
                        var sc = kv.Value;
                        if (sc == null || (sc.achivement == 0 && sc.playcount == 0)) continue;
                        snap.MusicDetails.Add(new SnapshotMusicDetailRow
                        {
                            MusicId = kv.Key,
                            Level = lvl,
                            Achievement = sc.achivement,
                            DeluxscoreMax = sc.deluxscore,
                            ComboStatus = (int)sc.combo,
                            SyncStatus = (int)sc.sync,
                            ScoreRank = (int)sc.scoreRank,
                            PlayCount = sc.playcount
                        });
                    }
                }
                snap.MusicDetails.Sort((a, b) =>
                {
                    int c = a.MusicId.CompareTo(b.MusicId);
                    return c != 0 ? c : a.Level.CompareTo(b.Level);
                });
            }

            var ratingList = user.RatingList;
            if (ratingList != null)
            {
                BuildB50Side(ratingList.RatingList, UserRating.RatingListMax, isNew: false, scoreDic, dm, snap.StandardTop35);
                BuildB50Side(ratingList.NewRatingList, UserRating.RatingNewListMax, isNew: true, scoreDic, dm, snap.DxTop15);
                snap.CombinedB50.AddRange(snap.StandardTop35);
                snap.CombinedB50.AddRange(snap.DxTop15);
            }

            // A guest's table is empty or borrowed; advice worked out from it would replace the player's own.
            if (!snap.IsGuest) radar = StatsAnalytics.ComputeTopRadar(user, dm, 15);
            return snap;
        }

        private static void BuildB50Side(List<UserRate> source, int limit, bool isNew,
            Dictionary<int, UserScore>[] scoreDic, DataManager dm, List<SnapshotB50Row> dest)
        {
            if (source == null || source.Count == 0) return;
            var copy = new List<UserRate>(source);
            copy.Sort((a, b) =>
            {
                int r = b.SingleRate.CompareTo(a.SingleRate);
                if (r != 0) return r;
                return b.Achievement.CompareTo(a.Achievement);
            });

            int count = Math.Min(limit > 0 ? limit : copy.Count, copy.Count);
            for (int i = 0; i < count; i++)
            {
                var rate = copy[i];
                UserScore score = null;
                if (scoreDic != null && rate.Level >= 0 && rate.Level < scoreDic.Length && scoreDic[rate.Level] != null)
                    scoreDic[rate.Level].TryGetValue(rate.MusicId, out score);

                string title = "";
                double lvDec = 0;
                uint maxDx = 0;
                var music = dm?.GetMusic(rate.MusicId);
                if (music != null)
                {
                    title = music.name?.str ?? "";
                    if (music.notesData != null && rate.Level >= 0 && rate.Level < music.notesData.Count && music.notesData[rate.Level] != null)
                    {
                        var n = music.notesData[rate.Level];
                        lvDec = n.level + n.levelDecimal / 10.0;
                        maxDx = (uint)Math.Max(0, n.maxNotes * 3);
                    }
                }

                dest.Add(new SnapshotB50Row
                {
                    Rank = i + 1,
                    MusicId = rate.MusicId,
                    Level = rate.Level,
                    Title = title,
                    LevelDecimal = lvDec,
                    Achievement = rate.Achievement,
                    DeluxscoreMax = score != null ? score.deluxscore : 0u,
                    MaxDxScore = maxDx,
                    ComboStatus = score != null ? (int)score.combo : 0,
                    SyncStatus = score != null ? (int)score.sync : 0,
                    ScoreRank = score != null ? (int)score.scoreRank : 0,
                    RomVersion = rate.RomVersion,
                    SingleRate = rate.SingleRate,
                    IsNew = isNew
                });
            }
        }

        internal void CommitTrackAndPersist(DateTime utcNow, TrackSummary summary, List<RecordedNoteEvent> notes,
            TrackTimingAnalysis analysis, List<RadarRecommendation> freshRadar, PlayOwner owner)
        {
            lock (_ioGate)
            {
                Directory.CreateDirectory(_playlogDir);
                Directory.CreateDirectory(_playsDir);

                string isoUtc = utcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
                string fileStamp = utcNow.ToString("yyyyMMddTHHmmssfffZ", CultureInfo.InvariantCulture);

                // 1. Write rolling play log file & prune beyond 20
                if (!summary.IsAutoPlay && summary.MusicId > 0)
                {
                    string playFile = Path.Combine(_playsDir,
                        $"{fileStamp}_{summary.MusicId}_{summary.Difficulty}.json");
                    string playJson = SerializePlayLog(isoUtc, summary, notes, analysis, owner);
                    AtomicFile.WriteText(playFile, playJson);
                    PruneOldPlayLogs();

                    // 2. Merge into per-chart rolling summary
                    MergeChartSummary(isoUtc, summary, analysis);
                }

                if (freshRadar != null && freshRadar.Count > 0)
                    _latestRadar = freshRadar;

                AtomicFile.WriteText(_summariesPath, SerializeSummaries(isoUtc));
            }
        }

        internal void PersistSnapshotAndRadar(CapturedPlayerSnapshot snapshot, List<RadarRecommendation> freshRadar)
        {
            // A guest must not take the place of the player who logged in last.
            if (snapshot == null || snapshot.IsGuest) return;
            lock (_ioGate)
            {
                Directory.CreateDirectory(_playlogDir);
                AtomicFile.WriteText(_snapshotPath, SerializePlayerSnapshot(snapshot));

                if (freshRadar != null && freshRadar.Count > 0)
                {
                    _latestRadar = freshRadar;
                    AtomicFile.WriteText(_summariesPath, SerializeSummaries(snapshot.CapturedAtUtc));
                }
            }
        }

        private void MergeChartSummary(string isoUtc, TrackSummary summary, TrackTimingAnalysis analysis)
        {
            string key = ChartKey(summary.MusicId, summary.Difficulty);
            double lvDec = Math.Round(summary.LevelDecimal / 10.0, 1);

            if (!_charts.TryGetValue(key, out var cur))
            {
                cur = new ChartRollingSummary
                {
                    MusicId = summary.MusicId,
                    Difficulty = summary.Difficulty,
                    Title = summary.Title ?? "",
                    LevelDecimal = lvDec,
                    PlayCount = 1,
                    BestAchievement = summary.Achievement,
                    BestDxScore = summary.DeluxeScore,
                    MaxDxScore = summary.MaxDeluxeScore,
                    LastPlayedUtc = isoUtc,
                    MeanErrorMs = analysis.MeanErrorMs,
                    StdDevMs = analysis.StdDevMs,
                    SuggestedDeltaBFrames = analysis.SuggestedDeltaBFrames,
                    TouchVsButtonMs = analysis.TouchVsButtonMs,
                    WorstStretchStartMs = analysis.WorstStretchStartMs,
                    WorstStretchEndMs = analysis.WorstStretchEndMs
                };
                _charts[key] = cur;
                return;
            }

            int prevPlays = Math.Max(0, cur.PlayCount);
            cur.PlayCount = prevPlays + 1;
            if (!string.IsNullOrWhiteSpace(summary.Title)) cur.Title = summary.Title;
            if (lvDec > 0) cur.LevelDecimal = lvDec;
            if (summary.Achievement > cur.BestAchievement) cur.BestAchievement = summary.Achievement;
            if (summary.DeluxeScore > cur.BestDxScore) cur.BestDxScore = summary.DeluxeScore;
            if (summary.MaxDeluxeScore > cur.MaxDxScore) cur.MaxDxScore = summary.MaxDeluxeScore;
            cur.LastPlayedUtc = isoUtc;

            if (analysis.HitCount > 0)
            {
                // Recency-weighted EWMA (alpha = 0.45 after first play) so recent calibration shifts converge cleanly
                double alpha = prevPlays == 0 ? 1.0 : 0.45;
                cur.MeanErrorMs = prevPlays == 0
                    ? analysis.MeanErrorMs
                    : (1.0 - alpha) * cur.MeanErrorMs + alpha * analysis.MeanErrorMs;
                cur.StdDevMs = prevPlays == 0
                    ? analysis.StdDevMs
                    : (1.0 - alpha) * cur.StdDevMs + alpha * analysis.StdDevMs;

                double basisMs = analysis.HitCount >= 5
                    ? ((1.0 - alpha) * (cur.SuggestedDeltaBFrames * FrameMs) + alpha * analysis.BiweightCenterMs)
                    : cur.MeanErrorMs;
                cur.SuggestedDeltaBFrames = Math.Round(basisMs / FrameMs, 1);

                if (Math.Abs(analysis.TouchVsButtonMs) > 0.001)
                {
                    cur.TouchVsButtonMs = Math.Abs(cur.TouchVsButtonMs) < 0.001
                        ? analysis.TouchVsButtonMs
                        : (1.0 - alpha) * cur.TouchVsButtonMs + alpha * analysis.TouchVsButtonMs;
                }
            }

            if (analysis.WorstStretchEndMs > 0 || analysis.WorstStretchStartMs > 0)
            {
                cur.WorstStretchStartMs = analysis.WorstStretchStartMs;
                cur.WorstStretchEndMs = analysis.WorstStretchEndMs;
            }
        }

        private void PruneOldPlayLogs()
        {
            try
            {
                var dirInfo = new DirectoryInfo(_playsDir);
                var files = dirInfo.GetFiles("*.json");
                if (files.Length <= MaxRetainedPlayLogs) return;

                Array.Sort(files, (a, b) => string.CompareOrdinal(b.Name, a.Name));
                for (int i = MaxRetainedPlayLogs; i < files.Length; i++)
                {
                    try { files[i].Delete(); } catch { }
                }
            }
            catch { }
        }

        private string SerializePlayLog(string isoUtc, TrackSummary s, List<RecordedNoteEvent> notes, TrackTimingAnalysis a, PlayOwner owner)
        {
            var jw = new JsonWriter(32768);
            jw.BeginObject();
            jw.Prop("version", 1);
            jw.Prop("playedAtUtc", isoUtc);
            jw.Prop("player", s.Player);
            jw.Prop("musicId", s.MusicId);
            jw.Prop("difficulty", s.Difficulty);
            jw.Prop("title", s.Title ?? "");
            jw.Prop("levelDecimal", s.LevelDecimal / 10.0, 1);
            jw.Prop("achievement", s.Achievement);
            jw.Prop("achievementPercent", s.Achievement / 10000.0, 4);
            jw.Prop("dxScore", s.DeluxeScore);
            jw.Prop("maxDxScore", s.MaxDeluxeScore);
            jw.Prop("maxCombo", s.MaxCombo);
            jw.Prop("isAutoPlay", s.IsAutoPlay);
            jw.Prop("isOffline", s.IsOffline);
            // Which account and server this result belongs to. Without them a local
            // best cannot be compared with, or reconciled against, any cloud profile.
            if (owner != null)
            {
                jw.Prop("userId", owner.UserId);
                jw.Prop("isGuest", owner.IsGuest);
                jw.Prop("serverHost", owner.ServerHost ?? "");
            }

            jw.BeginKeyObject("counts");
            jw.Prop("fast", s.FastCount);
            jw.Prop("late", s.LateCount);
            jw.Prop("critical", s.CriticalCount);
            jw.Prop("perfect", s.PerfectCount);
            jw.Prop("great", s.GreatCount);
            jw.Prop("good", s.GoodCount);
            jw.Prop("miss", s.MissCount);
            jw.EndObject();

            jw.BeginKeyObject("timing");
            jw.Prop("hitCount", a.HitCount);
            jw.Prop("meanErrorMs", a.MeanErrorMs, 3);
            jw.Prop("biweightCenterMs", a.BiweightCenterMs, 3);
            jw.Prop("stdDevMs", a.StdDevMs, 3);
            jw.Prop("madSpreadMs", a.MadSpreadMs, 3);
            jw.Prop("buttonMeanMs", a.ButtonMeanMs, 3);
            jw.Prop("touchMeanMs", a.TouchMeanMs, 3);
            jw.Prop("touchVsButtonMs", a.TouchVsButtonMs, 3);
            jw.Prop("suggestedDeltaBFrames", a.SuggestedDeltaBFrames, 1);
            jw.Prop("worstStretchStartMs", a.WorstStretchStartMs, 1);
            jw.Prop("worstStretchEndMs", a.WorstStretchEndMs, 1);
            jw.EndObject();

            jw.BeginKeyArray("missStretches");
            if (a.Stretches != null)
            {
                for (int i = 0; i < a.Stretches.Count; i++)
                {
                    var st = a.Stretches[i];
                    jw.BeginObject();
                    jw.Prop("startMs", st.StartMs, 1);
                    jw.Prop("endMs", st.EndMs, 1);
                    jw.Prop("missCount", st.MissCount);
                    jw.Prop("greatOrWorseCount", st.GreatOrWorseCount);
                    jw.Prop("lossWeight", st.LossWeight, 2);
                    jw.EndObject();
                }
            }
            jw.EndArray();

            jw.BeginKeyArray("notes");
            if (notes != null)
            {
                for (int i = 0; i < notes.Count; i++)
                {
                    var n = notes[i];
                    jw.BeginObject();
                    jw.Prop("index", n.NoteIndex);
                    jw.Prop("chartMs", double.IsNaN(n.ChartMs) ? 0.0 : n.ChartMs, 2);
                    jw.Prop("kind", n.Kind.ToString());
                    jw.Prop("position", n.Position);
                    jw.Prop("grade", n.Grade.ToString());
                    jw.PropNullableDouble("errorMs", n.ErrorMs, 2);
                    jw.Prop("timeout", n.Timeout);
                    jw.Prop("isBreak", n.IsBreak);
                    jw.Prop("isEx", n.IsEx);
                    jw.Prop("adjustMs", n.AdjustMs, 2);
                    jw.Prop("judgeFrames", n.JudgeFrames, 2);
                    jw.EndObject();
                }
            }
            jw.EndArray();

            jw.EndObject();
            return jw.ToString();
        }

        private string SerializeSummaries(string updatedUtc)
        {
            var jw = new JsonWriter(32768);
            jw.BeginObject();
            jw.Prop("version", 1);
            jw.Prop("updatedAtUtc", updatedUtc ?? DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));

            jw.BeginKeyObject("charts");
            var sortedKeys = new List<string>(_charts.Keys);
            sortedKeys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < sortedKeys.Count; i++)
            {
                var c = _charts[sortedKeys[i]];
                jw.BeginKeyObject(sortedKeys[i]);
                jw.Prop("musicId", c.MusicId);
                jw.Prop("difficulty", c.Difficulty);
                jw.Prop("title", c.Title ?? "");
                jw.Prop("levelDecimal", c.LevelDecimal, 1);
                jw.Prop("playCount", c.PlayCount);
                jw.Prop("bestAchievement", c.BestAchievement);
                jw.Prop("bestDxScore", c.BestDxScore);
                jw.Prop("maxDxScore", c.MaxDxScore);
                jw.Prop("lastPlayedUtc", c.LastPlayedUtc ?? "");
                jw.Prop("meanErrorMs", c.MeanErrorMs, 3);
                jw.Prop("stdDevMs", c.StdDevMs, 3);
                jw.Prop("suggestedDeltaBFrames", c.SuggestedDeltaBFrames, 1);
                jw.Prop("touchVsButtonMs", c.TouchVsButtonMs, 3);
                jw.Prop("worstStretchStartMs", c.WorstStretchStartMs, 1);
                jw.Prop("worstStretchEndMs", c.WorstStretchEndMs, 1);
                jw.EndObject();
            }
            jw.EndObject();

            jw.BeginKeyArray("radar");
            if (_latestRadar != null)
            {
                for (int i = 0; i < _latestRadar.Count; i++)
                {
                    var r = _latestRadar[i];
                    jw.BeginObject();
                    jw.Prop("musicId", r.MusicId);
                    jw.Prop("difficulty", r.Difficulty);
                    jw.Prop("title", r.Title ?? "");
                    jw.Prop("levelDecimal", r.LevelDecimal, 1);
                    jw.Prop("currentAchievement", r.CurrentAchievement);
                    jw.Prop("targetAchievement", r.TargetAchievement);
                    jw.Prop("remainingAchievement", r.RemainingAchievement);
                    jw.Prop("nextRank", r.NextRank ?? "");
                    jw.Prop("ratingGain", r.RatingGain);
                    jw.Prop("targetSingleRate", r.TargetSingleRate);
                    jw.Prop("isNewVersion", r.IsNewVersion);
                    jw.EndObject();
                }
            }
            jw.EndArray();

            jw.EndObject();
            return jw.ToString();
        }

        private static string SerializePlayerSnapshot(CapturedPlayerSnapshot s)
        {
            var jw = new JsonWriter(65536);
            jw.BeginObject();
            jw.Prop("version", 1);
            jw.Prop("capturedAtUtc", s.CapturedAtUtc);
            jw.Prop("phase", s.Phase);
            jw.Prop("isGuest", s.IsGuest);
            jw.Prop("userId", s.UserId);
            jw.Prop("playerName", s.PlayerName);
            jw.Prop("userName", s.PlayerName);
            jw.Prop("rating", s.Rating);
            jw.Prop("highestRating", s.HighestRating);
            jw.Prop("oldRating", s.OldRating);
            jw.Prop("newRating", s.NewRating);
            jw.Prop("playCount", s.PlayCount);
            jw.Prop("currentPlayCount", s.CurrentPlayCount);
            jw.Prop("lastPlayDate", s.LastPlayDate);
            jw.Prop("equipIconId", s.EquipIconId);
            jw.Prop("equipPlateId", s.EquipPlateId);
            jw.Prop("equipTitleId", s.EquipTitleId);
            jw.Prop("equipPartnerId", s.EquipPartnerId);
            jw.Prop("equipFrameId", s.EquipFrameId);

            // Flat B50 array matching PlayerCareer.LoadAmeSnapshot (GetList(root, "b50"))
            jw.BeginKeyArray("b50");
            for (int i = 0; i < s.CombinedB50.Count; i++)
                WriteB50Row(jw, s.CombinedB50[i]);
            jw.EndArray();

            // Split B35 + B15 breakdown for detailed Sanctuary views
            uint stdSum = 0, dxSum = 0;
            for (int i = 0; i < s.StandardTop35.Count; i++) stdSum += s.StandardTop35[i].SingleRate;
            for (int i = 0; i < s.DxTop15.Count; i++) dxSum += s.DxTop15[i].SingleRate;

            jw.BeginKeyObject("b50Breakdown");
            jw.Prop("standardSum", stdSum);
            jw.Prop("dxSum", dxSum);
            jw.Prop("total", stdSum + dxSum);
            jw.BeginKeyArray("standardTop35");
            for (int i = 0; i < s.StandardTop35.Count; i++)
                WriteB50Row(jw, s.StandardTop35[i]);
            jw.EndArray();
            jw.BeginKeyArray("dxTop15");
            for (int i = 0; i < s.DxTop15.Count; i++)
                WriteB50Row(jw, s.DxTop15[i]);
            jw.EndArray();
            jw.EndObject();

            // Full per-chart constellation matching PlayerCareer.LoadAmeSnapshot (GetList(root, "musicDetails"))
            jw.BeginKeyArray("musicDetails");
            for (int i = 0; i < s.MusicDetails.Count; i++)
            {
                var m = s.MusicDetails[i];
                jw.BeginObject();
                jw.Prop("musicId", m.MusicId);
                jw.Prop("level", m.Level);
                jw.Prop("achievement", m.Achievement);
                jw.Prop("deluxscoreMax", m.DeluxscoreMax);
                jw.Prop("comboStatus", m.ComboStatus);
                jw.Prop("syncStatus", m.SyncStatus);
                jw.Prop("scoreRank", m.ScoreRank);
                jw.Prop("playCount", m.PlayCount);
                jw.EndObject();
            }
            jw.EndArray();

            jw.EndObject();
            return jw.ToString();
        }

        private static void WriteB50Row(JsonWriter jw, SnapshotB50Row r)
        {
            jw.BeginObject();
            jw.Prop("rank", r.Rank);
            jw.Prop("musicId", r.MusicId);
            jw.Prop("level", r.Level);
            jw.Prop("title", r.Title ?? "");
            jw.Prop("levelDecimal", r.LevelDecimal, 1);
            jw.Prop("achievement", r.Achievement);
            jw.Prop("deluxscoreMax", r.DeluxscoreMax);
            jw.Prop("maxDxScore", r.MaxDxScore);
            jw.Prop("comboStatus", r.ComboStatus);
            jw.Prop("syncStatus", r.SyncStatus);
            jw.Prop("scoreRank", r.ScoreRank);
            jw.Prop("romVersion", r.RomVersion);
            jw.Prop("singleRate", r.SingleRate);
            jw.Prop("isNew", r.IsNew);
            jw.EndObject();
        }

        private static string ChartKey(int musicId, int difficulty) =>
            musicId.ToString(CultureInfo.InvariantCulture) + ":" + difficulty.ToString(CultureInfo.InvariantCulture);

        private static string ReadStr(Dictionary<string, object> d, string k) =>
            d.TryGetValue(k, out var v) && v != null ? v.ToString() : "";

        private static int ReadInt(Dictionary<string, object> d, string k) =>
            (int)Math.Round(ReadDouble(d, k));

        private static double ReadDouble(Dictionary<string, object> d, string k)
        {
            if (!d.TryGetValue(k, out var v) || v == null) return 0.0;
            if (v is double db) return db;
            return double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double p) ? p : 0.0;
        }
    }
}
