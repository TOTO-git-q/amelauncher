using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Ame.Packages;

namespace AmeLauncher
{
    internal static class LauncherSystemTools
    {
        internal static string GenerateRandomCard()
        {
            byte[] buf = new byte[20];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(buf);
            var sb = new StringBuilder(20);
            // Leading digit 1 or 2 (standard Aime 20-digit range; avoids '3' Amusement IC prefix)
            sb.Append((buf[0] % 2) == 0 ? '1' : '2');
            for (int i = 1; i < 20; i++) sb.Append((char)('0' + (buf[i] % 10)));
            return sb.ToString();
        }

        internal static bool IsValidCard(string code) =>
            !string.IsNullOrWhiteSpace(code) && Regex.IsMatch(code.Trim(), @"^\d{20}$");

        // The kernel keeps 31 characters.
        internal static bool IsValidKeychip(string key) =>
            !string.IsNullOrWhiteSpace(key) && Regex.IsMatch(key.Trim(), @"^[A-Za-z0-9-]{8,31}$");

        internal sealed class UsbSuspendInfo
        {
            public int ac { get; set; }
            public int dc { get; set; }
        }

        internal static UsbSuspendInfo QueryUsbSuspend()
        {
            try
            {
                var psi = new ProcessStartInfo("powercfg.exe",
                    "/q SCHEME_CURRENT 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true
                };
                using (var p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(3000);
                    var hits = Regex.Matches(output, @"0x([0-9a-fA-F]{8})");
                    if (hits.Count >= 2)
                    {
                        int ac = Convert.ToInt32(hits[hits.Count - 2].Groups[1].Value, 16);
                        int dc = Convert.ToInt32(hits[hits.Count - 1].Groups[1].Value, 16);
                        return new UsbSuspendInfo { ac = ac, dc = dc };
                    }
                }
            }
            catch { }
            return null;
        }

        internal static object DisableUsbSuspend()
        {
            try
            {
                RunSilent("powercfg.exe", "/setacvalueindex SCHEME_CURRENT 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 0");
                RunSilent("powercfg.exe", "/setdcvalueindex SCHEME_CURRENT 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 0");
                RunSilent("powercfg.exe", "/setactive SCHEME_CURRENT");
                var check = QueryUsbSuspend();
                bool ok = check != null && check.ac == 0 && check.dc == 0;
                return new { ok };
            }
            catch (Exception ex)
            {
                return new { ok = false, error = ex.Message };
            }
        }

        private static void RunSilent(string file, string args)
        {
            using (var p = Process.Start(new ProcessStartInfo(file, args) { CreateNoWindow = true, UseShellExecute = false }))
                p?.WaitForExit(3000);
        }

