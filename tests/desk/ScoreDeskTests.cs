using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Ame.Packages;
using AmeLauncher;
using static DeskTests.Sample;

namespace DeskTests
{
    /// <summary>What the 成绩 page is told, and what its buttons do.</summary>
    internal static class ScoreDeskTests
    {
        private static readonly string[] Four = { "5.0", "8.0", "11.0", "13.0" };
        private static readonly Dictionary<int, Track> Library = Songs(Song(1, "One", Four), Song(2, "Two", Four), Song(3, "Three", Four));

        private static AmeConfig cfg;
        private static ScoreBook book;

        private static JsonObject State() => (JsonObject)AmeJson.Parse(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(ScoreDesk.State(cfg, Library)));
        private static string Waiting() => string.Join(" ", Json.Objects(State(), "waiting").Select(w => Json.Text(w, "musicId") + "/" + Json.Text(w, "level") + ":" + Json.Text(w, "state")));
        private static ScoreLedger Ledger() => new ScoreLedger(Path.Combine(LauncherPaths.SavesDir, "score-ledger.json"), (text, ex) => { if (ex != null) throw ex; });

        internal static void Run()
        {
            cfg = ConfigStore.FromJson("{}");
            cfg.Network.Server = Cloud;
            book = PlayerCareer.Book;
            Check.That(book.Folder.StartsWith(Program.Home), "this program's own saves");
            Check.Same("", Json.Text(State(), "card"), "no card yet");
            cfg.Aime.Cards.Add(new AmeCard { Name = "Main", AccessCode = CardA });

            OfflineBestGoesUp();
            SomebodyElsePlayed();
            Guests();
            Tables();
            OtherServers();
        }

        private static void OfflineBestGoesUp()
        {
            var state = State();
            Check.Same("Main 0 " + Cloud, $"{Json.Text(state, "card")} {Json.Long(state, "charts")} {Json.Text(state, "server")}", "a new card");
            Check.Same(0, Json.Objects(state, "clouds").Count(), "that never logged in");

            book.AddPlay(Play(A, ScoreBook.Offline, 0, Score(1, 3, 1005000, 1000, 1, 0, "2026-01-05T00:00:00Z")));
            Check.Same("", Waiting(), "nothing can wait for a server nobody has logged in to");
            book.SaveAccount(Account(Cloud, 7, A, "2026-01-01T00:00:00Z", Score(1, 3, 1000000, 900, 0, 0, ""), Score(2, 3, 990000, 0, 0, 0, "")));
            Check.Same("1/3:next", Waiting(), "an offline best the server lacks");
            state = State();
            var row = Json.Objects(state, "waiting").Single();
            Check.Same("One 100 100.5 True", $"{Json.Text(row, "title")} {Json.Text(Json.Child(row, "before"), "ach")} {Json.Text(Json.Child(row, "after"), "ach")} {Json.Flag(row, "canDisown")}", "before and after");
            Check.Same("2 1 1", $"{Json.Long(state, "charts")} {Json.Long(state, "plays")} {Json.Long(state, "offlinePlays")}", "charts, plays, offline plays");
            var play = Json.Objects(state, "recent").Single();
            Check.Same("离线 100.5 True", $"{Json.Text(play, "place")} {Json.Text(Json.Child(play, "score"), "ach")} {Json.Flag(play, "best")}", "the play itself");

            cfg.Gameplay.ScoreCarryOver = false;
            Check.Same("1/3:off", Waiting(), "says so when resending is switched off");
            cfg.Gameplay.ScoreCarryOver = true;

            // What the game does with it at the next logins.
            var ledger = Ledger();
            ledger.Record(Cloud, 7, Score(1, 3, 1005000, 1000, 1));
            Check.Same("1/3:next", Waiting(), "queued, not sent");
            ledger.Sent(ledger.Of(Cloud, 7));
            Check.Same("1/3:sent", Waiting(), "sent, not yet proved");
            Check.That(!ScoreDesk.Health(cfg).Text.Contains("补传"), "nothing left to send: " + ScoreDesk.Health(cfg).Text);
            for (int i = 0; i < 2; i++) ledger.Sent(ledger.Of(Cloud, 7));
            ledger.Settle(new List<ScoreLedger.Row>(), ledger.Of(Cloud, 7));
            Check.Same("1/3:refused", Waiting(), "the server would not have it");
            book.AddPlay(Play(A, ScoreBook.Offline, 0, Score(1, 3, 1006000, 1000, 1, 0, "2026-01-06T00:00:00Z")));
            Check.Same("1/3:next", Waiting(), "a better play tries again");
            book.SaveAccount(Account(Cloud, 7, A, "2026-01-07T00:00:00Z", Score(1, 3, 1006000, 1000, 1, 0, ""), Score(2, 3, 990000, 0, 0, 0, "")));
            Check.Same("", Waiting(), "the next download shows it: done");
        }

