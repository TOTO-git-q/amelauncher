using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Ame.Packages;

namespace AmeLauncher
{
    /// <summary>
    /// The score card in Settings: what the book holds for the active card, which bests still wait for the cloud,
    /// and tables in and out.
    /// </summary>
    internal static class ScoreDesk
    {
        private static string LedgerPath => Path.Combine(LauncherPaths.SavesDir, "score-ledger.json");
        private static string ExportFolder => Path.Combine(PlayerCareer.Book.Folder, "export");

        internal static object State(AmeConfig cfg, IReadOnlyDictionary<int, Track> songs)
        {
            PlayerCareer.Load(cfg, out string person, out var pages, out var best);
            var profile = pages.ProfileOf(person);
            var accounts = pages.AccountsOf(person);
            var target = Target(cfg, pages, person);
            var plays = pages.PlaysOf(person).ToList();
            var others = person.Length == 0 ? new List<ChartScore>() : Unclaimed(pages, best);
            string Title(int music) => songs != null && songs.TryGetValue(music, out var song) ? song.title : "#" + music.ToString(CultureInfo.InvariantCulture);
            return new
            {
                card = person.Length == 0 ? "" : CardName(cfg),
                charts = best.Values.Count(r => r.Achievement != 0),
                plays = plays.Count,
                offlinePlays = plays.Count(p => p.User == 0),
                rating = profile == null ? 0 : (int)profile.Rating,
                ratingAt = profile?.At ?? "",
                ratingOffline = profile?.Source == ScoreBook.Offline,
                server = ServerName(cfg, (cfg.Network.Server ?? "").Trim()),
                clouds = accounts.Select(a => new { server = ServerName(cfg, a.Server), at = a.At, charts = a.Rows.Count, fromGame = a.FromGame, current = a == target }).ToArray(),
                waiting = Waiting(cfg, pages, person, best).Select(w => new
                {
                    musicId = w.Now.Music, level = w.Now.Level, title = Title(w.Now.Music), at = w.Now.At,
                    server = ServerName(cfg, w.Server), state = w.State, canDisown = w.Local,
                    before = w.CloudKnown ? Row(w.Cloud) : null, after = Row(w.Now), cloudKnown = w.CloudKnown,
                }).ToArray(),
                recent = plays.OrderByDescending(p => p.Score.At, StringComparer.Ordinal).Take(RecentPlays).Select(p => new
                {
                    musicId = p.Score.Music, level = p.Score.Level, title = Title(p.Score.Music), at = p.Score.At,
                    place = Place(cfg, p), score = Row(p.Score), best = p.Score.Achievement != 0 && p.Score.Achievement == best[p.Score.Key].Achievement,
                }).ToArray(),
                notMine = pages.NotMine.Where(n => n.Person == person).Select(n => new { musicId = n.Music, level = n.Level, title = Title(n.Music) }).ToArray(),
                unclaimed = others.Count,
                batches = pages.Batches.Where(b => b.Person == person && b.Person.Length != 0).OrderByDescending(b => b.At, StringComparer.Ordinal)
                    .Select(b => new { file = b.File, kind = b.Kind, label = b.Kind == ScoreBook.LeftServer ? ServerName(cfg, b.Label) : b.Label, at = b.At, charts = b.Rows.Count }).ToArray(),
                unreadable = pages.Unreadable,
                carryOver = cfg.Gameplay.ScoreCarryOver,
                offlineScores = cfg.Gameplay.OfflineScores,
                autoSave = cfg.Gameplay.ScoreAutoSave,
            };
        }

        private const int RecentPlays = 30;

        private static string Place(AmeConfig cfg, ScoreBook.Play play) => play.Server == ScoreBook.Offline ? "离线"
            : ServerName(cfg, play.Server) + (play.User == 0 ? "，游客局" : "");

        private static object Row(ChartScore r) => r == null ? null : new { ach = PlayerCareer.Percent(r.Achievement), dx = (int)r.Dx, combo = r.Combo, sync = r.Sync };

        internal static string CardName(AmeConfig cfg)
        {
            string code = PlayerCareer.ActiveCode(cfg);
            return cfg.Aime.Cards.FirstOrDefault(c => c != null && CardWallet.Digits(c.AccessCode) == code)?.Name ?? "****" + code.Substring(16);
        }

        internal static string ServerName(AmeConfig cfg, string server)
        {
            bool Same(string s) => string.Equals((s ?? "").Trim(), server, StringComparison.OrdinalIgnoreCase);
            if (Same("play.mumur.net")) return "MuNET";
            var channel = cfg.Network.Profiles?.FirstOrDefault(p => p != null && Same(p.Server));
            return !string.IsNullOrWhiteSpace(channel?.Name) ? channel.Name : server.Length == 0 ? "服务器" : server;
        }

