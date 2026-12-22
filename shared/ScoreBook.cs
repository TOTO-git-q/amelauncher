using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
#if !AME_DESKTOP
using AmeRuntime;
#endif

namespace Ame.Packages
{
    /// <summary>What is known about one chart, in the game's own units: 1005000 is 100.5000%.</summary>
    internal sealed class ChartScore
    {
        internal int Music, Level, Combo, Sync;
        internal uint Achievement, Dx, Plays;
        internal string At = "";                 // when the achievement was made, "" when nobody recorded it

        internal long Key => KeyOf(Music, Level);
        internal static long KeyOf(int music, int level) => music * 16L + level;
        internal ChartScore Copy() => (ChartScore)MemberwiseClone();

        // PlaySyncflagID.SyncPlay came last (5) but is worth the least: none < SYNC < FS < FS+ < FDX < FDX+.
        // Comparing the raw numbers would let a plain SYNC replace a real FS.
        internal static int SyncRank(int sync) => sync == 5 ? 1 : sync >= 1 && sync <= 4 ? sync + 1 : 0;

        internal bool Beats(ChartScore other) => other == null || Achievement > other.Achievement || Dx > other.Dx ||
            Combo > other.Combo || SyncRank(Sync) > SyncRank(other.Sync);

        /// <summary>Each field keeps its best, as the game's result screen does. True when one improved.</summary>
        internal bool Raise(ChartScore other)
        {
            bool better = other.Beats(this);
            if (other.Achievement > Achievement || (other.Achievement == Achievement && At.Length == 0)) At = other.At;
            Achievement = Math.Max(Achievement, other.Achievement);
            Dx = Math.Max(Dx, other.Dx);
            Combo = Math.Max(Combo, other.Combo);
            if (SyncRank(other.Sync) > SyncRank(Sync)) Sync = other.Sync;
            Plays = Math.Max(Plays, other.Plays);
            return better;
        }

        internal JsonObject Node()
        {
            var o = new JsonObject();
            o.Set("music", Json.Number(Music));
            o.Set("level", Json.Number(Level));
            o.Set("achievement", Json.Number(Achievement));
            o.Set("dx", Json.Number(Dx));
            o.Set("combo", Json.Number(Combo));
            o.Set("sync", Json.Number(Sync));
            if (Plays != 0) o.Set("plays", Json.Number(Plays));
            if (At.Length != 0) o.Set("at", At);
            return o;
        }

        internal static ChartScore From(JsonObject o)
        {
            var row = new ChartScore
            {
                Music = (int)Json.Long(o, "music"), Level = (int)Json.Long(o, "level"),
                Achievement = (uint)Json.Long(o, "achievement"), Dx = (uint)Json.Long(o, "dx"),
                Combo = (int)Json.Long(o, "combo"), Sync = (int)Json.Long(o, "sync"),
                Plays = (uint)Json.Long(o, "plays"), At = Json.Text(o, "at"),
            };
            if (row.Music <= 0 || (uint)row.Level > 5) throw new FormatException("not a chart: " + row.Music + "/" + row.Level);
            return row;
        }
    }

    internal static class Json
    {
        internal static JsonNumber Number(long value) => new JsonNumber(value.ToString(CultureInfo.InvariantCulture));
        internal static JsonNumber Number(ulong value) => new JsonNumber(value.ToString(CultureInfo.InvariantCulture));

        internal static string Text(JsonObject o, string key) =>
            o != null && o.TryGet(key, out object v) ? v is JsonNumber n ? n.Raw : v as string ?? "" : "";

