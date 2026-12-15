using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using SinMod.Core.Shared;

namespace AmeLauncher
{
    internal static class LauncherSystemTools
    {
        public const string OAuthCallbackArg = "--oauth-callback";
        private const string DeerScheme = "com.bluedeer233.sinlauncher";
        private const string DeerClient = "sin-launcher";
        private static readonly object DeerGate = new object();
        private static CancellationTokenSource _deerWaiting;

        internal static bool TryForwardOAuth(string[] args)
        {
            if (args == null || args.Length < 2 || !string.Equals(args[0], OAuthCallbackArg, StringComparison.OrdinalIgnoreCase))
                return false;
            try { NativeUriCallback.Forward(DeerScheme, args[1]).GetAwaiter().GetResult(); }
            catch { }
            return true;
        }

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

        internal static bool IsValidKeychip(string key) =>
            !string.IsNullOrWhiteSpace(key) && Regex.IsMatch(key.Trim(), @"^[A-Za-z0-9-]{8,40}$");

        internal static void OpenDeerNetRegister()
        {
            try { Process.Start(new ProcessStartInfo(NativeUriCallback.Issuer + "/") { UseShellExecute = true }); }
            catch { }
        }

        internal static async Task<object> FetchDeerNetKeychipAsync(Action<string> notify)
        {
            var cancel = new CancellationTokenSource();
            lock (DeerGate)
            {
                _deerWaiting?.Cancel();
                _deerWaiting = cancel;
            }
            try
            {
                string verifier = RandomToken(), state = RandomToken();
                string code;
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                NativeUriCallback.Register(DeerScheme, "URL:AmeLauncher", exePath, OAuthCallbackArg);
                using (var callback = new NativeUriCallback(DeerScheme, state))
                {
                    var query = new Dictionary<string, string>
                    {
                        ["client_id"] = DeerClient,
                        ["response_type"] = "code",
                        ["scope"] = "keychip",
                        ["redirect_uri"] = NativeUriCallback.RedirectUri(DeerScheme),
                        ["state"] = state,
                        ["code_challenge"] = Challenge(verifier),
                        ["code_challenge_method"] = "S256"
                    };
                    using (Process.Start(new ProcessStartInfo(NativeUriCallback.Issuer + "/aqua/settings-authorize?" + FormEncode(query)) { UseShellExecute = true })) { }
                    notify?.Invoke("已在浏览器打开鹿网，请登录后点击「授权并返回应用」…");
                    code = await callback.Wait(cancel.Token).ConfigureAwait(false);
                }

                var req = (HttpWebRequest)WebRequest.Create(NativeUriCallback.Issuer + "/aqua/api/settings/keychip");
                req.Method = "POST";
                req.ContentType = "application/x-www-form-urlencoded";
                req.Timeout = req.ReadWriteTimeout = 30000;
                req.AllowAutoRedirect = false;
                byte[] body = Encoding.UTF8.GetBytes(FormEncode(new Dictionary<string, string>
                {
                    ["client_id"] = DeerClient,
                    ["code"] = code,
                    ["code_verifier"] = verifier,
                    ["redirect_uri"] = NativeUriCallback.RedirectUri(DeerScheme)
                }));
                using (var s = await req.GetRequestStreamAsync().ConfigureAwait(false))
                    await s.WriteAsync(body, 0, body.Length).ConfigureAwait(false);

                WebResponse resp;
                try { resp = await req.GetResponseAsync().ConfigureAwait(false); }
                catch (WebException we) when (we.Response != null) { resp = we.Response; }

                using (resp)
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string txt = await reader.ReadToEndAsync().ConfigureAwait(false);
                    var parsed = new JavaScriptSerializer().DeserializeObject(txt) as IDictionary<string, object>;
                    bool ok = parsed != null && parsed.TryGetValue("success", out var sv) && sv is bool b && b;
                    string keychip = parsed != null && parsed.TryGetValue("keychip", out var kv) ? kv?.ToString() : "";
                    if (!ok || string.IsNullOrWhiteSpace(keychip))
                        return new { ok = false, error = "鹿网未返回有效 Keychip，请稍后再试" };
                    return new { ok = true, keychip = keychip.Trim() };
                }
            }
            catch (OperationCanceledException)
            {
                return new { ok = false, error = "授权等待已取消或超时" };
            }
            catch (Exception ex)
            {
                return new { ok = false, error = "获取失败：" + ex.Message };
            }
            finally
            {
                lock (DeerGate) { if (_deerWaiting == cancel) _deerWaiting = null; }
                cancel.Dispose();
            }
        }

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

