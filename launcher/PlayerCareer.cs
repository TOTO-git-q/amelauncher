using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace AmeLauncher
{
    /// <summary>
    /// Reads player career, B50 constellation, and per-song scores from:
    /// 1) dist\saves\playlog\player_snapshot.json + summaries.json (written live by ame-stats native plugin)
    /// 2) fallback/merge with Package\LocalAssets\OfflineCache\users\* (existing local career cache)
    /// Zero writes to game package!
    /// </summary>
    internal static class PlayerCareer
    {
        private static readonly object Gate = new object();
        private static string _cacheStamp;
        private static PlayerDto _cached;

        internal sealed class LevelScoreDto
        {
            public int level { get; set; }
            public double ach { get; set; }
            public int combo { get; set; }
            public int sync { get; set; }
            public int dx { get; set; }
            public int plays { get; set; }
        }

        internal sealed class SongScoreDto
        {
            public double bestAch { get; set; }
            public int bestCombo { get; set; }
            public int bestSync { get; set; }
            public int plays { get; set; }
            public LevelScoreDto[] levels { get; set; }
        }

        internal sealed class B50EntryDto
        {
            public int musicId { get; set; }
            public int level { get; set; }
            public double ach { get; set; }
            public bool isNew { get; set; }
        }

        internal sealed class PlayerDto
        {
            public string name { get; set; } = "";
            public int rating { get; set; }
            public int highestRating { get; set; }
            public int playCount { get; set; }
            public string lastPlay { get; set; } = "";
            public int playedSongs { get; set; }
            public int sssPlusCount { get; set; }
            public B50EntryDto[] b50 { get; set; } = Array.Empty<B50EntryDto>();
            public Dictionary<string, SongScoreDto> scores { get; set; } = new Dictionary<string, SongScoreDto>();
        }

        internal static void Invalidate()
        {
            lock (Gate) { _cacheStamp = null; _cached = null; }
        }

        internal static PlayerDto Read(string packageDir, AmeConfig cfg)
        {
            string snapFile = Path.Combine(LauncherPaths.SavesDir, "playlog", "player_snapshot.json");
            string sumFile = Path.Combine(LauncherPaths.SavesDir, "playlog", "summaries.json");
            string offlineDir = PickOfflineUserDir(packageDir, cfg);

            string offMusic = offlineDir == null ? null : Path.Combine(offlineDir, "music_merged.json");
            string offData = offlineDir == null ? null : Path.Combine(offlineDir, "GetUserDataApi.json");
            string offRating = offlineDir == null ? null : Path.Combine(offlineDir, "GetUserRatingApi.json");

            string stamp = $"{Ticks(snapFile)}|{Ticks(sumFile)}|{offlineDir}|{Ticks(offMusic)}|{Ticks(offData)}|{Ticks(offRating)}";
            lock (Gate)
            {
                if (_cacheStamp == stamp) return _cached;
            }

            var perSong = new Dictionary<int, List<LevelScoreDto>>();
            var dto = new PlayerDto();
            var json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

            // 1. Base career from OfflineCache if available
            if (offlineDir != null)
            {
                LoadOfflineProfile(json, offData, offRating, offMusic, dto, perSong);
            }

            // 2. Live snapshot from ame-stats (supersedes profile header & merges newer scores)
            if (File.Exists(snapFile))
            {
                LoadAmeSnapshot(json, snapFile, dto, perSong);
            }

            // 3. Per-chart rolling summaries from ame-stats
            if (File.Exists(sumFile))
            {
                LoadAmeSummaries(json, sumFile, perSong);
            }

            if (string.IsNullOrWhiteSpace(dto.name) && dto.rating <= 0 && perSong.Count == 0)
            {
                lock (Gate) { _cacheStamp = stamp; _cached = null; }
                return null;
            }

            int sssPlus = 0;
            var scores = new Dictionary<string, SongScoreDto>(perSong.Count);
            foreach (var kv in perSong)
            {
                var lvls = kv.Value.OrderBy(x => x.level).ToArray();
                double bestAch = 0;
                int bestCombo = 0, bestSync = 0, totalPlays = 0;
                foreach (var l in lvls)
                {
                    if (l.ach > bestAch) bestAch = l.ach;
                    if (l.combo > bestCombo) bestCombo = l.combo;
                    if (l.sync > bestSync) bestSync = l.sync;
                    totalPlays += Math.Max(1, l.plays);
                }
                if (bestAch >= 100.5) sssPlus++;
                scores[kv.Key.ToString()] = new SongScoreDto
                {
                    bestAch = bestAch,
                    bestCombo = bestCombo,
                    bestSync = bestSync,
                    plays = totalPlays,
                    levels = lvls
                };
            }

            dto.scores = scores;
            dto.playedSongs = scores.Count;
            dto.sssPlusCount = sssPlus;

            lock (Gate)
            {
                _cacheStamp = stamp;
                _cached = dto;
            }
            return dto;
        }

        private static void MergeLevel(Dictionary<int, List<LevelScoreDto>> perSong, int mid, LevelScoreDto incoming)
        {
            if (mid <= 0 || incoming == null || (incoming.ach <= 0 && incoming.plays <= 0)) return;
            if (!perSong.TryGetValue(mid, out var list))
                perSong[mid] = list = new List<LevelScoreDto>(4);
            int idx = list.FindIndex(x => x.level == incoming.level);
            if (idx >= 0)
            {
                var cur = list[idx];
                if (incoming.ach >= cur.ach)
                {
                    incoming.plays = Math.Max(incoming.plays, cur.plays);
                    incoming.combo = Math.Max(incoming.combo, cur.combo);
                    incoming.sync = Math.Max(incoming.sync, cur.sync);
                    incoming.dx = Math.Max(incoming.dx, cur.dx);
                    list[idx] = incoming;
                }
            }
            else list.Add(incoming);
        }

        private static void LoadOfflineProfile(JavaScriptSerializer json, string dataFile, string ratingFile,
            string musicFile, PlayerDto dto, Dictionary<int, List<LevelScoreDto>> perSong)
        {
            try
            {
                if (File.Exists(dataFile))
                {
                    var root = json.DeserializeObject(File.ReadAllText(dataFile, Encoding.UTF8)) as IDictionary<string, object>;
                    if (GetDict(root, "userData") is IDictionary<string, object> ud)
                    {
                        dto.name = GetStr(ud, "userName").Trim();
                        dto.rating = GetInt(ud, "playerRating");
                        dto.highestRating = GetInt(ud, "highestRating");
                        dto.playCount = GetInt(ud, "playCount");
                        dto.lastPlay = GetStr(ud, "lastPlayDate");
                    }
                }
                if (File.Exists(ratingFile))
                {
                    var root = json.DeserializeObject(File.ReadAllText(ratingFile, Encoding.UTF8)) as IDictionary<string, object>;
                    if (GetDict(root, "userRating") is IDictionary<string, object> ur)
                    {
                        int r = GetInt(ur, "rating");
                        if (r > 0 && dto.rating == 0) dto.rating = r;
                        var b50 = new List<B50EntryDto>(50);
                        AppendB50(b50, GetList(ur, "ratingList"), false);
                        AppendB50(b50, GetList(ur, "newRatingList"), true);
                        if (b50.Count > 0) dto.b50 = b50.ToArray();
                    }
                }
                if (File.Exists(musicFile))
                {
                    var root = json.DeserializeObject(File.ReadAllText(musicFile, Encoding.UTF8)) as IDictionary<string, object>;
                    if (GetList(root, "userMusicList") is IEnumerable outer)
                    {
                        foreach (var bucket in outer)
                        {
                            if (!(bucket is IDictionary<string, object> bDict)) continue;
                            if (!(GetList(bDict, "userMusicDetailList") is IEnumerable details)) continue;
                            foreach (var item in details)
                            {
                                if (!(item is IDictionary<string, object> d)) continue;
                                int mid = GetInt(d, "musicId");
                                int achRaw = GetInt(d, "achievement");
                                int plays = GetInt(d, "playCount");
                                if (mid <= 0 || (achRaw <= 0 && plays <= 0)) continue;
                                MergeLevel(perSong, mid, new LevelScoreDto
                                {
                                    level = GetInt(d, "level"),
                                    ach = NormalizeAch(achRaw),
                                    combo = GetInt(d, "comboStatus"),
                                    sync = GetInt(d, "syncStatus"),
                                    dx = GetInt(d, "deluxscoreMax"),
                                    plays = plays
                                });
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private static void LoadAmeSnapshot(JavaScriptSerializer json, string snapFile, PlayerDto dto,
            Dictionary<int, List<LevelScoreDto>> perSong)
        {
            try
            {
                var root = json.DeserializeObject(File.ReadAllText(snapFile, Encoding.UTF8)) as IDictionary<string, object>;
                if (root == null) return;
                string name = GetStr(root, "playerName");
                if (string.IsNullOrWhiteSpace(name)) name = GetStr(root, "name");
                if (!string.IsNullOrWhiteSpace(name)) dto.name = name.Trim();

                int rating = GetInt(root, "rating");
                if (rating > 0) dto.rating = rating;
                int pc = GetInt(root, "playCount");
                if (pc > dto.playCount) dto.playCount = pc;

                if (GetList(root, "b50") is IEnumerable b50Raw)
                {
                    var b50 = new List<B50EntryDto>(50);
                    foreach (var item in b50Raw)
                    {
                        if (!(item is IDictionary<string, object> d)) continue;
                        int mid = GetInt(d, "musicId");
                        if (mid <= 0) continue;
                        double ach = NormalizeAch(GetDouble(d, "achievement", GetDouble(d, "ach", 0)));
                        b50.Add(new B50EntryDto
                        {
                            musicId = mid,
                            level = GetInt(d, "level", GetInt(d, "difficulty")),
                            ach = ach,
                            isNew = GetBool(d, "isNew")
                        });
                    }
                    if (b50.Count > 0) dto.b50 = b50.ToArray();
                }

                var details = GetList(root, "musicDetails") ?? GetList(root, "scores");
                if (details != null)
                {
                    foreach (var item in details)
                    {
                        if (!(item is IDictionary<string, object> d)) continue;
                        int mid = GetInt(d, "musicId");
                        double rawAch = GetDouble(d, "achievement", GetDouble(d, "ach", 0));
                        int plays = GetInt(d, "playCount", GetInt(d, "plays", 1));
                        if (mid <= 0 || rawAch <= 0) continue;
                        MergeLevel(perSong, mid, new LevelScoreDto
                        {
                            level = GetInt(d, "level", GetInt(d, "difficulty")),
                            ach = NormalizeAch(rawAch),
                            combo = GetInt(d, "comboStatus", GetInt(d, "combo")),
                            sync = GetInt(d, "syncStatus", GetInt(d, "sync")),
                            dx = GetInt(d, "deluxscoreMax", GetInt(d, "dx")),
                            plays = plays
                        });
                    }
                }
            }
            catch { }
        }

        private static void LoadAmeSummaries(JavaScriptSerializer json, string sumFile,
            Dictionary<int, List<LevelScoreDto>> perSong)
        {
            try
            {
                var root = json.DeserializeObject(File.ReadAllText(sumFile, Encoding.UTF8)) as IDictionary<string, object>;
                if (GetDict(root, "charts") is IDictionary<string, object> charts)
                {
                    foreach (var kv in charts)
                    {
                        if (!(kv.Value is IDictionary<string, object> d)) continue;
                        int mid = GetInt(d, "musicId");
                        int diff = GetInt(d, "difficulty", GetInt(d, "level"));
                        double ach = NormalizeAch(GetDouble(d, "bestAchievement", GetDouble(d, "ach", 0)));
                        int plays = GetInt(d, "playCount", 1);
                        if (mid <= 0 || ach <= 0) continue;
                        MergeLevel(perSong, mid, new LevelScoreDto
                        {
                            level = diff,
                            ach = ach,
                            dx = GetInt(d, "bestDxScore"),
                            plays = plays
                        });
                    }
                }
            }
            catch { }
        }

        private static void AppendB50(List<B50EntryDto> dst, IEnumerable list, bool isNew)
        {
            if (list == null) return;
            foreach (var item in list)
            {
                if (!(item is IDictionary<string, object> d)) continue;
                int mid = GetInt(d, "musicId");
                double ach = NormalizeAch(GetDouble(d, "achievement", GetDouble(d, "ach", 0)));
                if (mid <= 0 || ach <= 0) continue;
                dst.Add(new B50EntryDto
                {
                    musicId = mid,
                    level = GetInt(d, "level"),
                    ach = ach,
                    isNew = isNew
                });
            }
        }

        private static double NormalizeAch(double raw)
        {
            if (raw <= 0) return 0;
            // SDEZ stores 100.5000% as 1005000 integer; UI expects percentage 100.5000
            return raw > 200.0 ? Math.Round(raw / 10000.0, 4) : Math.Round(raw, 4);
        }

        private static string PickOfflineUserDir(string packageDir, AmeConfig cfg)
        {
            if (string.IsNullOrWhiteSpace(packageDir)) return null;
            string usersRoot = Path.Combine(packageDir, "LocalAssets", "OfflineCache", "users");
            if (!Directory.Exists(usersRoot)) return null;

            string activeCode = ResolveActiveAccessCode(packageDir, cfg);
            string[] dirs;
            try { dirs = Directory.GetDirectories(usersRoot); }
            catch { return null; }
            if (dirs.Length == 0) return null;

            var json = new JavaScriptSerializer();
            string bestDir = null;
            long bestTicks = -1;
            foreach (var dir in dirs)
            {
                string dataPath = Path.Combine(dir, "GetUserDataApi.json");
                string musicPath = Path.Combine(dir, "music_merged.json");
                if (!File.Exists(dataPath) && !File.Exists(musicPath)) continue;

                if (!string.IsNullOrEmpty(activeCode) && File.Exists(dataPath))
                {
                    try
                    {
                        var root = json.DeserializeObject(File.ReadAllText(dataPath, Encoding.UTF8)) as IDictionary<string, object>;
                        string code = GetStr(GetDict(root, "userData"), "accessCode").Trim();
                        if (string.Equals(code, activeCode, StringComparison.OrdinalIgnoreCase))
                            return dir;
                    }
                    catch { }
                }

                long t = Math.Max(Ticks(musicPath), Ticks(dataPath));
                if (t > bestTicks) { bestTicks = t; bestDir = dir; }
            }
            return bestDir;
        }

        internal static string ResolveActiveAccessCode(string packageDir, AmeConfig cfg)
        {
            var aime = cfg?.Aime;
            if (aime != null)
            {
                if (!string.IsNullOrWhiteSpace(aime.ActiveCard) && aime.ActiveCard.Trim().Length == 20 && aime.ActiveCard.Trim().All(char.IsDigit))
                    return aime.ActiveCard.Trim();
                var hit = aime.Cards?.FirstOrDefault(c => c != null &&
                    string.Equals(c.Name, aime.ActiveCard, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(c.AccessCode));
                if (hit != null) return hit.AccessCode.Trim();
                var first = aime.Cards?.FirstOrDefault(c => c != null && !string.IsNullOrWhiteSpace(c.AccessCode));
                if (first != null) return first.AccessCode.Trim();
            }
            if (!string.IsNullOrWhiteSpace(packageDir))
            {
                try
                {
                    string aimeTxt = Path.Combine(packageDir, "DEVICE", "aime.txt");
                    if (File.Exists(aimeTxt)) return File.ReadAllText(aimeTxt, Encoding.UTF8).Trim();
                }
                catch { }
            }
            return null;
        }

        private static long Ticks(string path)
        {
            try { return !string.IsNullOrEmpty(path) && File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0L; }
            catch { return 0L; }
        }

        private static IDictionary<string, object> GetDict(IDictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out var v) ? v as IDictionary<string, object> : null;

        private static IEnumerable GetList(IDictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out var v) && !(v is string) ? v as IEnumerable : null;

        private static string GetStr(IDictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out var v) && v != null ? v.ToString() : "";

        private static int GetInt(IDictionary<string, object> d, string key, int fallback = 0)
        {
            if (d == null || !d.TryGetValue(key, out var v) || v == null) return fallback;
            if (v is int i) return i;
            if (v is long l) return (int)l;
            return int.TryParse(v.ToString(), out int p) ? p : fallback;
        }

        private static double GetDouble(IDictionary<string, object> d, string key, double fallback = 0)
        {
            if (d == null || !d.TryGetValue(key, out var v) || v == null) return fallback;
            if (v is double db) return db;
            if (v is float f) return f;
            if (v is int i) return i;
            if (v is long l) return l;
            return double.TryParse(v.ToString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double p) ? p : fallback;
        }

        private static bool GetBool(IDictionary<string, object> d, string key)
        {
            if (d == null || !d.TryGetValue(key, out var v) || v == null) return false;
            if (v is bool b) return b;
            return string.Equals(v.ToString(), "true", StringComparison.OrdinalIgnoreCase) || v.ToString() == "1";
        }
    }
}