        internal static long Long(JsonObject o, string key)
        {
            string text = Text(o, key);
            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long whole)) return whole;
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double real) ? (long)Math.Round(real) : 0;
        }

        internal static ulong ULong(JsonObject o, string key) =>
            ulong.TryParse(Text(o, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong value) ? value : 0;

        internal static JsonObject Child(JsonObject o, string key) => o != null && o.TryGet(key, out object v) ? v as JsonObject : null;

        internal static bool Flag(JsonObject o, string key) => o != null && o.TryGet(key, out object v) && v is bool b && b;

        internal static IEnumerable<JsonObject> Objects(JsonObject o, string key) =>
            o != null && o.TryGet(key, out object v) && v is List<object> list ? list.OfType<JsonObject>() : Enumerable.Empty<JsonObject>();
    }

    /// <summary>
    /// The scores this computer knows, whichever channel they were made on: saves\scores\.
    /// <list type="bullet">
    /// <item><c>plays.jsonl</c> every finished play, online, offline or guest. Lines are only ever added.</item>
    /// <item><c>cloud\</c> each account's scoreboard exactly as its server last sent it.</item>
    /// <item><c>batches\</c> rows added in one go (a CSV, claimed guest plays, rows a server stopped returning);
    /// any of them can be taken back.</item>
    /// <item><c>notmine.json</c> plays the player said were somebody else's.</item>
    /// <item><c>people\</c> name, rating and best 50 as the game last showed them.</item>
    /// </list>
    /// Only facts are stored; the merged view is worked out when read, so nothing here can be merged twice.
    /// A person is one Aime card, kept as a hash: the same card is the same player on every server. The game and
    /// the launcher both use these files, one at a time.
    /// </summary>
    internal sealed class ScoreBook
    {
        internal const string Offline = "offline";

        internal sealed class Play
        {
            internal string Id = "", Person = "", Server = "";
            internal ulong User;
            internal ChartScore Score;
        }

        /// <summary>One account on one server. People are the cards seen logging in to it.</summary>
        internal sealed class Account
        {
            internal string Server = "", Name = "", At = "";
            internal ulong User;
            internal uint Rating, HighestRating;
            internal int PlayCount;
            internal bool FromGame;              // taken from a running game's table, not from a download
            internal readonly List<string> People = new List<string>();
            internal readonly Dictionary<long, ChartScore> Rows = new Dictionary<long, ChartScore>();
        }

        internal const string FromCsv = "csv", FromGuest = "claim", FromStats = "stats", FromCache = "cache", LeftServer = "left";

        internal sealed class Batch
        {
            internal string File = "", Kind = "", Label = "", Person = "", At = "";
            internal readonly List<ChartScore> Rows = new List<ChartScore>();
        }

        internal sealed class NotMine
        {
            internal string Person = "", Until = "";
            internal int Music, Level;
        }

        internal sealed class BestEntry
        {
            internal int Music, Level;
            internal uint Achievement, Single;
            internal bool New;
        }

        /// <summary>The player as the game last showed them; the rating and the best 50 are the game's own.</summary>
        internal sealed class Profile
        {
            internal string Name = "", At = "", Source = "";
            internal uint Rating, HighestRating;
            internal int PlayCount;
            internal readonly List<BestEntry> Best = new List<BestEntry>();
        }

        private readonly string _saves, _dir;

        internal ScoreBook(string saves)
        {
            _saves = saves;
            _dir = Path.Combine(saves, "scores");
        }

        internal string Folder => _dir;
        private string PlaysPath => Path.Combine(_dir, "plays.jsonl");
        private string NotMinePath => Path.Combine(_dir, "notmine.json");
        private string BatchFolder => Path.Combine(_dir, "batches");
        private string LedgerPath => Path.Combine(_saves, "score-ledger.json");

        internal static string Now() => Stamp(DateTime.UtcNow);
        internal static string Stamp(DateTime utc) => utc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        /// <summary>The person a card stands for; "" for anything that is not a 20-digit access code.</summary>
        internal static string PersonOf(string accessCode)
        {
            if (!CardWallet.IsCode(accessCode)) return "";
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.ASCII.GetBytes("ame-card:" + CardWallet.Digits(accessCode)));
            return string.Concat(hash.Take(8).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
        }

        // ---- reading

        /// <summary>Changes whenever any file of the book does.</summary>
        internal string Version()
        {
            var text = new StringBuilder();
            void Add(FileInfo f) { if (f.Exists) text.Append(f.FullName).Append(':').Append(f.Length).Append(':').Append(f.LastWriteTimeUtc.Ticks).Append(';'); }
            Add(new FileInfo(LedgerPath));
            var dir = new DirectoryInfo(_dir);
            if (dir.Exists) foreach (var file in dir.EnumerateFiles("*.json*", SearchOption.AllDirectories)) Add(file);
            return text.ToString();
        }

        internal Pages Read() => Locked(() =>
        {
            var pages = new Pages();
            foreach (var line in Lines(PlaysPath, pages))
                pages.Take(() => pages.Plays.Add(new Play
                {
                    Id = Json.Text(line, "id"), Person = Json.Text(line, "person"), Server = Json.Text(line, "server"),
                    User = Json.ULong(line, "userId"), Score = ChartScore.From(line),
                }));
            foreach (string file in Files(Path.Combine(_dir, "cloud"))) pages.Take(() => pages.Accounts.Add(ReadAccount(file, pages)));
            foreach (string file in Files(BatchFolder)) pages.Take(() => pages.Batches.Add(ReadBatch(file, pages)));
            foreach (string file in Files(Path.Combine(_dir, "people"))) pages.Take(() =>
                pages.Profiles[Path.GetFileNameWithoutExtension(file)] = ReadProfile((JsonObject)AmeJson.Parse(File.ReadAllText(file, Encoding.UTF8))));
            if (File.Exists(NotMinePath)) pages.Take(() => pages.NotMine.AddRange(ReadNotMine()));
            if (File.Exists(LedgerPath)) pages.Take(() => pages.Ledger.AddRange(ScoreLedger.Read(LedgerPath)));
            return pages;
        });

        private static IEnumerable<string> Files(string dir) =>
            Directory.Exists(dir) ? Directory.GetFiles(dir).Where(f => Path.GetExtension(f) == ".json" || Path.GetExtension(f) == ".jsonl")
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase) : Enumerable.Empty<string>();

        // A line cut short by a crash is counted and left alone; the rest of the file still reads.
        private static IEnumerable<JsonObject> Lines(string path, Pages pages)
        {
            if (!File.Exists(path)) yield break;
            foreach (string line in File.ReadAllText(path, Encoding.UTF8).Split('\n'))
            {
                if (line.Trim().Length == 0) continue;
                JsonObject o = null;
                pages.Take(() => o = AmeJson.Parse(line) as JsonObject ?? throw new FormatException("not an object"));
                if (o != null) yield return o;
            }
        }

        private static Account ReadAccount(string path, Pages pages)
        {
            Account account = null;
            foreach (var line in Lines(path, pages))
            {
                if (account == null)
                {
                    account = new Account
                    {
                        Server = Json.Text(line, "server"), User = Json.ULong(line, "userId"), Name = Json.Text(line, "name"),
                        At = Json.Text(line, "at"), Rating = (uint)Json.Long(line, "rating"),
                        HighestRating = (uint)Json.Long(line, "highestRating"), PlayCount = (int)Json.Long(line, "playCount"),
                        FromGame = Json.Flag(line, "fromGame"),
                    };
                    if (line.TryGet("people", out object people) && people is List<object> cards) account.People.AddRange(cards.OfType<string>());
                    continue;
                }
                pages.Take(() => { var row = ChartScore.From(line); account.Rows[row.Key] = row; });
            }
            return account ?? throw new FormatException(Path.GetFileName(path) + " is empty");
        }

        private static Batch ReadBatch(string path, Pages pages)
        {
            Batch batch = null;
            foreach (var line in Lines(path, pages))
            {
                if (batch == null)
                    batch = new Batch
                    {
                        File = Path.GetFileName(path), Kind = Json.Text(line, "kind"), Label = Json.Text(line, "label"),
                        Person = Json.Text(line, "person"), At = Json.Text(line, "at"),
                    };
                else pages.Take(() => batch.Rows.Add(ChartScore.From(line)));
            }
            return batch ?? throw new FormatException(Path.GetFileName(path) + " is empty");
        }

        private static Profile ReadProfile(JsonObject o)
        {
            var profile = new Profile
            {
                Name = Json.Text(o, "name"), At = Json.Text(o, "at"), Source = Json.Text(o, "source"),
                Rating = (uint)Json.Long(o, "rating"), HighestRating = (uint)Json.Long(o, "highestRating"),
                PlayCount = (int)Json.Long(o, "playCount"),
            };
            foreach (var row in Json.Objects(o, "b50"))
                profile.Best.Add(new BestEntry
                {
                    Music = (int)Json.Long(row, "music"), Level = (int)Json.Long(row, "level"),
                    Achievement = (uint)Json.Long(row, "achievement"), Single = (uint)Json.Long(row, "rating"), New = Json.Flag(row, "new"),
                });
            return profile;
        }

        private List<NotMine> ReadNotMine() =>
            Json.Objects((JsonObject)AmeJson.Parse(File.ReadAllText(NotMinePath, Encoding.UTF8)), "rows").Select(o => new NotMine
            {
                Person = Json.Text(o, "person"), Until = Json.Text(o, "until"),
                Music = (int)Json.Long(o, "music"), Level = (int)Json.Long(o, "level"),
            }).ToList();

        /// <summary>Everything on file at one moment, and the views worked out from it.</summary>
        internal sealed class Pages
        {
            internal readonly List<Play> Plays = new List<Play>();
            internal readonly List<Account> Accounts = new List<Account>();
            internal readonly List<Batch> Batches = new List<Batch>();
            internal readonly List<NotMine> NotMine = new List<NotMine>();
            internal readonly List<ScoreLedger.Row> Ledger = new List<ScoreLedger.Row>();
            internal readonly Dictionary<string, Profile> Profiles = new Dictionary<string, Profile>(StringComparer.Ordinal);
            internal int Unreadable;
            internal string FirstProblem = "";

            internal void Take(Action read)
            {
                try { read(); }
                catch (Exception ex) { if (Unreadable++ == 0) FirstProblem = ex.Message; }
            }

            /// <summary>Takes a scoreboard that is only being written now into account.</summary>
            internal void Learn(Account fresh)
            {
                var old = Accounts.Find(a => a.User == fresh.User && a.Server == fresh.Server);
                if (old != null)
                {
                    fresh.People.AddRange(old.People.Except(fresh.People).ToList());
                    Accounts.Remove(old);
                }
                Accounts.Add(fresh);
            }

            // Two cards that log in to the same account are the same player.
            private HashSet<string> SamePerson(string person)
            {
                var people = new HashSet<string>(StringComparer.Ordinal) { person };
                if (person.Length == 0) return people;
                int before;
                do
                {
                    before = people.Count;
                    foreach (var account in Accounts)
                        if (account.People.Any(people.Contains)) people.UnionWith(account.People);
                } while (people.Count != before);
                return people;
            }

            /// <summary>The person's accounts, the most recently seen first.</summary>
            internal List<Account> AccountsOf(string person)
            {
                if (person.Length == 0) return new List<Account>();
                var people = SamePerson(person);
                return Accounts.Where(a => a.People.Any(people.Contains)).OrderByDescending(a => a.At, StringComparer.Ordinal).ToList();
            }

            internal Account AccountOf(string person, string server) => AccountsOf(person).FirstOrDefault(a => a.Server == server);

            /// <summary>
            /// The person's plays on this computer. "" is nobody in particular: guests no card can be named for.
            /// </summary>
            internal IEnumerable<Play> PlaysOf(string person)
            {
                var people = SamePerson(person);
                var accounts = AccountsOf(person);
                return Plays.Where(p => !Refused(people, p.Score) && (p.Person.Length == 0 && p.User != 0
                    ? accounts.Any(a => a.User == p.User && a.Server == p.Server)
                    : people.Contains(p.Person)));
            }

            private bool Refused(HashSet<string> people, ChartScore score) => NotMine.Any(n => n.Music == score.Music &&
                n.Level == score.Level && people.Contains(n.Person) && string.CompareOrdinal(score.At, n.Until) <= 0);

            /// <summary>Bests made on this computer, on any channel. These, and only these, may be sent to a server.</summary>
            internal Dictionary<long, ChartScore> Made(string person)
            {
                var people = SamePerson(person);
                var view = new Dictionary<long, ChartScore>();
                var counts = new Dictionary<long, uint>();
                foreach (var play in PlaysOf(person))
                {
                    counts.TryGetValue(play.Score.Key, out uint n);
                    counts[play.Score.Key] = n + 1;
                    Merge(view, play.Score);
                }
                foreach (var entry in counts) view[entry.Key].Plays = entry.Value;
                foreach (var batch in Batches.Where(b => b.Kind == FromGuest && people.Contains(b.Person)))
                    foreach (var row in batch.Rows) if (!Refused(people, row)) Merge(view, row);
                return view;
            }

            /// <summary>The person's best on every chart: made here, on any of their servers, or brought in.</summary>
            internal Dictionary<long, ChartScore> Best(string person)
            {
                var people = SamePerson(person);
                var view = Made(person);
                foreach (var account in AccountsOf(person))
                {
                    foreach (var row in account.Rows.Values) Merge(view, row);
                    foreach (var row in Ledger) if (row.User == account.User && row.Server == account.Server) Merge(view, row.Score);
                }
                foreach (var batch in Batches.Where(b => people.Contains(b.Person)))
                    foreach (var row in batch.Rows) if (batch.Kind != FromGuest) Merge(view, row);
                return view;
            }

            internal Profile ProfileOf(string person) => SamePerson(person)
                .Select(p => Profiles.TryGetValue(p.Length == 0 ? Nobody : p, out var profile) ? profile : null)
                .Where(p => p != null).OrderByDescending(p => p.At, StringComparer.Ordinal).FirstOrDefault();

            internal static void Merge(Dictionary<long, ChartScore> view, ChartScore row)
            {
                if (view.TryGetValue(row.Key, out var best)) best.Raise(row);
                else view[row.Key] = row.Copy();
            }
        }

        // ---- writing

        private const string Nobody = "nobody";

        internal void AddPlay(Play play) => Locked(() =>
        {
            Directory.CreateDirectory(_dir);
            using var file = new FileStream(PlaysPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
            // A crash can leave half a line at the end. The new play starts on a line of its own.
            bool newline = false;
            if (file.Length != 0)
            {
                file.Seek(-1, SeekOrigin.End);
                newline = file.ReadByte() != '\n';
            }
            byte[] line = Encoding.UTF8.GetBytes((newline ? "\n" : "") + Line(play) + "\n");
            file.Seek(0, SeekOrigin.End);
            file.Write(line, 0, line.Length);
            file.Flush(true);
            return true;
        });

        private static string Line(Play play)
        {
            var o = new JsonObject();
            o.Set("id", play.Id);
            o.Set("person", play.Person);
            o.Set("server", play.Server);
            if (play.User != 0) o.Set("userId", Json.Number(play.User));
            foreach (var item in play.Score.Node().Items) o.Set(item.Key, item.Value);
            return AmeJson.WriteLine(o);
        }

        /// <summary>
        /// Keeps a scoreboard a server just sent. Rows it had last time and lacks now stay on this computer as a
        /// batch of their own.
        /// </summary>
        /// <returns>How many rows the server no longer had.</returns>
        internal int SaveAccount(Account fresh) => Locked(() =>
        {
            string path = AccountPath(fresh.Server, fresh.User);
            var people = fresh.People.ToList();
            int left = 0;
            if (File.Exists(path))
            {
                Account old = null;
                try { old = ReadAccount(path, new Pages()); }
                catch (Exception) { File.Move(path, path + ".unreadable-" + DateTime.UtcNow.Ticks); }
                if (old != null)
                {
                    people = people.Union(old.People).ToList();
                    var gone = old.Rows.Values.Where(r => !fresh.Rows.TryGetValue(r.Key, out var now) || r.Beats(now)).ToList();
                    left = gone.Count;
                    if (left != 0)
                    {
                        var batch = new Batch
                        {
                            Kind = old.FromGame ? FromCache : LeftServer, Label = fresh.Server,
                            Person = people.FirstOrDefault() ?? "", At = old.At,
                        };
                        batch.Rows.AddRange(gone);
                        AddBatch(batch);
                    }
                }
            }
            var text = new StringBuilder();
            var head = new JsonObject();
            head.Set("server", fresh.Server);
            head.Set("userId", Json.Number(fresh.User));
            head.Set("people", people.Cast<object>().ToList());
            head.Set("name", fresh.Name);
            head.Set("rating", Json.Number(fresh.Rating));
            head.Set("highestRating", Json.Number(fresh.HighestRating));
            head.Set("playCount", Json.Number(fresh.PlayCount));
            head.Set("at", fresh.At);
            if (fresh.FromGame) head.Set("fromGame", true);
            text.Append(AmeJson.WriteLine(head)).Append('\n');
            foreach (var row in fresh.Rows.Values.OrderBy(r => r.Key)) text.Append(AmeJson.WriteLine(row.Node())).Append('\n');
            Replace(path, text.ToString());
            return left;
        });

        private string AccountPath(string server, ulong user) => Path.Combine(_dir, "cloud",
            string.Concat(server.Select(c => char.IsLetterOrDigit(c) || c == '.' || c == '-' ? c : '_')) + "_" +
            user.ToString(CultureInfo.InvariantCulture) + ".jsonl");

        /// <summary>Stores a batch under a name of its own, or under <paramref name="name"/>.</summary>
        internal string AddBatch(Batch batch, string name = null) => Locked(() =>
        {
            if (batch.At.Length == 0) batch.At = Now();
            var head = new JsonObject();
            head.Set("kind", batch.Kind);
            head.Set("label", batch.Label);
            head.Set("person", batch.Person);
            head.Set("at", batch.At);
            var text = new StringBuilder(AmeJson.WriteLine(head)).Append('\n');
            foreach (var row in batch.Rows.OrderBy(r => r.Key)) text.Append(AmeJson.WriteLine(row.Node())).Append('\n');
            if (name == null)
            {
                string stem = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture) + "-" + batch.Kind;
                name = stem + ".jsonl";
                for (int n = 2; File.Exists(Path.Combine(BatchFolder, name)); n++) name = stem + "-" + n + ".jsonl";
            }
            Replace(Path.Combine(BatchFolder, name), text.ToString());
            return batch.File = name;
        });

        /// <summary>Takes a batch back. The file moves to batches\undone\, where the book no longer reads it.</summary>
        internal bool UndoBatch(string file) => Locked(() =>
        {
            if (string.IsNullOrEmpty(file) || file != Path.GetFileName(file)) return false;
            string path = Path.Combine(BatchFolder, file);
            if (!File.Exists(path)) return false;
            string dir = Path.Combine(BatchFolder, "undone");
            Directory.CreateDirectory(dir);
            string to = Path.Combine(dir, file);
            if (File.Exists(to)) to += "." + DateTime.UtcNow.Ticks;
            File.Move(path, to);
            return true;
        });

        /// <summary>
        /// The player says the plays of this chart so far were somebody else's (or takes that back). They stay in
        /// the file; later plays of the chart count again.
        /// </summary>
        internal void SetNotMine(string person, int music, int level, bool notMine) => Locked(() =>
        {
            var rows = File.Exists(NotMinePath) ? ReadNotMine() : new List<NotMine>();
            rows.RemoveAll(n => n.Person == person && n.Music == music && n.Level == level);
            if (notMine) rows.Add(new NotMine { Person = person, Music = music, Level = level, Until = Now() });
            var root = new JsonObject();
            root.Set("rows", rows.Select(n =>
            {
                var o = new JsonObject();
                o.Set("person", n.Person);
                o.Set("music", Json.Number(n.Music));
                o.Set("level", Json.Number(n.Level));
                o.Set("until", n.Until);
                return (object)o;
            }).ToList());
            Replace(NotMinePath, AmeJson.Write(root));
            return true;
        });

        internal void SaveProfile(string person, Profile profile) => Locked(() =>
        {
            var o = new JsonObject();
            o.Set("name", profile.Name);
            o.Set("rating", Json.Number(profile.Rating));
            o.Set("highestRating", Json.Number(profile.HighestRating));
            o.Set("playCount", Json.Number(profile.PlayCount));
            o.Set("source", profile.Source);
            o.Set("at", profile.At);
            o.Set("b50", profile.Best.Select(b =>
            {
                var row = new JsonObject();
                row.Set("music", Json.Number(b.Music));
                row.Set("level", Json.Number(b.Level));
                row.Set("achievement", Json.Number(b.Achievement));
                row.Set("rating", Json.Number(b.Single));
                row.Set("new", b.New);
                return (object)row;
            }).ToList());
            Replace(Path.Combine(_dir, "people", (person.Length == 0 ? Nobody : person) + ".json"), AmeJson.Write(o));
            return true;
        });

        // ---- first use

        internal bool Started => File.Exists(PlaysPath);

        /// <summary>
        /// First use: takes over what earlier versions left in saves\, which stays as it is. ame-stats kept the last
        /// 20 plays and the player's scoreboard with an account number, and per-chart bests without one. The account
        /// is tied to a card here only when there is one card and one account to choose from; otherwise the next
        /// login ties it.
        /// </summary>
        /// <returns>What was taken over, or null when the book was already in use.</returns>
        internal string Start(string server, IReadOnlyList<string> people) => Started ? null : Locked(() =>
        {
            if (Started) return null;
            var problems = new Pages();
            var ledger = new List<ScoreLedger.Row>();
            if (File.Exists(LedgerPath)) problems.Take(() => ledger.AddRange(ScoreLedger.Read(LedgerPath)));
            string ServerOf(ulong user) => ledger.FirstOrDefault(r => r.User == user)?.Server ?? server;
            string log = Path.Combine(_saves, "playlog");

            var plays = new List<Play>();
            foreach (string file in Files(Path.Combine(log, "plays")))
                problems.Take(() => { var play = StatsPlay(file, ServerOf); if (play != null) plays.Add(play); });

            Account account = null;
            string snapshot = Path.Combine(log, "player_snapshot.json");
            if (File.Exists(snapshot)) problems.Take(() => account = StatsAccount((JsonObject)AmeJson.Parse(File.ReadAllText(snapshot, Encoding.UTF8)), ServerOf));

            var users = new HashSet<ulong>(ledger.Select(r => r.User).Concat(plays.Select(p => p.User)));
            if (account != null) users.Add(account.User);
            users.Remove(0);
            var profile = account == null ? null : StatsProfile(snapshot);
            if (account != null && !File.Exists(AccountPath(account.Server, account.User)))
            {
                if (people.Count == 1 && users.Count == 1) account.People.Add(people[0]);
                SaveAccount(account);
                if (account.People.Count != 0 && profile != null) SaveProfile(people[0], profile);
            }

            var stats = new Batch { Kind = FromStats, Label = "ame-stats" };
            string summaries = Path.Combine(log, "summaries.json");
            if (File.Exists(summaries)) problems.Take(() => ReadStats((JsonObject)AmeJson.Parse(File.ReadAllText(summaries, Encoding.UTF8)), stats, problems));
            if (stats.Rows.Count != 0) AddBatch(stats, "ame-stats.jsonl");

            // Last, so an interrupted start runs again.
            Replace(PlaysPath, string.Concat(plays.Select(p => Line(p) + "\n")));
            return $"{plays.Count} play(s), {account?.Rows.Count ?? 0} chart(s) of an account, {stats.Rows.Count} chart(s) without a player" +
                   (problems.Unreadable == 0 ? "" : $"; {problems.Unreadable} unreadable, first: {problems.FirstProblem}");
        });

        private static Play StatsPlay(string file, Func<ulong, string> serverOf)
        {
            var o = (JsonObject)AmeJson.Parse(File.ReadAllText(file, Encoding.UTF8));
            if (Json.Flag(o, "isAutoPlay") || Json.Long(o, "musicId") <= 0) return null;
            ulong user = Json.Flag(o, "isGuest") || Json.Flag(o, "isOffline") ? 0 : Json.ULong(o, "userId");
            var counts = Json.Child(o, "counts");
            long Count(string grade) => Json.Long(counts, grade);
            uint achievement = (uint)Json.Long(o, "achievement");
            long good = Count("good"), great = Count("great"), hit = Count("critical") + Count("perfect") + great + good;
            bool full = hit != 0 && Count("miss") == 0 && hit * 3 == Json.Long(o, "maxDxScore");
            return new Play
            {
                Id = "stats-" + Path.GetFileNameWithoutExtension(file),
                Server = user == 0 ? Offline : serverOf(user), User = user,
                Score = new ChartScore
                {
                    Music = (int)Json.Long(o, "musicId"), Level = (int)Json.Long(o, "difficulty"), Achievement = achievement,
                    Dx = (uint)Json.Long(o, "dxScore"), At = Json.Text(o, "playedAtUtc"),
                    Combo = !full ? 0 : good != 0 ? 1 : great != 0 ? 2 : achievement == 1010000 ? 4 : 3,
                },
            };
        }

        private static Account StatsAccount(JsonObject o, Func<ulong, string> serverOf)
        {
            ulong user = Json.ULong(o, "userId");
            if (Json.Flag(o, "isGuest") || user == 0) return null;
            var account = new Account
            {
                Server = serverOf(user), User = user, Name = Json.Text(o, "playerName"), At = Json.Text(o, "capturedAtUtc"),
                Rating = (uint)Json.Long(o, "rating"), HighestRating = (uint)Json.Long(o, "highestRating"), PlayCount = (int)Json.Long(o, "playCount"),
                FromGame = true,
            };
            foreach (var row in Json.Objects(o, "musicDetails"))
            {
                var score = new ChartScore
                {
                    Music = (int)Json.Long(row, "musicId"), Level = (int)Json.Long(row, "level"),
                    Achievement = (uint)Json.Long(row, "achievement"), Dx = (uint)Json.Long(row, "deluxscoreMax"),
                    Combo = (int)Json.Long(row, "comboStatus"), Sync = (int)Json.Long(row, "syncStatus"), Plays = (uint)Json.Long(row, "playCount"),
                };
                account.Rows[score.Key] = score;
            }
            return account;
        }

        private static Profile StatsProfile(string snapshot)
        {
            var o = (JsonObject)AmeJson.Parse(File.ReadAllText(snapshot, Encoding.UTF8));
            var profile = new Profile
            {
                Name = Json.Text(o, "playerName"), At = Json.Text(o, "capturedAtUtc"), Source = "cloud",
                Rating = (uint)Json.Long(o, "rating"), HighestRating = (uint)Json.Long(o, "highestRating"), PlayCount = (int)Json.Long(o, "playCount"),
            };
            foreach (var row in Json.Objects(o, "b50"))
                profile.Best.Add(new BestEntry
                {
                    Music = (int)Json.Long(row, "musicId"), Level = (int)Json.Long(row, "level"),
                    Achievement = (uint)Json.Long(row, "achievement"), Single = (uint)Json.Long(row, "singleRate"), New = Json.Flag(row, "isNew"),
                });
            return profile;
        }

        private static void ReadStats(JsonObject o, Batch batch, Pages problems)
        {
            if (!o.TryGet("charts", out object charts) || !(charts is JsonObject map)) return;
            foreach (var chart in map.Items.Select(i => i.Value).OfType<JsonObject>())
                problems.Take(() =>
                {
                    var row = new ChartScore
                    {
                        Music = (int)Json.Long(chart, "musicId"), Level = (int)Json.Long(chart, "difficulty"),
                        Achievement = (uint)Json.Long(chart, "bestAchievement"), Dx = (uint)Json.Long(chart, "bestDxScore"),
                        Plays = (uint)Json.Long(chart, "playCount"), At = Json.Text(chart, "lastPlayedUtc"),
                    };
                    if (row.Music > 0) batch.Rows.Add(row);
                });
        }

        // ---- files

        private static T Locked<T>(Func<T> work)
        {
            using var gate = new Mutex(false, @"Local\AmeLauncher.Scores");
            bool held;
            try { held = gate.WaitOne(5000); }
            catch (AbandonedMutexException) { held = true; }
            if (!held) throw new IOException("成绩账本正忙，稍后再试。");
            try { return work(); }
            finally { gate.ReleaseMutex(); }
        }

        internal static void Replace(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null, true);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
