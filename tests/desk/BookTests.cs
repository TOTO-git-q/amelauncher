using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Ame.Packages;
using static DeskTests.Sample;

namespace DeskTests
{
    internal static class BookTests
    {
        internal static void Run()
        {
            People();
            BestOfEachField();
            TornLine();
            OnePlayerManyChannels();
            NotMine();
            Batches();
            WhatAServerForgets();
            FirstUse();
            TwoWriters();
        }

        private static ScoreBook Fresh(string name) => new ScoreBook(Program.Work(name));

        private static void People()
        {
            Check.Same(A, ScoreBook.PersonOf("1111 2222 3333 4444 5555"), "the same card however it is written");
            Check.Same(16, A.Length, "a short hash");
            Check.That(A != B, "two cards are two people");
            foreach (string bad in new[] { null, "", "123", CardA + "1" }) Check.Same("", ScoreBook.PersonOf(bad), "not a card: " + bad);
            Check.That(!A.Contains("5555"), "no digits of the card");
        }

        private static void BestOfEachField()
        {
            var row = Score(1, 3, 1000000, 2000, 2, 1);
            Check.That(!row.Raise(Score(1, 3, 990000, 1900, 1, 5)), "a worse play improves nothing");
            Check.Same(1, row.Sync, "SYNC (5) does not replace FS (1)");
            Check.That(row.Raise(Score(1, 3, 990000, 2100)), "a better DX score counts on a worse play");
            Check.Same("1/3 1000000 dx2100 c2 s1 p0", Text(row), "each field keeps its best");
            Check.That(row.Raise(Score(1, 3, 1005000, 0, 0, 0, "2026-02-01T00:00:00Z")), "a better achievement");
            Check.Same("2026-02-01T00:00:00Z", row.At, "the time goes with the achievement");
            Check.Same("0<5<1<2<3<4", string.Join("<", new[] { 4, 1, 5, 0, 3, 2 }.OrderBy(ChartScore.SyncRank)), "sync order");
            Check.That(!Score(1, 3, 1).Beats(Score(1, 3, 1)), "a tie beats nothing");
        }

        private static void TornLine()
        {
            var book = Fresh("torn");
            book.AddPlay(Play(A, ScoreBook.Offline, 0, Score(1, 3, 1000000)));
            string plays = Path.Combine(book.Folder, "plays.jsonl");
            File.AppendAllText(plays, "{\"id\":\"half", new UTF8Encoding(false));
            book.AddPlay(Play(A, ScoreBook.Offline, 0, Score(2, 3, 990000)));
            var pages = book.Read();
            Check.Same(2, pages.Plays.Count, "both whole plays");
            Check.Same(1, pages.Unreadable, "the half line is counted");
            Check.That(File.ReadAllText(plays).Contains("half"), "and stays in the file");
        }

        private static void OnePlayerManyChannels()
        {
            var book = Fresh("channels");
            book.AddPlay(Play(A, Cloud, 77, Score(10001, 3, 1000000, 2000, 1, 0)));
            book.AddPlay(Play(A, ScoreBook.Offline, 0, Score(10001, 3, 1005000, 1990, 0, 0)));
            book.AddPlay(Play(A, Friend, 5, Score(10001, 3, 980000, 2050, 0, 4)));
            book.AddPlay(Play("", Cloud, 77, Score(10002, 3, 970000)));                  // before cards were noted
            book.AddPlay(Play(B, Cloud, 88, Score(10001, 3, 1010000, 2100, 4, 4)));      // somebody else
            book.AddPlay(Play("", Cloud, 0, Score(10003, 3, 1009999)));                  // a guest nobody can name
            book.SaveAccount(Account(Cloud, 77, A, "2026-01-01T00:00:00Z", Score(10001, 3, 990000, 0, 0, 0, "", 9), Score(500, 2, 995000)));
            var pages = book.Read();
            var best = pages.Best(A);
            Check.Same("10001/3 1005000 dx2050 c1 s4 p9", Text(best[ChartScore.KeyOf(10001, 3)]), "merged over three channels; the server's play count is higher");
            Check.Same(995000u, best[ChartScore.KeyOf(500, 2)].Achievement, "the cloud's own bests are in the view");
            Check.Same(970000u, best[ChartScore.KeyOf(10002, 3)].Achievement, "an old play is found through the account");
            Check.That(!best.ContainsKey(ChartScore.KeyOf(10003, 3)), "a nameless guest is nobody's");
            var made = pages.Made(A);
            Check.Same(2, made.Count, "only what was played here may be sent");
            Check.Same(3u, made[ChartScore.KeyOf(10001, 3)].Plays, "plays counted here");
            Check.Same("10001/3 1010000 dx2100 c4 s4 p1", Text(pages.Best(B)[ChartScore.KeyOf(10001, 3)]), "the other card keeps its own");

            // The player's second card logs in to the same account: from now on both are one person.
            book.SaveAccount(Account(Cloud, 77, B, "2026-01-03T00:00:00Z", Score(10001, 3, 990000), Score(500, 2, 995000)));
            pages = book.Read();
            Check.Same(2, pages.Accounts.Single(a => a.User == 77).People.Count, "an account keeps the cards seen on it");
            Check.Same("10001/3 1010000 dx2100 c4 s4 p4", Text(pages.Best(A)[ChartScore.KeyOf(10001, 3)]), "two cards of one account share their bests");
            Check.Same(0, pages.AccountsOf("").Count, "nobody has no account");
        }

