using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Ame.Packages;
using AmeLauncher;

namespace DeskTests
{
    internal static class ModTests
    {
        private static void Plugin(string id, bool hot, string requires = "")
        {
            string dir = Path.Combine(LauncherPaths.ModsDir, id);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "x.dll"), "");
            File.WriteAllText(Path.Combine(dir, "plugin.json"), "{\"schemaVersion\":2,\"id\":\"" + id + "\",\"version\":\"1.0.0\",\"apiVersion\":\"1.0\",\"contract\":\"Ame.Api\",\"entryDll\":\"x.dll\",\"entryType\":\"X\"," +
                "\"hotToggle\":" + (hot ? "true" : "false") + ",\"requires\":[" + requires + "],\"settings\":[{\"key\":\"enable\",\"type\":\"bool\",\"default\":\"1\"}]}");
        }

        internal static void Run()
        {
            Plugin("hot", true);
            Plugin("cold", false);
            Plugin("needs-cold", true, "\"cold\"");
            string path = LauncherPaths.ConfigPath, said = "";
            var cfg = ConfigStore.LoadChecked(path);
            // What the next start of the game would load, read from the file as the game reads it.
            string Loads() => string.Join(",", ModVault.Catalog(ConfigStore.LoadChecked(path)).All.Where(m => m.Ready).Select(m => m.Id));
            bool Set(string id, bool on, bool running) => ModVault.SetEnabled(cfg, id, on, running, out said);

            Check.Same("cold,hot,needs-cold", Loads(), "on unless switched off");
            Check.That(Set("hot", false, true) && said.Contains("本曲结束后"), "a hot plugin goes while the game runs, and the answer says when: " + said);
            Check.Same("cold,needs-cold", Loads(), "the next start leaves it out too");
            Check.That(Set("hot", false, true), "switching it off twice is fine");
            Check.That(!Set("cold", false, true) && said.Contains("退出游戏"), "a cold one waits for the game to end, and the answer says so: " + said);
            Check.Same("cold,needs-cold", Loads(), "a refused switch changes nothing");
            Check.That(!Set("cold", false, false) && said.Contains("needs-cold"), "not while another one needs it: " + said);
            Check.That(Set("needs-cold", false, false) && Set("cold", false, false), "in the right order");
            Check.Same("", Loads(), "all off");
            Check.That(!Set("needs-cold", true, false), "no start without what it needs");
            Check.That(!Set("gone", true, false), "a plugin that is not there");

            ModPreferences.Write(path, "hot", new Dictionary<string, string> { ["size"] = "3" });
            Check.That(Set("hot", true, false), said);
            Check.Same("3", ModPreferences.Read(path)["hot"]["size"], "its own settings survive the switch");
            Check.Same("hot", Loads(), "back on");
            SessionLog();
        }

        // What the game's plugin host writes to its log.
        private static void SessionLog()
        {
            string path = Program.Work("ame_runtime.log");
            var running = new RunningMods(path);
            void Write(string text) => File.AppendAllText(path, text, new UTF8Encoding(false));
            Check.That(!running.Poll() && running.Ids == null, "no log yet: nothing is known");
            Write("[01:00:01] [ERROR] [ModHost] Failed loading plugin cold: x\n[01:00:02] [INFO] [ModHost] 1/2 enabled plugins runn");
            Check.That(running.Poll() && running.Ids == null && running.Failed.Contains("cold"), "a failure is known at once, half a line is not read");
            Write("ing: hot\r\n");
            Check.That(running.Poll() && running.Ids.SetEquals(new[] { "hot" }), "the report");
            Check.That(!running.Poll(), "nothing new");
            Write("[01:10:00] [INFO] [ModHost] 0/0 enabled plugins running: \n");
            Check.That(running.Poll() && running.Ids.Count == 0, "all off is an answer too");
            Write("[01:11:00] [INFO] [ModHost] 2/2 enabled plugins running: hot, needs-cold\n");
            Check.That(running.Poll() && running.Ids.Count == 2, "and on again");
        }
    }
}