        private sealed class Wait
        {
            internal ChartScore Now, Cloud;
            internal string Server, State;
            internal bool CloudKnown, Local;
        }

        /// <summary>
        /// Bests this computer has and the account's last download did not, with what will happen to each.
        /// </summary>
        private static IEnumerable<Wait> Waiting(AmeConfig cfg, ScoreBook.Pages pages, string person, Dictionary<long, ChartScore> best)
        {
            var account = Target(cfg, pages, person);
            if (account == null) return Enumerable.Empty<Wait>();
            var made = pages.Made(person);
            var claimed = new HashSet<long>(pages.PlaysOf(person).Where(p => p.User == 0).Select(p => p.Score.Key)
                .Concat(pages.Batches.Where(b => b.Kind == ScoreBook.FromGuest && b.Person == person).SelectMany(b => b.Rows).Select(r => r.Key)));
            var rows = pages.Ledger.Where(r => r.User == account.User && r.Server == account.Server).ToDictionary(r => r.Score.Key);
            var list = new List<Wait>();
            foreach (long key in rows.Keys.Union(made.Keys))
            {
                rows.TryGetValue(key, out var row);
                made.TryGetValue(key, out var mine);
                account.Rows.TryGetValue(key, out var cloud);
                bool ahead = mine != null && mine.Beats(cloud);
                // A table taken from a running game may already include scores no server confirmed.
                bool known = !account.FromGame;
                if (row == null && !ahead) continue;
                if (row != null && !ahead && known && !row.Score.Beats(cloud)) continue;
                var now = (row?.Score ?? mine).Copy();
                if (mine != null) now.Raise(mine);
                // A better play since then starts over, whatever became of the row.
                bool queued = row != null && !(mine != null && mine.Beats(row.Score));
                list.Add(new Wait
                {
                    Now = now, Cloud = cloud, CloudKnown = known, Server = account.Server, Local = claimed.Contains(key),
                    State = queued ? row.Refused ? "refused" : row.Uploaded ? "sent" : "next" : cfg.Gameplay.ScoreCarryOver ? "next" : "off",
                });
            }
            return list.OrderByDescending(w => w.Now.At, StringComparer.Ordinal);
        }

        // The account of the server this channel logs in to; offline, the one seen last.
        private static ScoreBook.Account Target(AmeConfig cfg, ScoreBook.Pages pages, string person)
        {
            bool offline = string.Equals(cfg.Network.Mode, "offline", StringComparison.OrdinalIgnoreCase);
            string server = (cfg.Network.Server ?? "").Trim().ToLowerInvariant();
            return pages.AccountOf(person, server) ?? (offline ? pages.AccountsOf(person).FirstOrDefault() : null);
        }

        // Guest plays and old statistics nobody's card is tied to, where they beat what the player has.
        private static List<ChartScore> Unclaimed(ScoreBook.Pages pages, Dictionary<long, ChartScore> best) =>
            pages.Best("").Values.Where(r => r.Achievement != 0 && r.Beats(best.TryGetValue(r.Key, out var own) ? own : null)).ToList();

        /// <summary>One line for the check-up.</summary>
        internal static (string State, string Text) Health(AmeConfig cfg)
        {
            PlayerCareer.Load(cfg, out string person, out var pages, out var best);
            if (pages.Unreadable != 0) return ("warn", $"成绩账本有 {pages.Unreadable} 处读不出来，其余照常使用。");
            int waiting = Waiting(cfg, pages, person, best).Count(w => w.State == "next");
            return ("ok", $"成绩账本里有 {best.Values.Count(r => r.Achievement != 0)} 张谱面" + (waiting == 0 ? "。" : $"，{waiting} 条等下次联网登录时补传。"));
        }

        // ---- actions

        internal sealed class Result
        {
            internal bool Ok;
            /// <summary>What happened, or why nothing did, for the player.</summary>
            internal string Text = "";
            /// <summary>The batch to undo, when one was added.</summary>
            internal string File = "";
            internal string Folder = "";
            internal int Charts;
        }

        private static Result No(string why) => new Result { Text = why };

