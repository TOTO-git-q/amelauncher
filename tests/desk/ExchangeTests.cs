using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Ame.Packages;
using AmeLauncher;
using static DeskTests.Sample;

namespace DeskTests
{
    internal static class ExchangeTests
    {
        private static readonly string[] Five = { "5.0", "8.2", "12.6", "14.8", "15.0" };

        internal static void Run()
        {
            Numbers();
            RoundTrip();
            OtherPeoplesTables();
            NotATable();
        }

        private static void Numbers()
        {
            Check.Same(333, ScoreExchange.Rating(148, 1005000), "14.8 at 100.5%");
            Check.Same(337, ScoreExchange.Rating(150, 1010000), "15.0 at 101%: nothing more above 100.5%");
            Check.Same(295, ScoreExchange.Rating(137, 1000000), "13.7 at 100%");
            Check.Same(316, ScoreExchange.Rating(148, 999999), "one short of 100%");
            Check.Same(0, ScoreExchange.Rating(148, 99999), "under 10%");
            foreach (var (constant, label) in new[] { (69, "6"), (70, "7"), (75, "7"), (76, "7+"), (146, "14+"), (150, "15") })
                Check.Same(label, ScoreExchange.LevelLabel(constant), "level " + constant);
        }

        private static Dictionary<int, Track> Library()
        {
            var made = Song(12345, "自制谱", "", "", "", "13.0");
            made.custom = true;
            return Songs(Song(834, "PANDORA PARADOXXX", Five), Song(131, "Link", "3.0", "6.0", "8.0", "11.0"), Song(383, "Link", "4.0", "7.0", "9.0", "12.7"),
                Song(502, "Both", Five), Song(10502, "Both", Five), Song(10500, "Comma, Comma", Five), Song(10501, "Say \"Hi\" again, friend", Five),
                Song(11422, "♪ 11422", Five), Song(10600, "Twin", "", "", "", "13.0"), Song(10601, "Twin", "", "", "", "13.5"),
                Song(100834, "[宴]PANDORA", "14.0"), made);
        }