        internal static string DetectControllerKind(AmeConfig cfg, TopologySnapshotDto topo)
        {
            string saved = cfg?.Pulse?.ControllerKind;
            if (!string.IsNullOrWhiteSpace(saved) && !string.Equals(saved, "auto", StringComparison.OrdinalIgnoreCase))
                return saved;
            var devs = PulseHost.EnumerateDevices();
            if (devs.Any(d => string.Equals(d.BusKind, "Maimoller", StringComparison.OrdinalIgnoreCase))) return "maimoller";
            if (devs.Any(d => string.Equals(d.BusKind, "ADX", StringComparison.OrdinalIgnoreCase))) return "adx";
            return "keep";
        }

        internal sealed class VendorToolInfo
        {
            public string kind { get; set; }
            public string path { get; set; }
            public string version { get; set; }
            public bool running { get; set; }
        }

        internal static VendorToolInfo GetVendorToolStatus(AmeConfig cfg, string kind)
        {
            string path = cfg?.Pulse?.DriverToolPath;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                string toolsDir = Path.Combine(LauncherPaths.DistRoot, "tools", "drivers", kind ?? "controller");
                if (Directory.Exists(toolsDir))
                    path = Directory.EnumerateFiles(toolsDir, "*.exe", SearchOption.AllDirectories).FirstOrDefault();
            }
            bool exists = !string.IsNullOrWhiteSpace(path) && File.Exists(path);
            bool running = false;
            if (exists)
            {
                string procName = Path.GetFileNameWithoutExtension(path);
                var procs = Process.GetProcessesByName(procName);
                running = procs.Length > 0;
                foreach (var p in procs) p.Dispose();
            }
            return new VendorToolInfo
            {
                kind = kind,
                path = exists ? path : null,
                version = exists ? Path.GetFileName(path) : null,
                running = running
            };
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
                bool detected = File.Exists(p) || (!string.IsNullOrEmpty(dir) && Directory.Exists(dir));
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
                    File.WriteAllText(path, text, new UTF8Encoding(false));
                }
                else
                {
                    var root = File.Exists(path)
                        ? (Ame.Packages.AmeJson.Parse(File.ReadAllText(path, Encoding.UTF8)) as Ame.Packages.JsonObject ?? new Ame.Packages.JsonObject())
                        : new Ame.Packages.JsonObject();
                    var servers = root.GetOrAddObject("mcpServers");
                    var entry = new Ame.Packages.JsonObject();
                    entry.Set("command", exe);
                    entry.Set("args", new List<object> { "--mcp" });
                    servers.Set("amelauncher", entry);
                    File.WriteAllText(path, Ame.Packages.AmeJson.Write(root), new UTF8Encoding(false));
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
                var obj = Ame.Packages.AmeJson.Parse(txt) as Ame.Packages.JsonObject;
                if (obj != null && obj.TryGet("mcpServers", out var s) && s is Ame.Packages.JsonObject srv)
                    return srv.TryGet("amelauncher", out var am) && am != null;
                return false;
            }
            catch { return false; }
        }

        internal static string BuildPluginSdkDoc() =>
@"# Ame.Api & Ame.Api.Unity 原生插件协议 (AME-ZERO P8)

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
   - `host is IKernelStatus`：读取 2ns 内核遥测、Aime 卡包切换及 `ame.json` 热补丁
   - `host is IOverlayHost`：模态焦点隔离 (`AcquireModalFocus`) 与侧键动作注册 (`RegisterAction`)";

        private static string FormEncode(Dictionary<string, string> values) =>
            string.Join("&", values.Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value)));

        private static string RandomToken()
        {
            byte[] b = new byte[32];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return Base64Url(b);
        }

        private static string Challenge(string v)
        {
            using (var sha = SHA256.Create()) return Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(v)));
        }

        private static string Base64Url(byte[] b) =>
            Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