        private static void SomebodyElsePlayed()
        {
            book.AddPlay(Play(A, ScoreBook.Offline, 0, Score(2, 3, 1010000, 0, 4, 0, "2026-01-08T00:00:00Z")));
            Check.That(!ScoreDesk.SetNotMine(cfg, 2, 3, true, running: true).Ok, "not while the game holds the ledger");
            Ledger().Record(Cloud, 7, Score(2, 3, 1010000));
            Ledger().Record(Cloud, 9, Score(2, 3, 1010000));
            Check.That(ScoreDesk.SetNotMine(cfg, 2, 3, true, running: false).Ok && Waiting() == "", "taken out: it will not be sent");
            Check.Same(1, Ledger().Of(Cloud, 9).Count, "another player's row stays");
            Check.Same("2", string.Join(",", Json.Objects(State(), "notMine").Select(o => Json.Text(o, "musicId"))), "and can be found again");
            Check.That(ScoreDesk.SetNotMine(cfg, 2, 3, false, running: false).Ok, "put back");
            Check.Same("2/3:next", Waiting(), "waits again");
            ScoreDesk.SetNotMine(cfg, 2, 3, true, running: false);
        }

        private static void Guests()
        {
            book.AddPlay(Play("", Cloud, 0, Score(3, 3, 970000)));
            book.AddPlay(Play("", Cloud, 0, Score(1, 3, 500000)));
            Check.Same(1L, Json.Long(State(), "unclaimed"), "only a guest's play that would be a best");
            var claimed = ScoreDesk.Claim(cfg);
            Check.That(claimed.Ok && claimed.Charts == 1, claimed.Text);
            Check.Same("3/3:next", Waiting(), "claimed plays go up like the player's own");
            Check.That(Json.Long(State(), "unclaimed") == 0 && !ScoreDesk.Claim(cfg).Ok, "nothing left to claim");
            Check.That(ScoreDesk.Undo(claimed.File).Ok, "taken back");
            Check.Same(" 1", Waiting() + " " + Json.Long(State(), "unclaimed"), "as it was before");
            Check.That(!ScoreDesk.Undo(claimed.File).Ok, "once");
        }

        private static void Tables()
        {
            var sent = ScoreDesk.Export(cfg, Library);
            Check.That(sent.Ok && Directory.GetFiles(sent.Folder, "*.csv").Length == 3 && sent.Folder.StartsWith(book.Folder), sent.Text);
            Check.That(sent.Text.Contains("落雪导入时会先清空"), "warns about 落雪");
            var same = ScoreDesk.Import(cfg, Library, Path.Combine(sent.Folder, "MuNET.csv"));
            Check.That(same.Ok && same.File.Length == 0 && same.Text.Contains("什么都没改"), "its own table brings nothing new: " + same.Text);

            string path = Program.Work("friend.csv");
            File.WriteAllText(path, "id,song_name,song_type,level_index,achievements,dx_score,fc,fs\n1,One,std,2,100.0000,500,fc,\n1,One,std,3,50.0000,1,,\n2,Two,std,3,abc,1,,\n", new UTF8Encoding(false));
            var taken = ScoreDesk.Import(cfg, Library, path);
            Check.That(taken.Ok && taken.Charts == 1 && taken.Text.Contains("不会传到服务器") && taken.Text.Contains("1 行读不懂"), taken.Text);
            Check.Same("", Waiting(), "a table is never sent to a server");
            Check.Same(1000000u, book.Read().Best(A)[ChartScore.KeyOf(1, 2)].Achievement, "but it is in the view");
            Check.That(ScoreDesk.Undo(taken.File).Ok && !book.Read().Best(A).ContainsKey(ChartScore.KeyOf(1, 2)), "and out again");
            Check.That(!ScoreDesk.Import(cfg, Library, Program.Work("missing.csv")).Ok, "a missing file is an answer, not a crash");
            Check.That(!ScoreDesk.Import(cfg, null, path).Ok && !ScoreDesk.Export(cfg, null).Ok, "not before the library is read");
        }

