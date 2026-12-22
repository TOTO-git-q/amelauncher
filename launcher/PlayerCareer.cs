using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Ame.Packages;

namespace AmeLauncher
{
    /// <summary>
    /// The active card's scores as the library shows them: the merged bests of the score book, with the name,
    /// rating and best 50 the game last worked out.
    /// </summary>
    internal static class PlayerCareer
    {
        private static readonly object Gate = new object();
        private static string _stamp;
        private static ScoreBook.Pages _pages;
        private static Dictionary<long, ChartScore> _best;
        private static PlayerDto _shown;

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

        internal static ScoreBook Book => new ScoreBook(LauncherPaths.SavesDir);

        internal static IEnumerable<KeyValuePair<string, string>> Wallet(AmeConfig cfg) =>
            (cfg?.Aime?.Cards ?? new List<AmeCard>()).Where(c => c != null).Select(c => new KeyValuePair<string, string>(c.Name, c.AccessCode));

        /// <summary>The 20 digits the kernel swipes, or "".</summary>
        internal static string ActiveCode(AmeConfig cfg) => CardWallet.Active(cfg?.Aime?.ActiveCard, Wallet(cfg));

        internal static string PersonOf(AmeConfig cfg) => ScoreBook.PersonOf(ActiveCode(cfg));

        /// <summary>The book and this player's merged bests; read again only when a file of the book changed.</summary>
        internal static void Load(AmeConfig cfg, out string person, out ScoreBook.Pages pages, out Dictionary<long, ChartScore> best)
        {
            lock (Gate)
            {
                var book = Book;
                person = PersonOf(cfg);
                string stamp = person + "|" + book.Version();
                if (_stamp != stamp)
                {
                    _pages = book.Read();
                    _best = _pages.Best(person);
                    _shown = Show(_pages, _best, person);
                    _stamp = stamp;
                }
                pages = _pages;
                best = _best;
            }
        }

        internal static PlayerDto Read(AmeConfig cfg)
        {
            Load(cfg, out _, out _, out _);
            lock (Gate) return _shown;
        }

        private static PlayerDto Show(ScoreBook.Pages pages, Dictionary<long, ChartScore> best, string person)
        {
            var profile = pages.ProfileOf(person);
            if (profile == null && best.Count == 0) return null;
            var player = new PlayerDto();
            if (profile != null)
            {
                player.name = profile.Name.Trim();
                player.rating = (int)profile.Rating;
                player.highestRating = (int)profile.HighestRating;
                player.playCount = profile.PlayCount;
                player.lastPlay = profile.At;
                player.b50 = profile.Best.Select(b => new B50EntryDto { musicId = b.Music, level = b.Level, ach = Percent(b.Achievement), isNew = b.New }).ToArray();
            }
            foreach (var song in best.Values.Where(r => r.Achievement != 0 || r.Plays != 0).GroupBy(r => r.Music))
            {
                var levels = song.OrderBy(r => r.Level).Select(r => new LevelScoreDto
                {
                    level = r.Level, ach = Percent(r.Achievement), combo = r.Combo, sync = r.Sync, dx = (int)r.Dx, plays = (int)r.Plays,
                }).ToArray();
                player.scores[song.Key.ToString()] = new SongScoreDto
                {
                    bestAch = levels.Max(l => l.ach), bestCombo = levels.Max(l => l.combo),
                    bestSync = levels.OrderByDescending(l => ChartScore.SyncRank(l.sync)).First().sync,
                    plays = levels.Sum(l => Math.Max(1, l.plays)), levels = levels,
                };
            }
            player.playedSongs = player.scores.Count;
            player.sssPlusCount = player.scores.Values.Count(s => s.bestAch >= 100.5);
            return player;
        }

        internal static double Percent(uint achievement) => Math.Round(achievement / 10000.0, 4);

        /// <summary>
        /// First use: earlier saves go into the book, and so do the scores SinMod's offline cache kept for this
        /// very card. The game folder is only read.
        /// </summary>
        internal static string Start(string packageDir, AmeConfig cfg)
        {
            var book = Book;
            if (book.Started) return null;
            string server = (cfg.Network?.Server ?? "").Trim().ToLowerInvariant();
            var people = Wallet(cfg).Select(c => ScoreBook.PersonOf(c.Value)).Where(p => p.Length != 0).Distinct().ToList();
            string taken = book.Start(server, people);
            if (taken == null) return null;
            try { TakeOfflineCache(book, packageDir, cfg); }
            catch (Exception ex) { taken += "; offline cache not read: " + ex.Message; }
            return taken;
        }

        private static void TakeOfflineCache(ScoreBook book, string packageDir, AmeConfig cfg)
        {
            string users = string.IsNullOrWhiteSpace(packageDir) ? "" : Path.Combine(packageDir, "LocalAssets", "OfflineCache", "users");
            if (!Directory.Exists(users)) return;
            var cards = Wallet(cfg).Where(c => CardWallet.IsCode(c.Value)).GroupBy(c => CardWallet.Digits(c.Value)).ToDictionary(g => g.Key, g => ScoreBook.PersonOf(g.Key));
            foreach (string dir in Directory.GetDirectories(users))
            {
                string data = Path.Combine(dir, "GetUserDataApi.json"), music = Path.Combine(dir, "music_merged.json");
                if (!File.Exists(data) || !File.Exists(music)) continue;
                var user = Json.Child(AmeJson.Parse(File.ReadAllText(data, Encoding.UTF8)) as JsonObject, "userData");
                if (!cards.TryGetValue(CardWallet.Digits(Json.Text(user, "accessCode")), out string person)) continue;
                var has = book.Read().Best(person);
                var batch = new ScoreBook.Batch { Kind = ScoreBook.FromCache, Label = "SinMod 离线缓存", Person = person };
                foreach (var song in Json.Objects(AmeJson.Parse(File.ReadAllText(music, Encoding.UTF8)) as JsonObject, "userMusicList"))
                    foreach (var row in Json.Objects(song, "userMusicDetailList"))
                    {
                        var score = new ChartScore
                        {
                            Music = (int)Json.Long(row, "musicId"), Achievement = (uint)Json.Long(row, "achievement"), Dx = (uint)Json.Long(row, "deluxscoreMax"),
                            Combo = (int)Json.Long(row, "comboStatus"), Sync = (int)Json.Long(row, "syncStatus"), Plays = (uint)Json.Long(row, "playCount"),
                        };
                        // The wire says 10 for a 宴 chart; the game's own table keeps them at 0.
                        score.Level = score.Music >= 100000 ? 0 : (int)Json.Long(row, "level");
                        has.TryGetValue(score.Key, out var known);
                        if (score.Achievement != 0 && score.Beats(known)) batch.Rows.Add(score);
                    }
                if (batch.Rows.Count != 0) book.AddBatch(batch, "offline-cache-" + person.Substring(0, 8) + ".jsonl");
            }
        }
    }
}
