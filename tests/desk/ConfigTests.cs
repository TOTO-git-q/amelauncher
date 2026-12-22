using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Ame.Packages;
using AmeLauncher;
using static DeskTests.Sample;

namespace DeskTests
{
    internal static class ConfigTests
    {
        private static JsonObject Section(string path, string name) =>
            ((JsonObject)AmeJson.Parse(File.ReadAllText(path, Encoding.UTF8))).TryGet(name, out object v) ? (JsonObject)v : null;

        private const string Seed = "{\"schemaVersion\":1,\"future\":{\"x\":1},\"network\":{\"server\":\"" + Cloud + "\",\"keychip\":\"A111-11111111111\",\"serialNo\":\"ACAE00\"}," +
            "\"display\":{\"pacer\":\"vblank\"},\"aime\":{\"activeCard\":\"Main\",\"cards\":[{\"name\":\"Main\",\"accessCode\":\"" + CardA + "\",\"note\":\"keep\"}]}," +
            "\"mods\":{\"ame-hud\":{\"timingBar\":\"0\",\"own\":\"7\"}}}";

        internal static void Run()
        {
            string path = Program.Work("ame.json");
            File.WriteAllText(path, Seed, new UTF8Encoding(true));

            // A key the file does not have reads as its default, not as false or 0.
            var cfg = ConfigStore.LoadChecked(path);
            Check.That(cfg.Gameplay.ScoreCarryOver && cfg.Gameplay.OfflineScores && cfg.Timing.MusicLock && cfg.Display.Singularity, "switches that default to on");
            Check.Same("4/480/22", $"{cfg.Network.LoginLanes}/{cfg.Audio.CriServerHz}/{cfg.Gameplay.LockCredits}", "numbers");
            Check.Same(Seed, File.ReadAllText(path), "reading writes nothing");

            // The game saves while the launcher still holds what it read before.
            ModPreferences.Write(path, "ame-hud", new Dictionary<string, string> { ["timingBar"] = "1" });
            ConfigStore.Change(path, c => c.Gameplay.UnlockAll = false);
            Check.Same("1/7", string.Join("/", ModPreferences.Read(path)["ame-hud"].Values), "the game's change and the plugin's own key stay");
            Check.Same("unlockAll", string.Join(",", Section(path, "gameplay").Items.Select(i => i.Key)), "only the changed key is written");
            Check.That(Section(path, "future") != null && Section(path, "network").TryGet("serialNo", out _), "keys nobody here knows stay");
            Check.That(File.ReadAllBytes(path)[0] == 0xEF, "so does the mark at the start of the file");

            ConfigStore.Change(path, c => { c.Aime.Cards.Add(new AmeCard { Name = "B", AccessCode = CardB }); c.Display.Pacer = null; });
            Check.That(File.ReadAllText(path).Contains("\"note\""), "an unknown key inside a card stays too");
            Check.That(!Section(path, "display").TryGet("pacer", out _), "a setting taken back leaves the file");
            Check.Same(2, ConfigStore.LoadChecked(path).Aime.Cards.Count, "the new card is there");

            string before = File.ReadAllText(path);
            ConfigStore.Change(path, c => { });
            Check.Same(before, File.ReadAllText(path), "changing nothing changes nothing");

            // A file that cannot be read is never written over.
            const string broken = "{\"network\":";
            File.WriteAllText(path, broken);
            Check.Throws<Exception>(() => ConfigStore.Change(path, c => c.Gameplay.UnlockAll = true), "a broken file is refused");
            Check.Throws<Exception>(() => ConfigStore.LoadChecked(path), "and reported");
            Check.Same(broken, File.ReadAllText(path), "and left as it is");

            File.Delete(path);
            ConfigStore.Change(path, c => c.CartridgePath = "X:\\game");
            Check.That(Section(path, "network").TryGet("loginLanes", out _) && Section(path, "gameplay").TryGet("scoreCarryOver", out _), "a new file has every key");
            Check.Same(0, ConfigStore.LoadChecked(path).Aime.Cards.Count, "and no made-up card");

            BothAtOnce(path);
            Wallet();
        }

