using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace AmeLauncher
{
    [DataContract]
    public sealed class ConciergeAssimilationDto
    {
        [DataMember(Name = "ok")]            public bool Ok { get; set; }
        [DataMember(Name = "message")]       public string Message { get; set; } = "";
        [DataMember(Name = "importedItems")] public List<string> ImportedItems { get; set; } = new List<string>();
        [DataMember(Name = "legacyUntouched")] public List<string> LegacyUntouched { get; set; } = new List<string>();
    }

    [DataContract]
    public sealed class ConciergeCheckItemDto
    {
        [DataMember(Name = "id")]     public string Id { get; set; } = "";
        [DataMember(Name = "status")] public string Status { get; set; } = "ok"; // ok | warn | fail
        [DataMember(Name = "title")]  public string Title { get; set; } = "";
        [DataMember(Name = "detail")] public string Detail { get; set; } = "";
    }

    [DataContract]
    public sealed class ConciergePreflightDto
    {
        [DataMember(Name = "ready")]       public bool Ready { get; set; }
        [DataMember(Name = "serverRttMs")] public int ServerRttMs { get; set; } = -1;
        [DataMember(Name = "aimeRttMs")]   public int AimeRttMs { get; set; } = -1;
        [DataMember(Name = "checks")]      public List<ConciergeCheckItemDto> Checks { get; set; } = new List<ConciergeCheckItemDto>();
    }

    [DataContract]
    public sealed class ConciergeDepartureDto
    {
        internal PlaybackReport Playback { get; set; }
        [DataMember(Name = "exitCode")]        public uint ExitCode { get; set; }
        [DataMember(Name = "durationSec")]     public int DurationSec { get; set; }
        [DataMember(Name = "displayRestored")] public bool DisplayRestored { get; set; }
        [DataMember(Name = "displaySummary")]  public string DisplaySummary { get; set; } = "";
        [DataMember(Name = "saveFileCount")]   public int SaveFileCount { get; set; }
        [DataMember(Name = "latestSaveUtc")]   public string LatestSaveUtc { get; set; } = "";
        [DataMember(Name = "orphansFound")]    public int OrphansFound { get; set; }
        [DataMember(Name = "networkSummary")]  public string NetworkSummary { get; set; } = "";
        [DataMember(Name = "summary")]         public string Summary { get; set; } = "";
    }

    /// <summary>
    /// Out-of-process Concierge Service Shell.
    /// Keeps ame_kernel.dll 100% ice-cold while delivering frictionless Legacy Assimilation,
    /// Pre-Flight Diagnostics (network RTT, display/audio ergonomics, kernel ABI), and Post-Flight Departure Receipts.
    /// NEVER writes a single byte into the SDEZ cartridge directory.
    /// </summary>
    public static class ConciergeService
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr hMod, string proc);

        /// <summary>
        /// Strictly read-only migration from legacy segatools.ini / DEVICE\aime.txt / sinmod.cfg / AquaMai.toml
        /// into unified ame.json without modifying a single byte inside the SDEZ cartridge.
        /// </summary>
        public static ConciergeAssimilationDto AssimilateLegacy(string inputPath, AmeConfig cfg)
        {
            var res = new ConciergeAssimilationDto();
            string pkgDir = TopologyProbe.ResolvePackageDir(inputPath);
            if (pkgDir == null)
            {
                res.Ok = false;
                res.Message = "Seat a valid SDEZ cartridge first before importing legacy settings.";
                return res;
            }

            // 1) Read-only scan of segatools.ini (check Package\ and parent dir)
            string[] iniCandidates =
            {
                Path.Combine(pkgDir, "segatools.ini"),
                Path.Combine(Directory.GetParent(pkgDir)?.FullName ?? pkgDir, "segatools.ini")
            };
            string segatoolsPath = iniCandidates.FirstOrDefault(File.Exists);
            if (segatoolsPath != null)
            {
                string section = "";
                foreach (string raw in File.ReadAllLines(segatoolsPath))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        section = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant();
                        continue;
                    }
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string val = line.Substring(eq + 1).Trim();
                    int comment = val.IndexOf(';');
                    if (comment >= 0) val = val.Substring(0, comment).Trim();
                    if (string.IsNullOrEmpty(val)) continue;

                    if (section == "dns" && key == "default")
                    {
                        cfg.Network.Server = val;
                        res.ImportedItems.Add($"Server -> {val} (segatools.ini)");
                    }
                    else if (section == "keychip" && key == "id")
                    {
                        cfg.Network.Keychip = val;
                        res.ImportedItems.Add($"Keychip -> {val} (segatools.ini)");
                    }
                    else if (section == "keychip" && key == "subnet")
                    {
                        cfg.Network.Subnet = val;
                        res.ImportedItems.Add($"Subnet -> {val} (segatools.ini)");
                    }
                    else if (section == "aime" && (key == "server" || key == "aimedb"))
                    {
                        cfg.Network.AimeDb = val;
                        res.ImportedItems.Add($"AimeDB -> {val} (segatools.ini)");
                    }
                }
            }

            // 2) Read-only scan of DEVICE\aime.txt (20-digit access code)
            string[] aimeCandidates =
            {
                Path.Combine(pkgDir, "DEVICE", "aime.txt"),
                Path.Combine(Directory.GetParent(pkgDir)?.FullName ?? pkgDir, "DEVICE", "aime.txt")
            };
            string aimeTxt = aimeCandidates.FirstOrDefault(File.Exists);
            if (aimeTxt != null)
            {
                string digits = new string(File.ReadAllText(aimeTxt).Where(char.IsDigit).ToArray());
                if (digits.Length == 20)
                {
                    var existing = cfg.Aime.Cards.FirstOrDefault(c => c.AccessCode == digits);
                    if (existing == null)
                    {
                        string cardName = cfg.Aime.Cards.Count == 0 ? "Main" : "Legacy Imported";
                        cfg.Aime.Cards.Add(new AmeCard { Name = cardName, AccessCode = digits });
                        cfg.Aime.ActiveCard = cardName;
                    }
                    else
                    {
                        cfg.Aime.ActiveCard = existing.Name;
                    }
                    res.ImportedItems.Add($"Aime Card -> ****{digits.Substring(16)} (DEVICE\\aime.txt)");
                }
            }

            // 3) Read-only scan of sinmod.cfg or AquaMai.toml for timing offset
            string sinmodCfg = Path.Combine(pkgDir, "sinmod.cfg");
            if (File.Exists(sinmodCfg))
            {
                foreach (string raw in File.ReadAllLines(sinmodCfg))
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    if ((key.Equals("AdjustOffset", StringComparison.OrdinalIgnoreCase) ||
                         key.Equals("TimingOffset", StringComparison.OrdinalIgnoreCase)) &&
                        float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float off))
                    {
                        cfg.Timing.AdjustOffsetFrames = off;
                        cfg.Timing.JudgeOffsetFrames = off;
                        res.ImportedItems.Add($"Timing Offset -> {off:0.00}f (sinmod.cfg)");
                        break;
                    }
                }
            }
            else
            {
                string aquaToml = Path.Combine(pkgDir, "AquaMai.toml");
                if (File.Exists(aquaToml))
                {
                    string text = File.ReadAllText(aquaToml);
                    var m = Regex.Match(text, @"(?im)^\s*(?:adjustOffset|judgeOffset)\s*=\s*(-?\d+(?:\.\d+)?)");
                    if (m.Success && float.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float off))
                    {
                        cfg.Timing.AdjustOffsetFrames = off;
                        cfg.Timing.JudgeOffsetFrames = off;
                        res.ImportedItems.Add($"Timing Offset -> {off:0.00}f (AquaMai.toml)");
                    }
                }
            }

            // 4) Inventory legacy clutter (untouched — AME-ZERO bypasses all of it without mutating SDEZ)
            var cart = TopologyProbe.InspectCartridge(pkgDir);
            if (cart.LegacyItems != null && cart.LegacyItems.Count > 0)
                res.LegacyUntouched.AddRange(cart.LegacyItems);

            res.Ok = res.ImportedItems.Count > 0;
            res.Message = res.Ok
                ? $"Imported {res.ImportedItems.Count} legacy setting(s) into ame.json (0 bytes modified in SDEZ)."
                : "No legacy segatools.ini / DEVICE\\aime.txt / sinmod.cfg values found to import.";
            return res;
        }

        /// <summary>
        /// Fast, non-blocking pre-flight health probe: Cartridge, Kernel Exports, Network TCP RTT, Audio & Display.
        /// </summary>
        public static async Task<ConciergePreflightDto> RunPreflightAsync(AmeConfig cfg, TopologySnapshotDto topo)
        {
            var dto = new ConciergePreflightDto { Ready = true };

            // 1) Cartridge check
            var cart = TopologyProbe.InspectCartridge(cfg.CartridgePath);
            if (!cart.Valid)
            {
                dto.Ready = false;
                dto.Checks.Add(new ConciergeCheckItemDto { Id = "cartridge", Status = "fail", Title = "SDEZ Cartridge", Detail = cart.Error });
            }
            else
            {
                string note = cart.HasLegacyClutter
                    ? $"{cart.DisplayName} ({cart.OptionPackCount} packs · {cart.LegacyItems.Count} legacy files bypassed cleanly)"
                    : $"{cart.DisplayName} ({cart.OptionPackCount} packs · 100% pure stock)";
                dto.Checks.Add(new ConciergeCheckItemDto { Id = "cartridge", Status = "ok", Title = "SDEZ Cartridge", Detail = note });
            }

            // 2) Kernel ABI check (ame_kernel.dll core exports)
            string kernelDll = Path.Combine(LauncherPaths.RuntimeDir, "ame_kernel.dll");
            bool kernelOk = false;
            if (File.Exists(kernelDll))
            {
                IntPtr h = LoadLibraryW(kernelDll);
                if (h != IntPtr.Zero)
                {
                    kernelOk = GetProcAddress(h, "Core_execute") != IntPtr.Zero
                            && GetProcAddress(h, "GetHttpEncryptHeader") != IntPtr.Zero
                            && GetProcAddress(h, "AmePulseReadEx") != IntPtr.Zero
                            && GetProcAddress(h, "AmePulseWriteLedMasked") != IntPtr.Zero
                            && GetProcAddress(h, "AmePulseStop") != IntPtr.Zero;
                }
            }
            if (!kernelOk) dto.Ready = false;
            dto.Checks.Add(new ConciergeCheckItemDto
            {
                Id = "kernel",
                Status = kernelOk ? "ok" : "fail",
                Title = "AME-ZERO Silicon Kernel",
                Detail = kernelOk ? "ame_kernel.dll v7.0 ABI verified (ALLS + Cake + PULSE)." : "ame_kernel.dll missing or outdated."
            });

            // 3) Parallel non-blocking TCP reachability probe (Server + AimeDB)
            bool offlineMode=await ProbeServicesAsync(cfg.Network,dto);
            int srvPort=cfg.Network.UseHttps ? 443 : 80;

            bool netOk = dto.ServerRttMs >= 0;
            dto.Checks.Add(new ConciergeCheckItemDto
            {
                Id = "network",
                Status = offlineMode || netOk ? "ok" : "warn",
                Title = "ALL.Net & AimeDB",
                Detail = offlineMode
                    ? "Offline mode: no server contact, guest play only."
                    : netOk
                    ? $"{cfg.Network.Server}:{srvPort} ({dto.ServerRttMs}ms) · {cfg.Network.AimeDb}:22345 ({(dto.AimeRttMs >= 0 ? dto.AimeRttMs + "ms" : "unreachable: card login will fail")})"
                    : $"{cfg.Network.Server}:{srvPort} unreachable — guest play only until it answers (AME keeps retrying in the background)."
            });

            // 4) Audio ergonomics check
            bool bt = topo != null && topo.AudioIsBluetooth;
            dto.Checks.Add(new ConciergeCheckItemDto
            {
                Id = "audio",
                Status = bt ? "warn" : "ok",
                Title = "Audio Path",
                Detail = bt
                    ? $"Bluetooth endpoint detected ({topo.AudioDevice}) — high latency & WASAPI Exclusive may fallback."
                    : $"{topo?.AudioDevice ?? "Default Audio"} ({(cfg.Audio.ExclusiveWasapi ? $"WASAPI Exclusive {cfg.Audio.BufferMs}ms" : "Shared")})"
            });

            // 5) Display & orphan guard check
            int orphans = CountProcesses("Sinmai") + CountProcesses("ame_watchdog");
            if (orphans > 0)
            {
                dto.Checks.Add(new ConciergeCheckItemDto
                {
                    Id = "process",
                    Status = "warn",
                    Title = "Process Hygiene",
                    Detail = $"{orphans} existing Sinmai/watchdog process(es) active."
                });
            }
            else
            {
                dto.Checks.Add(new ConciergeCheckItemDto
                {
                    Id = "process",
                    Status = "ok",
                    Title = "Process Hygiene",
                    Detail = "Clean slate (0 lingering game/watchdog processes)."
                });
            }

            return dto;
        }

        /// <summary>
        /// Post-flight graceful departure verification after Sinmai.exe exits.
        /// Confirms monitor restoration, local backup saves intact, and zero orphaned processes.
        /// </summary>
        public static ConciergeDepartureDto BuildDepartureReceipt(AmeConfig cfg, uint exitCode, TimeSpan duration)
        {
            var dto = new ConciergeDepartureDto
            {
                ExitCode = exitCode,
                DurationSec = Math.Max(0, (int)duration.TotalSeconds)
            };

            // The guardian deliberately waits after game exit before checking the display.
            // Give it time to finish before reporting a leftover process or a stale desktop mode.
            var settling = Stopwatch.StartNew();
            while (CountProcesses("ame_watchdog") > 0 && settling.ElapsedMilliseconds < 2000)
                System.Threading.Thread.Sleep(75);
            // 1) Verify display restored to pre-launch self-heal baseline
            var freshTopo = TopologyProbe.ProbeForPlay();
            bool managedDisplay = !string.IsNullOrEmpty(cfg.Display.TargetDisplay);
            var mon = managedDisplay ? freshTopo.Monitors.FirstOrDefault(m =>
                string.Equals(m.DeviceName, cfg.Display.TargetDisplay, StringComparison.OrdinalIgnoreCase)) : null;
            if (mon != null)
            {
                bool matchesBaseline = cfg.Display.SelfHealW <= 0 ||
                      (mon.Width == cfg.Display.SelfHealW && mon.Height == cfg.Display.SelfHealH && mon.Orientation == cfg.Display.SelfHealOrient &&
                       (cfg.Display.SelfHealHz <= 0 || mon.Hz == cfg.Display.SelfHealHz));
                dto.DisplayRestored = matchesBaseline;
                dto.DisplaySummary = $"{mon.DeviceName} {mon.Width}x{mon.Height}@{mon.Hz}Hz" + (matchesBaseline ? " (healed)" : " (differs from baseline)");
            }
            else
            {
                dto.DisplayRestored = !managedDisplay;
                dto.DisplaySummary = managedDisplay ? "Selected monitor disconnected" : "No display override";
            }

            // 2) Verify saves persisted in dist\saves\
            if (Directory.Exists(LauncherPaths.SavesDir))
            {
                var bins = Directory.GetFiles(LauncherPaths.SavesDir, "*.bin")
                    .Select(p => new FileInfo(p))
                    .OrderByDescending(fi => fi.LastWriteTimeUtc)
                    .ToList();
                // only the saves this session wrote; the folder also holds every earlier session's
                DateTime sessionStartUtc = DateTime.UtcNow - duration - TimeSpan.FromSeconds(2);
                dto.SaveFileCount = bins.Count(fi => fi.LastWriteTimeUtc >= sessionStartUtc);
                if (bins.Count > 0)
                    dto.LatestSaveUtc = bins[0].LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'");
            }

            // 3) Verify zero orphaned processes
            dto.OrphansFound = CountProcesses("Sinmai") + CountProcesses("ame_watchdog");

            // 4) What the network actually did this session, from the kernel and runtime logs (moved aside before each launch)
            string[] kernelLog = ReadShared(Path.Combine(LauncherPaths.LogsDir, "ame_kernel.log"));
            string[] managedLog = ReadShared(Path.Combine(LauncherPaths.LogsDir, "ame_runtime.log"));
            dto.Playback = PlaybackReport.Build(cfg,kernelLog,managedLog,dto.DisplayRestored,exitCode);
            dto.NetworkSummary = kernelLog.Length == 0
                ? "AME never loaded (no kernel log this session)"
                : SummarizeNetwork(kernelLog, managedLog);

            string mins = duration.TotalMinutes >= 1.0 ? $"{(int)duration.TotalMinutes}m {duration.Seconds}s" : $"{duration.Seconds}s";
            string ended = exitCode == 0 ? "Exited normally"
                         : exitCode >= 0xC0000000u ? $"Crashed (0x{exitCode:X8}{(exitCode == 0xC0000005u ? " access violation" : "")})"
                         : $"Exited (code {exitCode})";
            dto.Summary = $"{ended} after {mins} · {dto.NetworkSummary} · {dto.DisplaySummary} · {dto.SaveFileCount} save(s) written · {dto.OrphansFound} orphan(s).";
            return dto;
        }

        private static string[] ReadShared(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                    return sr.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            }
            catch { return new string[0]; }
        }

        // One line from the [ALLS] (kernel) and [Net] (runtime) log lines: did ALL.Net auth work, could a card log in,
        // did any game-server request fail. Never quotes addresses, cards or keychips.
        internal static string SummarizeNetwork(string[] kernelLog, string[] runtimeLog)
        {
            if (kernelLog.Any(l => l.Contains("[ALLS] network.mode=offline"))) return "Network: offline mode (guest only)";

            string auth;
            string ok = kernelLog.LastOrDefault(l => l.Contains("[ALLS] PowerOn OK"));
            string failed = kernelLog.LastOrDefault(l => l.Contains("[ALLS] PowerOn FAILED"));
            if (ok != null)
            {
                var m = Regex.Match(ok, @"attempt (\d+)");
                auth = m.Success && m.Groups[1].Value != "1" ? $"ALL.Net OK after {m.Groups[1].Value} tries" : "ALL.Net OK";
            }
            else if (failed != null)
            {
                var m = Regex.Match(failed, @"\): ([^,]+)");
                auth = "ALL.Net FAILED" + (m.Success ? $" ({m.Groups[1].Value})" : "");
            }
            else auth = "ALL.Net not reached";

            string login = runtimeLog.LastOrDefault(l => l.Contains("[Net] login screen"));
            string cards = login == null ? "login screen not reached"
                         : login.Contains("card login available") ? "card login available"
                         : "card login unavailable (guest only)";

            int netErrors = runtimeLog.Count(l => l.Contains("[WARN]") && l.Contains("[Net]"));
            int aimeFails = kernelLog.Count(l => l.Contains("[ALLS] AimeDB") && l.Contains("FAILED"));
            string trouble = (netErrors > 0 ? $" · {netErrors} game-server request(s) failed" : "")
                           + (aimeFails > 0 ? $" · {aimeFails} AimeDB lookup(s) failed" : "");
            return $"Network: {auth} · {cards}{trouble}";
        }

        // A guest-only launch never resolves or opens either configured endpoint.
        private static async Task<bool> ProbeServicesAsync(AmeNetwork network, ConciergePreflightDto dto)
        {
            if (string.Equals(network.Mode,"offline",StringComparison.OrdinalIgnoreCase)) return true;
            var server=ProbeTcpRttAsync(network.Server,network.UseHttps ? 443 : 80,1500);
            var cards=ProbeTcpRttAsync(network.AimeDb,22345,1500);
            await Task.WhenAll(server,cards).ConfigureAwait(false);
            dto.ServerRttMs=server.Result;
            dto.AimeRttMs=cards.Result;
            return false;
        }

        private static async Task<int> ProbeTcpRttAsync(string host, int port, int timeoutMs)
        {
            if (string.IsNullOrWhiteSpace(host)) return -1;
            // Strip optional scheme or path
            string cleanHost = host.Trim();
            if (cleanHost.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) cleanHost = cleanHost.Substring(7);
            else if (cleanHost.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) cleanHost = cleanHost.Substring(8);
            int slash = cleanHost.IndexOf('/');
            if (slash >= 0) cleanHost = cleanHost.Substring(0, slash);
            int colon = cleanHost.IndexOf(':');
            if (colon > 0 && int.TryParse(cleanHost.Substring(colon + 1), out int explicitPort))
            {
                port = explicitPort;
                cleanHost = cleanHost.Substring(0, colon);
            }
            if (string.IsNullOrWhiteSpace(cleanHost)) return -1;

            var sw = Stopwatch.StartNew();
            try
            {
                using (var client = new TcpClient())
                {
                    var connectTask = client.ConnectAsync(cleanHost, port);
                    var done = await Task.WhenAny(connectTask, Task.Delay(timeoutMs));
                    if (done != connectTask) return -1;
                    await connectTask;
                    sw.Stop();
                    return (int)sw.ElapsedMilliseconds;
                }
            }
            catch
            {
                return -1;
            }
        }

        private static int CountProcesses(string name)
        {
            try
            {
                var processes = Process.GetProcessesByName(name);
                foreach (var p in processes) p.Dispose();
                return processes.Length;
            }
            catch { return 0; }
        }
    }
}