        private static void NotMine()
        {
            var book = Fresh("notmine");
            book.AddPlay(Play(A, ScoreBook.Offline, 0, Score(1, 3, 1009000, 0, 0, 0, "2026-01-01T00:00:00Z")));
            book.AddPlay(Play(A, ScoreBook.Offline, 0, Score(1, 2, 900000, 0, 0, 0, "2026-01-01T00:00:00Z")));
            book.SetNotMine(A, 1, 3, true);
            Check.That(!book.Read().Best(A).ContainsKey(ChartScore.KeyOf(1, 3)), "a friend's play no longer counts");
            Check.That(book.Read().Best(A).ContainsKey(ChartScore.KeyOf(1, 2)), "other charts stay");
            Check.Same(2, book.Read().Plays.Count, "the play stays on file");
            string later = ScoreBook.Stamp(DateTime.UtcNow.AddMinutes(1));
            book.AddPlay(Play(A, ScoreBook.Offline, 0, Score(1, 3, 950000, 0, 0, 0, later)));
            Check.Same(950000u, book.Read().Best(A)[ChartScore.KeyOf(1, 3)].Achievement, "a later play counts again");
            book.SetNotMine(A, 1, 3, false);
            Check.Same(1009000u, book.Read().Best(A)[ChartScore.KeyOf(1, 3)].Achievement, "taken back");
        }

        private static void Batches()
        {
            var book = Fresh("batches");
            var csv = new ScoreBook.Batch { Kind = ScoreBook.FromCsv, Label = "x", Person = A };
            csv.Rows.Add(Score(1, 3, 1000000));
            var claim = new ScoreBook.Batch { Kind = ScoreBook.FromGuest, Label = "x", Person = A };
            claim.Rows.Add(Score(2, 3, 1000000));
            string file = book.AddBatch(csv);
            Check.That(book.AddBatch(claim) != file, "every batch has its own file");
            var pages = book.Read();
            Check.Same(2, pages.Best(A).Count, "both count as bests");
            Check.Same(2, pages.Made(A).Values.Single().Music, "a table from outside is never sent to a server");
            Check.Same(0, pages.Best(B).Count, "and belongs to one player");
            Check.That(!book.UndoBatch(@"..\plays.jsonl") && !book.UndoBatch("") && !book.UndoBatch("none.jsonl"), "only a batch can be undone");
            Check.That(book.UndoBatch(file), "undo");
            Check.Same(1, book.Read().Best(A).Count, "an undone batch no longer counts");
            Check.That(File.Exists(Path.Combine(book.Folder, "batches", "undone", file)), "and is kept");
        }

        private static void WhatAServerForgets()
        {
            var book = Fresh("left");
            Check.Same(0, book.SaveAccount(Account(Cloud, 7, A, "2026-01-01T00:00:00Z", Score(1, 3, 1000000, 100), Score(2, 3, 990000))), "first copy");
            Check.Same(0, book.SaveAccount(Account(Cloud, 7, A, "2026-01-02T00:00:00Z", Score(1, 3, 1005000, 100), Score(2, 3, 990000))), "nothing lost");
            Check.Same(0, book.Read().Batches.Count, "no batch for nothing");
            Check.Same(2, book.SaveAccount(Account(Cloud, 7, A, "2026-01-03T00:00:00Z", Score(1, 3, 1000000, 100))), "one row gone, one lowered");
            var pages = book.Read();
            Check.Same(ScoreBook.LeftServer, pages.Batches.Single().Kind, "kept as a batch");
            Check.Same(1005000u, pages.Best(A)[ChartScore.KeyOf(1, 3)].Achievement, "still the player's best");
            Check.Same(0, pages.Made(A).Count, "but not something to send");
        }

