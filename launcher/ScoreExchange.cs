using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Ame.Packages;

namespace AmeLauncher
{
    /// <summary>
    /// Score tables other sites read and write. The three layouts are the sites' own: 水鱼's "导出为 csv", 落雪's
    /// backup CSV, and the file the MuNET portal imports. 落雪 and MuNET name a song by its number without the DX
    /// prefix; 水鱼 names it by title only.
    /// </summary>
    internal static class ScoreExchange
    {
        internal const string Fish = "水鱼", Snow = "落雪", Munet = "MuNET";

        private static readonly string[] Levels = { "Basic", "Advanced", "Expert", "Master", "Re:MASTER" };
        private static readonly string[] Combo = { "", "fc", "fcp", "ap", "app" };
        private static readonly string[] Sync = { "", "fs", "fsp", "fsd", "fsdp", "sync" };
        private const string FishHeader = "曲名,类别,难度,等级,定数,达成率,DX分数, DX Rating";
        private const string SnowHeader = "id,song_name,level,level_index,achievements,fc,fs,dx_score,dx_rating,rate,song_type,upload_time,play_time";
        private const string MunetHeader = "id,song_name,song_type,level_index,achievements,dx_score,fc,fs";

        // UserRate's table: achievement (100.5% = 1005000) and the factor from there up, in tenths.
        private static readonly int[,] Factors =
        {
            { 1005000, 224 }, { 1004999, 222 }, { 1000000, 216 }, { 999999, 214 }, { 995000, 211 }, { 990000, 208 },
            { 989999, 206 }, { 980000, 203 }, { 970000, 200 }, { 969999, 176 }, { 940000, 168 }, { 900000, 152 },
            { 800000, 136 }, { 799999, 128 }, { 750000, 120 }, { 700000, 112 }, { 600000, 96 }, { 500000, 80 },
            { 400000, 64 }, { 300000, 48 }, { 200000, 32 }, { 100000, 16 },
        };
        private static readonly (uint from, string name)[] Ranks =
        {
            (1005000, "sssp"), (1000000, "sss"), (995000, "ssp"), (990000, "ss"), (980000, "sp"), (970000, "s"), (940000, "aaa"),
            (900000, "aa"), (800000, "a"), (750000, "bbb"), (700000, "bb"), (600000, "b"), (500000, "c"), (0, "d"),
        };

        internal sealed class Exported
        {
            internal string Folder;
            internal int Charts, NotInstalled, Custom;
        }

        internal sealed class Imported
        {
            internal string Format;
            internal readonly List<ChartScore> Rows = new List<ChartScore>();
            internal int Unknown, Broken;
            internal readonly List<string> Notes = new List<string>();
        }

        // ---- out

        internal static Exported Export(IEnumerable<ChartScore> scores, IReadOnlyDictionary<int, Track> songs, string folder, DateTime now)
        {
            var result = new Exported { Folder = folder };
            var fish = new StringBuilder(FishHeader).Append('\n');
            var snow = new StringBuilder(SnowHeader).Append('\n');
            var munet = new StringBuilder(MunetHeader).Append("\r\n");
            foreach (var row in scores.Where(r => r.Achievement != 0).OrderBy(r => r.Music).ThenBy(r => r.Level))
            {
                // The sites know neither 宴 charts nor charts somebody made.
                if (row.Music >= 100000 || row.Level > 4) { result.Custom++; continue; }
                if (!songs.TryGetValue(row.Music, out var song) || !TryConstant(song, row.Level, out int constant)) { result.NotInstalled++; continue; }
                if (song.custom) { result.Custom++; continue; }
                bool dx = row.Music >= 10000;
                string title = Title(song), percent = (row.Achievement / 10000m).ToString("0.0000", CultureInfo.InvariantCulture);
                string label = LevelLabel(constant), exact = (constant / 10m).ToString("0.0", CultureInfo.InvariantCulture);
                string id = (row.Music % 10000).ToString(CultureInfo.InvariantCulture), index = row.Level.ToString(CultureInfo.InvariantCulture);
                string fc = Pick(Combo, row.Combo), fs = Pick(Sync, row.Sync);

                string shown = row.Music == LinkCof ? "Link(CoF)" : title;
                fish.Append(shown.Contains(",") ? "\"" + shown + "\"" : shown).Append(',').Append(dx ? "DX" : "SD").Append(',').Append(Levels[row.Level])
                    .Append(',').Append(label).Append(',').Append(exact).Append(',').Append(percent).Append(',').Append(row.Dx).Append(',')
                    .Append(Rating(constant, row.Achievement) + (row.Combo >= 3 ? 1 : 0)).Append('\n');

                decimal exactRating = constant / 10m * Factor(row.Achievement) / 10m * Math.Min(row.Achievement, 1005000u) / 1000000m;
                snow.Append(Join(id, title, label, index, percent, fc, fs, row.Dx.ToString(CultureInfo.InvariantCulture),
                    exactRating.ToString("0.####", CultureInfo.InvariantCulture), Ranks.First(r => row.Achievement >= r.from).name,
                    dx ? "dx" : "standard", Local(now), Local(row.At))).Append('\n');

                munet.Append(Join(id, title, dx ? "dx" : "std", index, percent, row.Dx.ToString(CultureInfo.InvariantCulture), fc, fs)).Append("\r\n");
                result.Charts++;
            }
            if (result.Charts == 0) return result;
            Directory.CreateDirectory(folder);
            foreach (var file in new[] { (Fish, fish), (Snow, snow), (Munet, munet) })
                File.WriteAllText(Path.Combine(folder, file.Item1 + ".csv"), file.Item2.ToString(), new UTF8Encoding(false));
            return result;
        }