        internal static int KillStaleGames()
        {
            int killed = 0;
            foreach (var name in new[] { "Sinmai", "amdaemon" })
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    using (p)
                    {
                        try { p.Kill(); killed++; } catch { }
                    }
                }
            }
            return killed;
        }

        internal sealed class DriverToolDto
        {
            public string path { get; set; }
            public string name { get; set; }
            public bool running { get; set; }
        }

        internal static string DriverFolder => Path.Combine(LauncherPaths.DistRoot, "tools", "drivers", "controller");

        /// <summary>The controller maker's own program: the one the player picked, else the one unpacked here.</summary>
        internal static DriverToolDto DriverTool(AmeConfig cfg)
        {
            string path = cfg.Pulse.DriverToolPath;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) path = MainProgram(DriverFolder);
            if (path == null) return new DriverToolDto();
            var running = Processes(path).ToList();
            foreach (var p in running) p.Dispose();
            return new DriverToolDto { path = path, name = Path.GetFileName(path), running = running.Count != 0 };
        }

        /// <summary>The program nearest to the top of a folder; of several there, the largest.</summary>
        internal static string MainProgram(string folder) => !Directory.Exists(folder) ? null :
            Directory.EnumerateFiles(folder, "*.exe", SearchOption.AllDirectories).OrderBy(p => p.Count(c => c == Path.DirectorySeparatorChar))
                .ThenByDescending(p => new FileInfo(p).Length).FirstOrDefault();

        /// <summary>Running processes of exactly this file. Another program of the same name is left alone.</summary>
        internal static IEnumerable<Process> Processes(string path)
        {
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
            {
                string file = null;
                try { file = p.MainModule?.FileName; }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException) { }
                if (string.Equals(file, path, StringComparison.OrdinalIgnoreCase)) yield return p; else p.Dispose();
            }
        }

        private sealed class AgentSpec
        {
            public string Id, Name, RelPath, Format;
        }

        private static readonly AgentSpec[] McpAgents =
        {
            new AgentSpec { Id = "antigravity", Name = "Antigravity", RelPath = @".gemini\antigravity\mcp_config.json", Format = "json" },
            new AgentSpec { Id = "claude-code", Name = "Claude Code", RelPath = @".claude.json", Format = "json" },
            new AgentSpec { Id = "cursor",      Name = "Cursor",      RelPath = @".cursor\mcp.json", Format = "json" },
            new AgentSpec { Id = "gemini-cli",  Name = "Gemini CLI",  RelPath = @".gemini\settings.json", Format = "json" },
            new AgentSpec { Id = "codex",       Name = "Codex CLI",   RelPath = @".codex\config.toml", Format = "toml" },
        };

        internal static string McpCommandPath => Path.Combine(LauncherPaths.DistRoot, "AmeLauncher.exe");

        internal static object ListMcpAgents()
        {
            string exe = McpCommandPath;
            string cmdDisplay = $"\"{exe}\" --mcp";
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var list = new List<object>();
            foreach (var a in McpAgents)
            {
                string p = Path.Combine(home, a.RelPath);
                string dir = Path.GetDirectoryName(p);
                bool detected = File.Exists(p) || (dir != home && Directory.Exists(dir));
                bool registered = IsMcpRegistered(p, a.Format);
                list.Add(new { id = a.Id, name = a.Name, path = p, detected, registered });
            }
            string snippet = "{\n  \"mcpServers\": {\n    \"amelauncher\": {\n      \"command\": \"" +
                exe.Replace("\\", "\\\\") + "\",\n      \"args\": [\"--mcp\"]\n    }\n  }\n}";
            return new { ok = true, url = cmdDisplay, snippet, agents = list.ToArray() };
        }

        internal static object RegisterMcpAgent(string agentId)
        {
            var spec = McpAgents.FirstOrDefault(a => string.Equals(a.Id, agentId, StringComparison.OrdinalIgnoreCase));
            if (spec == null) return new { ok = false, error = "未知的 Agent 类型" };
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string path = Path.Combine(home, spec.RelPath);
            string exe = McpCommandPath;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (File.Exists(path))
                {
                    string bak = path + ".amelauncher-bak";
                    if (!File.Exists(bak)) File.Copy(path, bak);
                }

                if (spec.Format == "toml")
                {
                    string text = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
                    string block = $"\n[mcp_servers.amelauncher]\ncommand = \"{exe.Replace("\\", "\\\\")}\"\nargs = [\"--mcp\"]\n";
                    if (Regex.IsMatch(text, @"^\s*\[mcp_servers\.amelauncher\][\s\S]*?(?=^\s*\[|\z)", RegexOptions.Multiline))
                        text = Regex.Replace(text, @"^\s*\[mcp_servers\.amelauncher\][\s\S]*?(?=^\s*\[|\z)", block.TrimStart() + "\n", RegexOptions.Multiline);
                    else
                        text = text.TrimEnd() + "\n" + block;
                    LocalStore.Text(path, text);
                }
                else
                {
                    var root = File.Exists(path)
                        ? (AmeJson.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject ?? new JsonObject())
                        : new JsonObject();
                    var servers = root.GetOrAddObject("mcpServers");
                    var entry = new JsonObject();
                    entry.Set("command", exe);
                    entry.Set("args", new List<object> { "--mcp" });
                    servers.Set("amelauncher", entry);
                    LocalStore.Text(path, AmeJson.Write(root));
                }
                return new { ok = true, agent = spec.Name, path };
            }
            catch (Exception ex)
            {
                return new { ok = false, error = ex.Message };
            }
        }

        private static bool IsMcpRegistered(string path, string fmt)
        {
            if (!File.Exists(path)) return false;
            try
            {
                string txt = File.ReadAllText(path, Encoding.UTF8);
                if (fmt == "toml") return Regex.IsMatch(txt, @"^\s*\[mcp_servers\.amelauncher\]", RegexOptions.Multiline);
                var obj = AmeJson.Parse(txt) as JsonObject;
                if (obj != null && obj.TryGet("mcpServers", out var s) && s is JsonObject srv)
                    return srv.TryGet("amelauncher", out var am) && am != null;
                return false;
            }
            catch { return false; }
        }

        internal static string BuildPluginSdkDoc() =>
@"# Ame.Api & Ame.Api.Unity 原生插件协议

1. `plugin.json` 清单：
```json
{
  ""schemaVersion"": 2,
  ""id"": ""my-plugin"",
  ""name"": ""My Native Plugin"",
  ""version"": ""1.0.0"",
  ""apiVersion"": ""1.0"",
  ""kind"": ""plugin"",
  ""contract"": ""Ame.Api"",
  ""entryDll"": ""MyPlugin.dll"",
  ""entryType"": ""MyPlugin.Entry"",
  ""hotToggle"": true
}
```
2. 入口实现 `Ame.Api.IPlugin`（引用 `dist/runtime/Ame.Api.dll`，可选 `Ame.Api.Unity.dll`）：
   - `host is IVisitContext`：按页面/本曲/会话自动绑定并释放资源 (`OnVisit`, `OwnFor`, `CanPrepare`)
   - `host is INoteJudgements`：订阅零分配单源判定流 (`OnNoteJudged`, `OnNoteCompleted`, `OnTrackCompleted`)
   - `host is IKernelStatus`：读取内核状态、切换 Aime 卡、读 `ame.json`
   - `host is IOverlayHost`：模态焦点隔离 (`AcquireModalFocus`) 与侧键动作注册 (`RegisterAction`)";
    }
}