        private static void BothAtOnce(string path)
        {
            Parallel.For(0, 40, i =>
            {
                if (i % 2 == 0)
                    ConfigStore.Change(path, c =>
                    {
                        c.Network.Profiles = c.Network.Profiles ?? new List<AmeChannelProfile>();
                        c.Network.Profiles.Add(new AmeChannelProfile { Id = "c" + i });
                    });
                else ModPreferences.Write(path, "mod" + i, new Dictionary<string, string> { ["v"] = "1" });
            });
            var cfg = ConfigStore.LoadChecked(path);
            Check.Same("20/20", cfg.Network.Profiles.Count + "/" + cfg.Mods.Count, "the launcher and the game saving at once lose nothing");
            Check.Same(1, Directory.GetFiles(Path.GetDirectoryName(path), "ame.json*").Length, "no temporary file left");
        }

        private static void Wallet()
        {
            var cards = PlayerCareer.Wallet(ConfigStore.FromJson(Seed)).ToList();
            Check.Same(CardA, CardWallet.Active("main", cards), "the card in use by name");
            Check.Same(CardB, CardWallet.Active(CardB, cards), "or by number");
            Check.Same(CardA, CardWallet.Active("gone", cards), "else the first");
            Check.Same("", CardWallet.Active("Main", new KeyValuePair<string, string>[0]), "or none");
            Check.Same("Main 2", CardWallet.FreeName("Main", CardB, cards), "a second card never takes the first one's name");
            Check.Same("Main", CardWallet.FreeName("Main", CardA, cards), "the same card keeps its name");
            Check.Same("Card 0000", CardWallet.FreeName(" ", CardB, cards), "a card without a name gets one");
        }
    }

    internal static class ChannelTests
    {
        internal static void Run()
        {
            var n = new AmeNetwork
            {
                Server = Cloud, AimeDb = "aime.example.net", Keychip = "MAIN",
                Profiles = new List<AmeChannelProfile>
                {
                    new AmeChannelProfile { Id = "f", Name = "Friend", Server = "http://friend.example:8080/x" },
                    new AmeChannelProfile { Id = "own", Server = "own.example", AimeDb = "cards.own.example", Keychip = "OWN" },
                    new AmeChannelProfile { Id = "none" },
                },
            };
            string Now() => $"{n.ActiveProfile} {n.Mode} {n.Server} {n.AimeDb} {n.Keychip}";
            string main = $"online online {Cloud} aime.example.net MAIN";

            ChannelProfiles.Select(n, "f");
            Check.Same("f online http://friend.example:8080/x friend.example MAIN", Now(), "cards are looked up at the channel itself, not at the main server's place");
            ChannelProfiles.Select(n, "own");
            Check.Same("own online own.example cards.own.example OWN", Now(), "a channel with everything of its own");
            ChannelProfiles.Select(n, "offline");
            Check.Same($"offline offline {Cloud} aime.example.net MAIN", Now(), "offline keeps the main server's data");
            ChannelProfiles.Select(n, "online");
            Check.Same(main, Now(), "back to the main channel, unchanged");
            Check.That(n.PrimaryOnline == null, "nothing left aside");
            Check.Throws<ArgumentException>(() => ChannelProfiles.Select(n, "none"), "a channel without a server");
            Check.Throws<ArgumentException>(() => ChannelProfiles.Select(n, "missing"), "a channel that is not there");
            Check.Same(main, Now(), "a refused switch changes nothing");

            ChannelProfiles.Select(n, "f");
            ChannelProfiles.UpdateAccount(n, "friend2.example", "friend.example", "NEW");
            Check.Same("f online friend2.example friend2.example NEW", Now(), "a new server brings its own card server");
            Check.Same("NEW", ChannelProfiles.Find(n, "f").Keychip, "the change is the channel's");
            ChannelProfiles.Select(n, "online");
            Check.Same(main, Now(), "and not the main one's");
            ChannelProfiles.UpdateAccount(n, "", "", "");
            Check.Same(main, Now(), "blank fields change nothing");
            ChannelProfiles.UpdateAccount(n, "play.mumur.net", "aime.example.net", "");
            Check.Same("online online play.mumur.net aime.mumur.net MAIN", Now(), "MuNET's cards have a server of their own");

            ChannelProfiles.Select(n, "offline");
            ChannelProfiles.UpdateAccount(n, Cloud, "cards.example.net", "EDITED");
            ChannelProfiles.Select(n, "online");
            Check.Same($"online online {Cloud} cards.example.net EDITED", Now(), "edited while offline, used online");
            ChannelProfiles.Select(n, "own");
            ChannelProfiles.Remove(n, "own");
            Check.Same($"online online {Cloud} cards.example.net EDITED", Now(), "deleting the channel in use goes back to the main one");
            Check.Same("f,none", string.Join(",", n.Profiles.Select(p => p.Id)), "the others stay");
        }
    }
}