        internal static int Factor(uint achievement)
        {
            for (int i = 0; i < Factors.GetLength(0); i++) if (achievement >= Factors[i, 0]) return Factors[i, 1];
            return 0;
        }

        /// <summary>The game's single-chart rating before its AP bonus; <paramref name="constant"/> 148 is 14.8.</summary>
        internal static int Rating(int constant, uint achievement) =>
            (int)((long)constant * Math.Min(achievement, 1005000u) * Factor(achievement) / 100000000);

        /// <summary>"14.7" reads 14+. Only level 7 and up has a plus, from .6 (checked against every installed chart).</summary>
        internal static string LevelLabel(int constant) =>
            (constant / 10).ToString(CultureInfo.InvariantCulture) + (constant >= 70 && constant % 10 >= 6 ? "+" : "");

        internal static bool TryConstant(Track song, int level, out int constant)
        {
            constant = 0;
            string text = song.levels.FirstOrDefault(l => l.slot == level)?.level;
            if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal value)) return false;
            constant = (int)(value * 10);
            return true;
        }

        private static string Pick(string[] names, int value) => (uint)value < (uint)names.Length ? names[value] : "";
        // Song 11422 is called U+3000. The library shows a note sign for a blank title.
        private static string Title(Track song) => song.title == "♪ " + song.id ? "\u3000" : song.title;
        private static string Local(DateTime utc) => utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        private static string Local(string at) => DateTime.TryParse(at, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc) ? Local(utc) : "";
        private static string Join(params string[] fields) => string.Join(",", fields.Select(f =>
            f.IndexOfAny(new[] { '"', ',', '\r', '\n' }) >= 0 ? "\"" + f.Replace("\"", "\"\"") + "\"" : f));

        // ---- in

        // Two standard charts are called Link. 水鱼 calls number 383 Link(CoF).
        private const int LinkCof = 383, Link = 131;

        internal static Imported Import(string path, IReadOnlyDictionary<int, Track> songs)
        {
            var info = new FileInfo(path);
            if (info.Length > 32 * 1024 * 1024) throw new InvalidDataException("文件太大，不像成绩表。");
            var table = Parse(Decode(File.ReadAllBytes(path)));
            if (table.Count == 0) throw new InvalidDataException("文件是空的。");
            var header = table[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
            var result = new Imported();
            int Column(string name) => header.IndexOf(name);
            bool byTitle = Column("曲名") >= 0 && Column("难度") >= 0 && Column("达成率") >= 0;
            if (!byTitle && !new[] { "id", "level_index", "achievements", "song_type" }.All(header.Contains))
                throw new InvalidDataException("认不出这张表。能读水鱼、落雪和 MuNET 的成绩 CSV。");
            result.Format = byTitle ? Fish : Column("dx_rating") >= 0 || Column("rate") >= 0 ? Snow : Munet;

            var titles = songs.Values.Where(s => s.id < 100000 && !s.custom).ToLookup(s => Plain(Title(s)) + (s.id >= 10000 ? "|dx" : "|sd"));
            for (int n = 1; n < table.Count; n++)
            {
                var line = table[n];
                string Cell(string name) { int i = Column(name); return i >= 0 && i < line.Count ? line[i].Trim() : ""; }
                void Skip(string why, bool broken)
                {
                    if (broken) result.Broken++; else result.Unknown++;
                    if (result.Notes.Count < 20) result.Notes.Add("第 " + (n + 1) + " 行：" + why);
                }

                int level = byTitle ? LevelIndex(Cell("难度")) : int.TryParse(Cell("level_index"), out int index) ? index : -1;
                if (!TryAchievement(Cell(byTitle ? "达成率" : "achievements"), out uint achievement) || level < 0 || level > 4)
                {
                    Skip("难度或达成率读不懂", true);
                    continue;
                }
                int music;
                if (byTitle)
                {
                    string title = Raw(line, Column("曲名"));
                    bool dx = Cell("类别").Equals("DX", StringComparison.OrdinalIgnoreCase);
                    music = Find(title, dx, level, Cell("定数"), titles);
                    if (music == 0) { Skip("本机没有「" + title.Trim() + "」", false); continue; }
                }
                else
                {
                    string type = Cell("song_type").ToLowerInvariant();
                    if (!int.TryParse(Cell("id"), out int id) || id <= 0 || id >= 100000 || (type != "dx" && type != "std" && type != "standard" && type != "sd"))
                    {
                        Skip("编号或类型读不懂", true);
                        continue;
                    }
                    music = id % 10000 + (type == "dx" ? 10000 : 0);
                }
                uint.TryParse(Cell(byTitle ? "dx分数" : "dx_score"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint score);
                result.Rows.Add(new ChartScore
                {
                    Music = music, Level = level, Achievement = achievement, Dx = score,
                    Combo = Flag(Cell("fc"), "fc", "fcp", "ap", "app"), Sync = Flag(Cell("fs"), "fs", "fsp", "fsd", "fsdp", "sync"),
                    At = Utc(Cell("play_time")),
                });
            }
            return result;
        }

        private static string Raw(List<string> line, int column) => column < line.Count ? line[column] : "";

        private static int Find(string title, bool dx, int level, string constant, ILookup<string, Track> titles)
        {
            if (!dx && Plain(title) == "link(cof)") return LinkCof;
            var hits = titles[Plain(title) + (dx ? "|dx" : "|sd")].ToList();
            if (hits.Count > 1 && !dx && Plain(title) == "link") return Link;
            if (hits.Count > 1)
                hits = hits.Where(s => TryConstant(s, level, out int own) && decimal.TryParse(constant, NumberStyles.Number,
                    CultureInfo.InvariantCulture, out decimal wanted) && own == (int)(wanted * 10)).ToList();
            return hits.Count == 1 ? hits[0].id : 0;
        }

        private static string Plain(string title)
        {
            string text = (title ?? "").Normalize(NormalizationForm.FormKC).Trim().ToLowerInvariant();
            return text.Length == 0 ? "\u3000" : text;
        }

        private static int LevelIndex(string name)
        {
            string text = name.Replace(" ", "").Replace(":", "").ToLowerInvariant();
            return Array.FindIndex(Levels, l => l.Replace(":", "").ToLowerInvariant() == text);
        }

        private static bool TryAchievement(string text, out uint value)
        {
            value = 0;
            if (!decimal.TryParse(text.TrimEnd('%'), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal percent) || percent < 0 || percent > 101) return false;
            value = (uint)Math.Round(percent * 10000);
            return true;
        }

        // Position in the list is the game's own flag number; "fc+" and "fdx+" are other tools' spellings.
        private static int Flag(string text, params string[] names) =>
            Array.IndexOf(names, text.ToLowerInvariant().Replace("fdx", "fsd").Replace("+", "p")) + 1;

        private static string Utc(string local) => DateTime.TryParse(local, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out var utc) ? ScoreBook.Stamp(utc) : "";

        private static string Decode(byte[] data)
        {
            try { return new UTF8Encoding(false, true).GetString(data).TrimStart('\uFEFF'); }
            catch (DecoderFallbackException) { return Encoding.GetEncoding(936).GetString(data); }   // 水鱼 also exports GBK
        }

        // 水鱼 quotes a title with a comma but does not double the quotes inside it, so a quote ends the field only
        // where a field can end.
        internal static List<List<string>> Parse(string text)
        {
            var table = new List<List<string>>();
            var line = new List<string>();
            var cell = new StringBuilder();
            bool quoted = false;
            void EndCell() { line.Add(cell.ToString()); cell.Clear(); }
            void EndLine() { EndCell(); if (line.Any(c => c.Trim().Length != 0)) table.Add(line); line = new List<string>(); }
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i], next = i + 1 < text.Length ? text[i + 1] : '\n';
                if (quoted)
                {
                    if (c == '"' && next == '"') { cell.Append('"'); i++; }
                    else if (c == '"' && (next == ',' || next == '\r' || next == '\n')) quoted = false;
                    else cell.Append(c);
                }
                else if (c == '"' && cell.Length == 0) quoted = true;
                else if (c == ',') EndCell();
                else if (c == '\n') EndLine();
                else if (c != '\r') cell.Append(c);
            }
            if (cell.Length != 0 || line.Count != 0) EndLine();
            return table;
        }
    }
}