        private static void RoundTrip()
        {
            var songs = Library();
            var rows = new[]
            {
                Score(834, 4, 1010000, 2500, 4, 4), Score(834, 3, 1003456, 2200, 1, 5), Score(131, 3, 990000, 900), Score(383, 3, 980000, 800, 2, 3),
                Score(502, 3, 1000000, 1), Score(10502, 3, 999999, 2, 0, 1), Score(10500, 0, 500000, 3), Score(10501, 1, 970000, 4, 3, 2), Score(11422, 2, 800000, 5),
                Score(10600, 3, 940000, 6), Score(10601, 3, 950000, 7),
            };
            var others = new[] { Score(100834, 0, 1500000), Score(12345, 3, 1000000), Score(777, 3, 1000000), Score(834, 0, 0) };
            string folder = Program.Work("export");
            var done = ScoreExchange.Export(rows.Concat(others), songs, folder, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
            Check.Same(rows.Length, done.Charts, "charts written");
            Check.Same(2, done.Custom, "宴 and home-made charts left out");
            Check.Same(1, done.NotInstalled, "a chart without a known level left out");

            string Text(string site) => File.ReadAllText(Path.Combine(folder, site + ".csv"));
            Check.That(Text("水鱼").StartsWith("曲名,类别,难度,等级,定数,达成率,DX分数, DX Rating\n"), "水鱼's own header");
            Check.That(Text("水鱼").Contains("\nPANDORA PARADOXXX,SD,Re:MASTER,15,15.0,101.0000,2500,338\n"), "an AP counts one more");
            Check.That(Text("水鱼").Contains("\nLink(CoF),SD,Master,12+,12.7,98.0000,800,"), "song 383 by 水鱼's name");
            Check.That(Text("落雪").Contains("\n834,PANDORA PARADOXXX,15,4,101.0000,app,fsdp,2500,337.68,sssp,standard,"), "落雪's line");
            Check.That(Text("MuNET").Contains("\r\n502,Both,dx,3,99.9999,2,,fs\r\n") && Text("MuNET").Contains("\r\n502,Both,std,3,100.0000,1,,\r\n"), "MuNET's two lines of one number");
            Check.That(File.ReadAllBytes(Path.Combine(folder, "MuNET.csv"))[0] == 'i', "no mark at the start");

            foreach (string site in new[] { "水鱼", "落雪", "MuNET" })
            {
                var back = ScoreExchange.Import(Path.Combine(folder, site + ".csv"), songs);
                Check.Same(site, back.Format, "recognised");
                Check.Same("0/0", back.Unknown + "/" + back.Broken, site + " reads back whole: " + string.Join(" ", back.Notes));
                // 水鱼's table has no columns for FC and FS.
                string Kept(IEnumerable<ChartScore> table) => string.Join("\n", table.OrderBy(r => r.Key)
                    .Select(s => site == "水鱼" ? $"{s.Music}/{s.Level} {s.Achievement} dx{s.Dx}" : Sample.Text(s)));
                Check.Same(Kept(rows), Kept(back.Rows), site + " there and back");
            }
            Check.Same("2026-01-02T03:04:05Z", ScoreExchange.Import(Path.Combine(folder, "落雪.csv"), songs).Rows[0].At, "落雪 keeps the time of the play");
        }

        private static void OtherPeoplesTables()
        {
            var songs = Library();
            string path = Program.Work("in.csv");
            const string table = "曲名,类别,难度,等级,定数,达成率,DX分数, DX Rating\n" +
                "PANDORA PARADOXXX,SD,Re:Master,15,15.0,100.5000%,2400,337\n" +
                "\"Say \"Hi\" again, friend\",DX,Master,14+,14.8,97.0000,1,1\n" +
                "没装的歌,DX,Master,14,14.0,97.0000,1,1\n" +
                "Both,DX,Mast,14,14.0,97,1,1\n" +
                "Both,DX,Master,14,14.8,101.5,1,1\n";
            foreach (var encoding in new Encoding[] { new UTF8Encoding(true), Encoding.GetEncoding(936) })
            {
                File.WriteAllText(path, table.Replace("\n", "\r\n"), encoding);
                var read = ScoreExchange.Import(path, songs);
                Check.Same("834/4 1005000 dx2400 c0 s0 p0|10501/3 970000 dx1 c0 s0 p0", string.Join("|", read.Rows.Select(Sample.Text)), "read as " + encoding.WebName);
                Check.Same("1/2", read.Unknown + "/" + read.Broken, "one song not here, two lines nonsense");
                Check.That(read.Notes[0].Contains("第 4 行") && read.Notes[0].Contains("没装的歌"), "says which: " + read.Notes[0]);
            }
            File.WriteAllText(path, "id,song_name,song_type,level_index,achievements,dx_score,fc,fs\n834,x,std,3,99.5,1,FC+,FDX+\n834,x,standard,2,99.5,1,ap,sync\n834,x,utage,2,99.5,1,,\n0,x,dx,2,99.5,1,,\n");
            var other = ScoreExchange.Import(path, songs);
            Check.Same("834/3 995000 dx1 c2 s4 p0|834/2 995000 dx1 c3 s5 p0", string.Join("|", other.Rows.Select(Sample.Text)), "other spellings of the flags");
            Check.Same(2, other.Broken, "宴 rows and number 0");
        }

        private static void NotATable()
        {
            var songs = Library();
            string path = Program.Work("no.csv");
            foreach (string text in new[] { "", "\n\n", "hello", "id,name\n1,2\n", "{\"a\":1}" })
            {
                File.WriteAllText(path, text);
                Check.Throws<InvalidDataException>(() => ScoreExchange.Import(path, songs), "refuses '" + text + "'");
            }
            Check.Same(0, ScoreExchange.Export(new[] { Score(777, 3, 1) }, songs, Program.Work("nothing"), DateTime.UtcNow).Charts, "nothing to export");
            Check.That(!Directory.Exists(Program.Work("nothing")), "and no empty folder left");
        }
    }
}