        private static void FirstUse()
        {
            string saves = Program.Work("start"), log = Path.Combine(saves, "playlog");
            Directory.CreateDirectory(Path.Combine(log, "plays"));
            void Write(string name, string json) => File.WriteAllText(Path.Combine(log, name), json, new UTF8Encoding(false));
            const string counts = "\"counts\":{\"critical\":90,\"perfect\":9,\"great\":1,\"good\":0,\"miss\":0},\"maxDxScore\":300";
            Write(@"plays\1.json", "{\"musicId\":10001,\"difficulty\":3,\"achievement\":1000000,\"dxScore\":280,\"userId\":77,\"playedAtUtc\":\"2026-01-01T00:00:00Z\"," + counts + "}");
            Write(@"plays\2.json", "{\"musicId\":10002,\"difficulty\":3,\"achievement\":990000,\"dxScore\":270,\"userId\":0,\"isGuest\":true,\"playedAtUtc\":\"2026-01-01T00:10:00Z\"," + counts + "}");
            Write(@"plays\3.json", "{\"musicId\":10003,\"difficulty\":3,\"achievement\":1010000,\"isAutoPlay\":true}");
            Write(@"plays\4.json", "{\"musicId\":");
            Write("player_snapshot.json", "{\"userId\":77,\"playerName\":\"ＴＥＳＴ\",\"rating\":15000,\"highestRating\":15100,\"playCount\":12,\"capturedAtUtc\":\"2026-01-01T00:00:00Z\"," +
                "\"musicDetails\":[{\"musicId\":500,\"level\":2,\"achievement\":1001000,\"deluxscoreMax\":900,\"comboStatus\":1,\"syncStatus\":5,\"playCount\":4}],\"b50\":[{\"musicId\":500,\"level\":2,\"achievement\":1001000,\"singleRate\":300,\"isNew\":true}]}");
            Write("summaries.json", "{\"charts\":{\"600_3\":{\"musicId\":600,\"difficulty\":3,\"bestAchievement\":970000,\"bestDxScore\":500,\"playCount\":2,\"lastPlayedUtc\":\"2025-12-01T00:00:00Z\"}}}");
            var before = Directory.GetFiles(log, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);

            var book = new ScoreBook(saves);
            string taken = book.Start(Cloud, new[] { A });
            Check.That(taken.StartsWith("2 play(s), 1 chart(s) of an account, 1 chart(s) without a player; 1 unreadable"), taken);
            Check.Same(null, book.Start(Cloud, new[] { A }), "only once");
            Check.That(before.All(f => File.ReadAllText(f.Key) == f.Value), "the old files are untouched");
            var pages = book.Read();
            Check.Same("10001/3 1000000 dx280 c2 s0 p1", Text(pages.Made(A).Values.Single()), "one card and one account belong together; FC+ from the counts");
            Check.Same(2, pages.Best(A).Count, "with the account's own chart");
            Check.Same(15000u, pages.ProfileOf(A).Rating, "and its rating");
            Check.Same("10002,600", string.Join(",", pages.Best("").Values.Select(r => r.Music).OrderByDescending(m => m)), "a guest and old statistics stay unnamed");

            // With two cards nobody can say whose account it was.
            string two = Program.Work("start2");
            Directory.CreateDirectory(Path.Combine(two, "playlog"));
            File.Copy(Path.Combine(log, "player_snapshot.json"), Path.Combine(two, "playlog", "player_snapshot.json"));
            new ScoreBook(two).Start(Cloud, new[] { A, B });
            Check.Same(0, new ScoreBook(two).Read().Accounts.Single().People.Count, "left open until the next login");
        }

        private static void TwoWriters()
        {
            string saves = Program.Work("writers");
            var book = new ScoreBook(saves);
            string before = book.Version();
            Parallel.For(0, 60, i => new ScoreBook(saves).AddPlay(Play(A, ScoreBook.Offline, 0, Score(100 + i, 3, 900000))));
            var pages = book.Read();
            Check.Same(60, pages.Plays.Select(p => p.Score.Music).Distinct().Count(), "every play of two writers");
            Check.Same(0, pages.Unreadable, "none torn");
            Check.That(book.Version() != before, "the version tells that the book changed");
        }
    }
}