        private static void OtherServers()
        {
            cfg.Network.Profiles = new List<AmeChannelProfile> { new AmeChannelProfile { Id = "f", Name = "朋友的服", Server = Friend } };
            book.AddPlay(Play(A, Friend, 5, Score(3, 2, 1000000, 0, 0, 0, "2026-01-09T00:00:00Z")));
            book.SaveAccount(Account(Friend, 5, A, "2026-01-09T01:00:00Z", Score(3, 2, 1000000, 0, 0, 0, ""), Score(3, 1, 1000000, 0, 0, 0, "")));
            Check.Same("3/2:next", Waiting(), "a best made here on another channel is owed to this one; that server's older rows are not");
            Check.Same("朋友的服", Json.Text(Json.Objects(State(), "recent").First(p => Json.Text(p, "musicId") == "3"), "place"), "the channel by its name");
            ChannelProfiles.Select(cfg.Network, "f");
            Check.Same("1/3:next", Waiting(), "and the other way round");
            Check.Same("朋友的服", Json.Text(Json.Objects(State(), "clouds").Single(c => Json.Flag(c, "current")), "server"), "the server in use");
            ChannelProfiles.Select(cfg.Network, "offline");
            Check.Same("3/2:next", Waiting(), "offline shows what waits for the main server");

            // A table taken from the running game may hold scores no server confirmed.
            var snapshot = Account("new.example", 6, A, "2026-01-10T00:00:00Z", Score(1, 3, 1000000));
            snapshot.FromGame = true;
            book.SaveAccount(snapshot);
            ChannelProfiles.Select(cfg.Network, "online");
            cfg.Network.Server = "new.example";
            var rows = Json.Objects(State(), "waiting").ToList();
            Check.That(rows.Count != 0 && rows.All(w => !Json.Flag(w, "cloudKnown")), "not called the server's word");
        }
    }

    /// <summary>The scores the library shows for the card in use.</summary>
    internal static class CareerTests
    {
        internal static void Run()
        {
            var cfg = ConfigStore.FromJson("{}");
            cfg.Network.Server = Cloud;
            cfg.Aime.Cards.Add(new AmeCard { Name = "Main", AccessCode = CardA });
            Check.That(PlayerCareer.Read(cfg) == null, "nobody has played yet");

            // SinMod's offline cache in the game folder: this card's scores, and somebody else's.
            string game = Program.Work("game"), users = Path.Combine(game, "LocalAssets", "OfflineCache", "users");
            void User(string id, string card, string rows)
            {
                Directory.CreateDirectory(Path.Combine(users, id));
                File.WriteAllText(Path.Combine(users, id, "GetUserDataApi.json"), "{\"userData\":{\"accessCode\":\"" + card + "\"}}");
                File.WriteAllText(Path.Combine(users, id, "music_merged.json"), "{\"userMusicList\":[{\"userMusicDetailList\":[" + rows + "]}]}");
            }
            User("7", CardA, "{\"musicId\":1,\"level\":3,\"achievement\":1005000,\"deluxscoreMax\":900,\"comboStatus\":2,\"syncStatus\":5,\"playCount\":3}," +
                "{\"musicId\":100001,\"level\":10,\"achievement\":1500000,\"deluxscoreMax\":1,\"comboStatus\":0,\"syncStatus\":0,\"playCount\":1},{\"musicId\":2,\"level\":3,\"achievement\":0}");
            User("8", CardB, "{\"musicId\":9,\"level\":3,\"achievement\":1010000,\"deluxscoreMax\":1,\"comboStatus\":4,\"syncStatus\":4,\"playCount\":1}");
            var before = Directory.GetFiles(game, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText);
            Check.That(PlayerCareer.Start(game, cfg) != null && PlayerCareer.Start(game, cfg) == null, "taken over once");
            Check.That(Directory.GetFiles(game, "*", SearchOption.AllDirectories).Length == before.Count && before.All(f => File.ReadAllText(f.Key) == f.Value), "the game folder is only read");

            var player = PlayerCareer.Read(cfg);
            Check.Same("1,100001", string.Join(",", player.scores.Keys.OrderBy(k => k.Length)), "this card's songs, not the other card's");
            Check.Same(0, player.scores["100001"].levels[0].level, "宴 charts sit at level 0");

            var book = PlayerCareer.Book;
            book.AddPlay(Play(A, ScoreBook.Offline, 0, Score(1, 3, 990000, 950, 0, 1)));
            book.AddPlay(Play(A, ScoreBook.Offline, 0, Score(1, 2, 1000000, 10, 4, 0)));
            var profile = new ScoreBook.Profile { Name = " ＴＥＳＴ ", Rating = 15000, HighestRating = 15001, PlayCount = 9, At = "2026-01-01T00:00:00Z", Source = Cloud };
            profile.Best.Add(new ScoreBook.BestEntry { Music = 1, Level = 3, Achievement = 1005000, Single = 290, New = true });
            book.SaveProfile(A, profile);
            player = PlayerCareer.Read(cfg);
            var song = player.scores["1"];
            Check.Same("ＴＥＳＴ 15000 1", $"{player.name} {player.rating} {player.b50.Length}", "name, rating and best 50 as the game had them");
            Check.Same("100.5 AP+ FS", $"{song.bestAch} {(song.bestCombo == 4 ? "AP+" : "?")} {(song.bestSync == 1 ? "FS" : "?")}", "the song at its best, FS above SYNC");
            Check.Same(950, song.levels.Single(l => l.level == 3).dx, "a better DX score from a worse play");

            cfg.Aime.Cards.Add(new AmeCard { Name = "Second", AccessCode = CardB });
            cfg.Aime.ActiveCard = "Second";
            Check.That(PlayerCareer.Read(cfg) == null, "the other card has no scores of its own, and shows none");
        }
    }
}
