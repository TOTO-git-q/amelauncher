using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ame.Packages;
using static DeskTests.Sample;

namespace DeskTests
{
    internal static class LedgerTests
    {
        private static readonly List<string> Warnings = new List<string>();
        private static ScoreLedger Open(string path) => new ScoreLedger(path, (text, _) => Warnings.Add(text));

        internal static void Run()
        {
            Warnings.Clear();
            string path = Program.Work("score-ledger.json");
            var ledger = Open(path);
            Check.That(ledger.Record(Cloud, 7, Score(10001, 3, 1000000, 2000, 1, 5, "2026-01-01T00:00:00Z")), "a new best");
            Check.That(!ledger.Record(Cloud, 7, Score(10001, 3, 990000, 1900)), "a worse play is not news");
            Check.That(ledger.Record(Cloud, 7, Score(10001, 3, 990000, 0, 0, 1, "")), "FS after SYNC is");
            Check.Same("10001/3 1000000 dx2000 c1 s1 p0", Text(ledger.Of(Cloud, 7).Single().Score), "best of each field");
            Check.Same("2026-01-01T00:00:00Z", ledger.Of(Cloud, 7).Single().Score.At, "when it was played, not when it was noted");
            ledger.Record(Cloud, 7, Score(10002, 3, 980000, 0, 0, 0, ""));
            ledger.Record(Cloud, 8, Score(10001, 3, 970000));
            ledger.Record(Friend, 7, Score(10001, 3, 960000));
            Check.Same(2, ledger.Of(Cloud, 7).Count, "rows are per account and server");
            Check.That(ledger.Of(Cloud, 7)[1].Score.At.Length != 0, "an undated best gets the time it was noted");

            ledger = Open(path);
            Check.Same(4, ledger.Count, "read back");
            Check.Same("10001/3 1000000 dx2000 c1 s1 p0", Text(ledger.Of(Cloud, 7)[0].Score), "with every field");

            // Login: the server shows one of the two.
            var rows = ledger.Of(Cloud, 7);
            Check.Same(1, ledger.Settle(new List<ScoreLedger.Row> { rows[0] }, new List<ScoreLedger.Row> { rows[1] }).Count, "the missing one is sent again");
            Check.Same(1, ledger.Of(Cloud, 7).Count, "the other is done");
            for (int login = 1; login <= 3; login++)
            {
                rows = ledger.Of(Cloud, 7);
                Check.Same(1, ledger.Settle(new List<ScoreLedger.Row>(), rows).Count, "sent at login " + login);
                ledger.Sent(rows);
            }
            Check.Same(0, ledger.Settle(new List<ScoreLedger.Row>(), ledger.Of(Cloud, 7)).Count, "taken three times and never kept: not sent for ever");
            Check.That(Open(path).Of(Cloud, 7).Single().Refused, "marked, and still on file");
            Check.Same(1, Warnings.Count, "said once");
            Check.Same(0, ledger.Settle(new List<ScoreLedger.Row>(), ledger.Of(Cloud, 7)).Count, "next login the same");
            Check.Same(1, Warnings.Count, "without saying it again");
            ledger.Record(Cloud, 7, Score(10002, 3, 990000));
            Check.That(!ledger.Of(Cloud, 7).Single().Refused, "a better score starts over");
            Check.Same(1, ledger.Settle(new List<ScoreLedger.Row>(), ledger.Of(Cloud, 7)).Count, "and is sent");

            ledger.Accepted(Cloud, 7, 10002, 3);
            Check.That(Open(path).Of(Cloud, 7).Single().Uploaded, "a receipt is noted");
            Check.Same(1, Open(path).Of(Cloud, 7).Count, "but only the next download proves it");
            ledger.Forget(10001, 3, r => r.User == 8);
            Check.Same("7", string.Join(",", Open(path).Of(Friend, 7).Select(r => r.User)), "forgetting one player's chart leaves the others'");
            Check.Same(0, Open(path).Of(Cloud, 8).Count, "forgotten");

            // The file as the game wrote it on 12-17.
            string old = Program.Work("old-ledger.json");
            File.WriteAllText(old, "{\"version\":1,\"rows\":[{\"server\":\"play.example.net\",\"userId\":7,\"musicId\":11681,\"level\":3,\"achievement\":1003000,\"dxScore\":2100,\"combo\":1,\"sync\":5,\"sends\":0,\"at\":\"2026-12-17T14:00:00Z\"}]}");
            Check.Same("11681/3 1003000 dx2100 c1 s5 p0", Text(Open(old).Of(Cloud, 7).Single().Score), "an older file still reads");

            foreach (string broken in new[] { "{", "[]", "{\"rows\":3}", "{\"rows\":[{\"musicId\":1}]}" })
            {
                string bad = Program.Work("bad-ledger.json");
                File.WriteAllText(bad, broken);
                Check.Same(0, Open(bad).Count, "an unreadable file starts empty");
                string aside = Directory.GetFiles(Program.Work(""), "bad-ledger.json.unreadable-*").Single();
                Check.Same(broken, File.ReadAllText(aside), "and is put aside, not overwritten");
                File.Delete(aside);
            }
        }
    }
}
