using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ame.Packages;
using AmeLauncher;

namespace DeskTests
{
    /// <summary>
    /// The score book, the resend ledger, score tables, the upload queue, ame.json, channels and plugin switches, on made-up data.
    /// Run by name: DeskTests.exe book ledger exchange uploads config channels mods desk career
    /// The launcher's folder is this program's own: nothing under dist\ or config\ is read or written.
    /// </summary>
    internal static class Program
    {
        private static readonly Dictionary<string, Action> Tests = new Dictionary<string, Action>
        {
            ["book"] = BookTests.Run, ["ledger"] = LedgerTests.Run, ["exchange"] = ExchangeTests.Run,
            ["uploads"] = UploadTests.Run, ["config"] = ConfigTests.Run,
            ["channels"] = ChannelTests.Run, ["mods"] = ModTests.Run, ["desk"] = ScoreDeskTests.Run, ["career"] = CareerTests.Run,
        };

        internal static readonly string Home = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd('\\');

        private static int Main(string[] names)
        {
            if (names.Length == 0) { Console.WriteLine("name the tests to run: " + string.Join(" ", Tests.Keys)); return 2; }
            Directory.CreateDirectory(Path.Combine(Home, "runtime"));
            if (!string.Equals(LauncherPaths.DistRoot, Home, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("not isolated: " + LauncherPaths.DistRoot);
            int failed = 0;
            foreach (string name in names)
            {
                Clean();
                Check.Count = 0;
                try
                {
                    Tests[name]();
                    Console.WriteLine($"PASS {name} ({Check.Count} checks)");
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.WriteLine($"FAIL {name} after {Check.Count} checks: {ex}");
                }
            }
            Clean();
            return failed;
        }

        private static void Clean()
        {
            foreach (string dir in new[] { "saves", "mods", "logs", "work" })
                if (Directory.Exists(Path.Combine(Home, dir))) Directory.Delete(Path.Combine(Home, dir), true);
            File.Delete(Path.Combine(Home, "ame.json"));
            Directory.CreateDirectory(Path.Combine(Home, "work"));
        }

        internal static string Work(string name) => Path.Combine(Home, "work", name);
    }

    internal static class Check
    {
        internal static int Count;

        internal static void That(bool ok, string what)
        {
            Count++;
            if (!ok) throw new Exception("not so: " + what);
        }

        internal static void Same<T>(T expected, T actual, string what)
        {
            Count++;
            if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what}: expected {expected}, got {actual}");
        }

        internal static void Throws<T>(Action action, string what) where T : Exception
        {
            Count++;
            try { action(); }
            catch (T) { return; }
            throw new Exception(what + ": nothing was thrown");
        }
    }

    /// <summary>Made-up players, cards and charts.</summary>
    internal static class Sample
    {
        internal const string CardA = "11112222333344445555", CardB = "66667777888899990000";
        internal static readonly string A = ScoreBook.PersonOf(CardA), B = ScoreBook.PersonOf(CardB);
        internal const string Cloud = "play.example.net", Friend = "friend.example";

        internal static ChartScore Score(int music, int level, uint achievement, uint dx = 0, int combo = 0, int sync = 0, string at = "2026-01-02T03:04:05Z", uint plays = 0) =>
            new ChartScore { Music = music, Level = level, Achievement = achievement, Dx = dx, Combo = combo, Sync = sync, At = at, Plays = plays };

        internal static ScoreBook.Play Play(string person, string server, ulong user, ChartScore score) =>
            new ScoreBook.Play { Id = Guid.NewGuid().ToString("N"), Person = person, Server = server, User = user, Score = score };

        internal static ScoreBook.Account Account(string server, ulong user, string person, string at, params ChartScore[] rows)
        {
            var account = new ScoreBook.Account { Server = server, User = user, At = at, Name = "ＴＥＳＴ", Rating = 12345 };
            if (person.Length != 0) account.People.Add(person);
            foreach (var row in rows) account.Rows[row.Key] = row;
            return account;
        }

        internal static string Text(ChartScore s) => s == null ? "none" : $"{s.Music}/{s.Level} {s.Achievement} dx{s.Dx} c{s.Combo} s{s.Sync} p{s.Plays}";

        internal static Track Song(int id, string title, params string[] constants)
        {
            var song = new Track { id = id, title = title, artist = "", genre = "", bpm = "", pack = "A000" };
            for (int i = 0; i < constants.Length; i++)
                if (constants[i].Length != 0) song.levels.Add(new Track.Difficulty { slot = i, level = constants[i] });
            return song;
        }

        internal static Dictionary<int, Track> Songs(params Track[] songs) => songs.ToDictionary(s => s.id);
    }
}