        internal static Result Claim(AmeConfig cfg)
        {
            PlayerCareer.Load(cfg, out string person, out var pages, out var best);
            if (person.Length == 0) return No("先在卡包里选一张卡。");
            var batch = new ScoreBook.Batch { Kind = ScoreBook.FromGuest, Label = CardName(cfg), Person = person };
            batch.Rows.AddRange(Unclaimed(pages, best));
            if (batch.Rows.Count == 0) return No("没有要归入的成绩。");
            string file = PlayerCareer.Book.AddBatch(batch);
            return new Result
            {
                Ok = true, File = file, Charts = batch.Rows.Count,
                Text = $"{batch.Rows.Count} 张谱面归到了「{batch.Label}」名下。" + (cfg.Gameplay.ScoreCarryOver ? "下次联网登录时补传。" : ""),
            };
        }

        internal static Result Undo(string file) => PlayerCareer.Book.UndoBatch(file)
            ? new Result { Ok = true, Text = "已撤销，这一批不再计入。" } : No("这一批已经不在了。");

        internal static Result SetNotMine(AmeConfig cfg, int music, int level, bool notMine, bool running)
        {
            if (running) return No("先退出游戏，再改这一条。");
            PlayerCareer.Load(cfg, out string person, out var pages, out _);
            var book = PlayerCareer.Book;
            book.SetNotMine(person, music, level, notMine);
            // What is left of the player's own plays is worked out again at the next login.
            if (notMine && File.Exists(LedgerPath))
            {
                var mine = pages.AccountsOf(person);
                new ScoreLedger(LedgerPath, (text, ex) => throw new IOException(text, ex))
                    .Forget(music, level, r => mine.Any(a => a.User == r.User && a.Server == r.Server));
            }
            return new Result { Ok = true, Text = notMine ? "记下了：这一条不是你打的，不上传，也不算进最好成绩。" : "已恢复这一条。" };
        }

        internal static Result Export(AmeConfig cfg, IReadOnlyDictionary<int, Track> songs)
        {
            if (songs == null || songs.Count == 0) return No("谱库还没读完，等一下再导出。");
            PlayerCareer.Load(cfg, out _, out _, out var best);
            var now = DateTime.UtcNow;
            var done = ScoreExchange.Export(best.Values, songs, Path.Combine(ExportFolder, now.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)), now);
            if (done.Charts == 0) return No("还没有能导出的成绩。");
            string text = $"导出了 {done.Charts} 张谱面：水鱼.csv、落雪.csv、MuNET.csv。";
            if (done.Custom != 0) text += $"\n{done.Custom} 张自制谱和宴谱没有写进去，查分网站不收。";
            if (done.NotInstalled != 0) text += $"\n{done.NotInstalled} 张谱面本机没装，查不到定数，没有写进去。";
            text += "\n落雪导入时会先清空那边已有的全部成绩，导入前想好。";
            return new Result { Ok = true, Text = text, Folder = done.Folder, Charts = done.Charts };
        }

        internal static Result Import(AmeConfig cfg, IReadOnlyDictionary<int, Track> songs, string path)
        {
            if (songs == null || songs.Count == 0) return No("谱库还没读完，等一下再导入。");
            PlayerCareer.Load(cfg, out string person, out _, out var best);
            if (person.Length == 0) return No("先在卡包里选一张卡，成绩要记在卡名下。");
            ScoreExchange.Imported table;
            try { table = ScoreExchange.Import(path, songs); }
            catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is UnauthorizedAccessException) { return No(ex.Message); }
            var batch = new ScoreBook.Batch { Kind = ScoreBook.FromCsv, Label = table.Format + " · " + Path.GetFileName(path), Person = person };
            var rows = new Dictionary<long, ChartScore>();
            foreach (var row in table.Rows) ScoreBook.Pages.Merge(rows, row);
            batch.Rows.AddRange(rows.Values);
            int better = rows.Values.Count(r => r.Achievement != 0 && r.Beats(best.TryGetValue(r.Key, out var own) ? own : null));
            // A table that adds nothing leaves nothing behind.
            string file = better == 0 ? "" : PlayerCareer.Book.AddBatch(batch);
            string text = $"读到 {table.Format} 的 {rows.Count} 张谱面，" + (better == 0 ? "没有比现在更好的，什么都没改。"
                : $"{better} 张比现在的好，已经并进「{CardName(cfg)}」。\n导入的成绩只用在本机、离线显示和导出，不会传到服务器。");
            if (table.Unknown != 0) text += $"\n{table.Unknown} 行的歌本机没有，跳过了。";
            if (table.Broken != 0) text += $"\n{table.Broken} 行读不懂，跳过了。";
            if (table.Unknown + table.Broken != 0) text += "例如" + table.Notes[0];
            return new Result { Ok = true, File = file, Charts = better, Text = text };
        }

        internal static string Folder()
        {
            Directory.CreateDirectory(PlayerCareer.Book.Folder);
            return PlayerCareer.Book.Folder;
        }
    }
}
