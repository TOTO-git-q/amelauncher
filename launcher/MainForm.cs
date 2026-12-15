using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace AmeLauncher
{
    public sealed partial class MainForm : Form
    {
        private readonly WebView2 web = new WebView2 { Dock = DockStyle.Fill, AllowExternalDrop = true };
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
        private readonly Timer pulseTimer = new Timer { Interval = 16 };
        private AmeConfig cfg;
        private TopologySnapshotDto topology;
        private CartridgeInfoDto cart;
        private MusicLibrary library;
        private object[] cachedChartDtos = Array.Empty<object>();
        private object[] cachedPackDtos = Array.Empty<object>();
        private Process game;
        private bool launching, importing, scanning;
        private string busyLabel;
        private int? busyPct;
        private string stageText = "运行中";
        private int generation, displayRevision;
        private string controller = "";
        private bool netReachable = true;
        private string[] playback = PlaybackReport.Load();

        // First-time setup wizard transient state
        private string pendingSetupSource;
        private string pendingSetupKind;
        private bool setupNeedAccount;
        private bool setupDismissed;

        // Live controller test tracking
        private ulong lastPulseTouch = ulong.MaxValue;
        private uint lastPulseBtn = uint.MaxValue;

        // JINE actionable toast callbacks
        private readonly Dictionary<string, Action<int>> jineCallbacks = new Dictionary<string, Action<int>>();

        private const string Home = "https://ame.deck/index.html";

        public MainForm()
        {
            SetupFrame();
            Controls.Add(web);
            cfg = ConfigStore.LoadChecked(LauncherPaths.ConfigPath);
            cart = TopologyProbe.InspectCartridge(cfg.CartridgePath);
            pulseTimer.Tick += (_, __) => PollLiveController();

            Load += async (_, __) => await Initialize();
            FormClosing += (_, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing && (importing || (launching && game == null)))
                {
                    e.Cancel = true;
                    PushJine(importing ? "正在导入曲谱或插件，请稍候再关闭。" : "正在拉起游戏，请稍候。");
                    return;
                }
                pulseTimer.Stop();
                pulseTimer.Dispose();
                StoreFrame();
                if (game == null) PulseHost.ReleaseHardwareForGame();
            };
        }

        private async Task Initialize()
        {
            try
            {
                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(LauncherPaths.LogsDir, "webview2"));
                await web.EnsureCoreWebView2Async(env);
                var view = web.CoreWebView2;
                view.Settings.AreDefaultContextMenusEnabled = false;
                view.Settings.IsZoomControlEnabled = false;
                view.Settings.IsPinchZoomEnabled = false;
                view.Settings.IsStatusBarEnabled = false;
                view.Settings.AreDevToolsEnabled = false;
                view.Settings.IsNonClientRegionSupportEnabled = true;
                view.SetVirtualHostNameToFolderMapping("ame.deck", Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui"),
                    CoreWebView2HostResourceAccessKind.DenyCors);
                view.NavigationStarting += (_, e) => e.Cancel = e.Uri != Home;
                view.NewWindowRequested += (_, e) => e.Handled = true;
                view.WebMessageReceived += OnWebMessage;
                view.Navigate(Home);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开启动器，请检查 WebView2 和安装目录。\n" + ex.Message, "AmeLauncher");
                Close();
            }
        }

        private void Reply(int id, bool ok, object value = null, string error = null)
        {
            if (IsDisposed || Disposing || web.CoreWebView2 == null) return;
            Action send = () =>
            {
                if (!IsDisposed && !Disposing && web.CoreWebView2 != null)
                    web.CoreWebView2.PostWebMessageAsJson(json.Serialize(new { id, ok, value, error }));
            };
            if (InvokeRequired) BeginInvoke(send); else send();
        }

        private void Push(string ch, object value)
        {
            if (IsDisposed || Disposing || web.CoreWebView2 == null) return;
            Action send = () =>
            {
                if (!IsDisposed && !Disposing && web.CoreWebView2 != null)
                    web.CoreWebView2.PostWebMessageAsJson(json.Serialize(new { ch, value }));
            };
            if (InvokeRequired) BeginInvoke(send); else send();
        }

        private void PushState() => Push("state", BuildState());

        private void SetBusy(string label, int? pct = null)
        {
            busyLabel = label;
            busyPct = pct;
            Push("busy", string.IsNullOrEmpty(label) ? null : (object)new { label, pct });
        }

        private void PushJine(string text, params (string Label, string Act, string Arg, Action Run)[] actions)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            string id = "j-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            if (actions != null && actions.Length > 0)
            {
                jineCallbacks[id] = idx =>
                {
                    if (idx >= 0 && idx < actions.Length) actions[idx].Run?.Invoke();
                };
            }
            Push("jine", new
            {
                id,
                text,
                actions = (actions ?? Array.Empty<(string, string, string, Action)>())
                    .Select(a => new { label = a.Label, act = a.Act ?? "run", arg = a.Arg })
                    .ToArray()
            });
        }

        private void Save(Action<AmeConfig> change, bool push = true)
        {
            var next = ConfigStore.FromJson(ConfigStore.ToJson(cfg));
            change(next);
            ConfigStore.Save(LauncherPaths.ConfigPath, next);
            cfg = next;
            if (push) PushState();
        }

        private bool ReloadConfig()
        {
            try
            {
                cfg = ConfigStore.LoadChecked(LauncherPaths.ConfigPath);
                var next = TopologyProbe.InspectCartridge(cfg.CartridgePath);
                if (!string.Equals(next.PackagePath, cart.PackagePath, StringComparison.OrdinalIgnoreCase) || next.Valid != cart.Valid)
                {
                    cart = next;
                    library = null;
                    cachedChartDtos = Array.Empty<object>();
                    cachedPackDtos = Array.Empty<object>();
                    PlayerCareer.Invalidate();
                }
                return true;
            }
            catch
            {
                PushJine("暂时无法读取设置文件 ame.json，已保留原文件。");
                return false;
            }
        }

        private async void DisplayChanged()
        {
            if (launching || topology == null || IsDisposed || Disposing) return;
            int revision = ++displayRevision;
            await Task.Delay(500);
            if (revision != displayRevision || launching || IsDisposed || Disposing || !IsHandleCreated) return;
            try { topology = TopologyProbe.Probe(); PushState(); }
            catch { }
        }

        private object BuildChecks()
        {
            bool offline = string.Equals(cfg.Network.Mode, "offline", StringComparison.OrdinalIgnoreCase);
            bool hasPad = !string.IsNullOrEmpty(controller);
            bool hasSerialTouch = !string.IsNullOrWhiteSpace(cfg.Pulse?.SerialTouchPort);
            bool touchOk = hasPad || cfg.Pulse?.PolarTouch == true || hasSerialTouch;
            bool audioBt = topology?.AudioIsBluetooth == true;
            string audioName = topology?.AudioDevice ?? "默认音频输出";
            int audioRate = topology?.Output?.sampleRate ?? 48000;
            bool staleSinmai = game == null && Process.GetProcessesByName("Sinmai").Select(p => { p.Dispose(); return true; }).Any();

            return new
            {
                controller = hasPad ? "ok" : "none",
                controllerName = controller,
                touch = touchOk ? "ok" : "none",
                touchPort = cfg.Pulse?.SerialTouchPort ?? "",
                network = offline ? "ok" : (netReachable ? "ok" : "bad"),
                offlineMode = offline,
                server = cfg.Network.Server,
                audio = string.IsNullOrEmpty(audioName) ? "none" : "ok",
                audioName,
                audioSampleRate = audioRate,
                audioBluetooth = audioBt,
                port19874Busy = staleSinmai
            };
        }

        private object BuildProfilesDto()
        {
            var items = new List<object>();
            var custom = cfg.Network.Profiles ?? new List<AmeChannelProfile>();
            string primaryServer = string.IsNullOrWhiteSpace(cfg.Network.Server) ? "play.mumur.net" : cfg.Network.Server;

            bool hasCustomMatchingCurrent = custom.Any(p =>
                string.Equals(p.Mode, cfg.Network.Mode, StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(p.Mode, "offline", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(p.Server, primaryServer, StringComparison.OrdinalIgnoreCase)));

            items.Add(new
            {
                id = "online",
                name = $"联网 · {primaryServer}",
                mode = "online",
                server = primaryServer
            });
            items.Add(new
            {
                id = "offline",
                name = "离线 · 本地游客",
                mode = "offline",
                server = primaryServer
            });

            foreach (var p in custom)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.Id)) continue;
                items.Add(new
                {
                    id = p.Id,
                    name = string.IsNullOrWhiteSpace(p.Name) ? p.Server : $"{p.Name} · {p.Server}",
                    mode = string.IsNullOrWhiteSpace(p.Mode) ? "online" : p.Mode,
                    server = p.Server ?? ""
                });
            }

            string activeId = string.Equals(cfg.Network.Mode, "offline", StringComparison.OrdinalIgnoreCase)
                ? "offline"
                : (!string.IsNullOrWhiteSpace(cfg.Network.ActiveProfile) &&
                   custom.Any(p => string.Equals(p.Id, cfg.Network.ActiveProfile, StringComparison.OrdinalIgnoreCase))
                    ? cfg.Network.ActiveProfile
                    : "online");

            int cachedUsers = 0;
            if (!string.IsNullOrWhiteSpace(cart.PackagePath))
            {
                string usersDir = Path.Combine(cart.PackagePath, "LocalAssets", "OfflineCache", "users");
                if (Directory.Exists(usersDir))
                {
                    try { cachedUsers = Directory.GetDirectories(usersDir).Length; } catch { }
                }
            }

            return new { activeId, cachedOfflineUsers = cachedUsers, items = items.ToArray() };
        }

        private object BuildExoskeletonDto()
        {
            bool enabled = cfg.Display.ExoskeletonV6;
            var mon = TopologyProbe.Pick(cfg.Display, topology);
            bool singularity = enabled && cfg.Display.Singularity && (mon == null || mon.IsPortrait);
            bool btSafe = topology?.AudioIsBluetooth == true ||
                          string.Equals(cfg.Audio.Mode, "off", StringComparison.OrdinalIgnoreCase) ||
                          !cfg.Audio.ExclusiveWasapi;
            string kernelSha = "";
            try
            {
                string kp = Path.Combine(LauncherPaths.RuntimeDir, "ame_kernel.dll");
                if (File.Exists(kp))
                {
                    using (var sha = SHA256.Create())
                        kernelSha = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(kp)), 0, 6).Replace("-", "").ToLowerInvariant();
                }
            }
            catch { }

            string summary = mon != null
                ? $"屏幕 {mon.Index} ({mon.Width}×{mon.Height}@{mon.Hz}Hz) · {(singularity ? "Singularity 竖屏直扫" : "DirectFlip")} · {(btSafe ? "共享音频" : $"{cfg.Audio.BufferMs}ms 独占 DMA")}"
                : "自动匹配最佳显示器";

            return new
            {
                enabled,
                version = "P8",
                sha256 = kernelSha,
                singularity,
                audioMode = btSafe ? "off" : "exclusive",
                audioBufferMs = cfg.Audio.BufferMs > 0 ? cfg.Audio.BufferMs : 4,
                summary
            };
        }

        private object BuildState()
        {
            var catalog = ModVault.Catalog(cfg);
            var displays = (topology?.Monitors ?? new List<MonitorInfoDto>())
                .Select(m => new { n = m.Index, w = m.Width, h = m.Height, hz = m.Hz, primary = m.Primary, deviceName = m.DeviceName })
                .ToArray();

            string monSetting = "auto";
            if (!string.IsNullOrWhiteSpace(cfg.Display.TargetDisplay) && topology?.Monitors != null)
            {
                var exact = topology.Monitors.FirstOrDefault(m =>
                    string.Equals(m.DeviceName, cfg.Display.TargetDisplay, StringComparison.OrdinalIgnoreCase));
                if (exact != null) monSetting = exact.Index.ToString();
            }
            else if (cfg.Display.MonitorIndex > 0)
            {
                monSetting = cfg.Display.MonitorIndex.ToString();
            }

            string winMode = string.Equals(cfg.Display.Pacer, "native", StringComparison.OrdinalIgnoreCase) ? "keep"
                : (!cfg.Display.Singularity && string.Equals(cfg.Display.Pacer, "waitable", StringComparison.OrdinalIgnoreCase)) ? "window"
                : "fill";

            bool setupDone = setupDismissed || cart.Valid;
            object pendingObj = pendingSetupSource == null ? null : new { source = pendingSetupSource, kind = pendingSetupKind ?? "dir" };

            var plugins = catalog.All.Select(m => new
            {
                id = m.Id,
                name = m.Spec.Name ?? m.Id,
                version = $"v{m.Spec.Version ?? "1.0.0"} · {(m.Spec.Native ? "原生 Ame.Api" : "兼容层")}" +
                          (string.IsNullOrEmpty(m.Problem) ? "" : $" · {m.Problem}"),
                enabled = m.Enabled,
                canToggle = m.Spec.CanToggle
            }).ToArray();

            return new
            {
                version = "P8",
                setupDone,
                pending = pendingObj,
                needAccount = setupNeedAccount,
                busy = string.IsNullOrEmpty(busyLabel) ? null : (object)new { label = busyLabel, pct = busyPct },
                running = game != null || launching,
                stage = stageText,
                game = cart.Valid ? new
                {
                    version = "SDEZ 1.70",
                    root = cart.PackagePath,
                    optionPacks = cart.OptionPackCount
                } : null,
                player = cart.Valid ? PlayerCareer.Read(cart.PackagePath, cfg) : null,
                profiles = BuildProfilesDto(),
                checks = BuildChecks(),
                charts = cachedChartDtos,
                packs = cachedPackDtos,
                plugins,
                mods = Array.Empty<object>(),
                displays,
                settings = new
                {
                    monitor = monSetting,
                    window = winMode,
                    boost = cfg.Display.RtBoost != false,
                    exoskeleton = cfg.Display.ExoskeletonV6
                },
                exoskeleton = BuildExoskeletonDto(),
                mcp = new
                {
                    running = true,
                    url = $"\"{LauncherSystemTools.McpCommandPath}\" --mcp"
                }
            };
        }

        private object BuildPureSettingsDto()
        {
            string curCode = PlayerCareer.ResolveActiveAccessCode(cart.PackagePath, cfg) ?? "";
            var cards = (cfg.Aime?.Cards ?? new List<AmeCard>())
                .Where(c => c != null && !string.IsNullOrWhiteSpace(c.AccessCode))
                .Select(c => new
                {
                    name = string.IsNullOrWhiteSpace(c.Name) ? ("Card " + c.AccessCode.Substring(Math.Max(0, c.AccessCode.Length - 4))) : c.Name,
                    code = c.AccessCode.Trim()
                })
                .ToArray();

            return new
            {
                available = true,
                unlockAll = cfg.Gameplay.UnlockAll,
                inifTicket = cfg.Gameplay.InifTicket,
                infiniteFreedom = cfg.Gameplay.InfiniteFreedomTime,
                showDecimal = cfg.Gameplay.LevelDecimal,
                timingDisplay = cfg.Visuals.TimingBar,
                centerReticle = cfg.Visuals.CenterReticle,
                statusHudStart = cfg.Visuals.StatusStrip,
                disableMask = cfg.Visuals.DisableMask,
                touchOffsetMs = cfg.Timing.TouchOffsetMs,
                currentCard = curCode,
                aimeCards = cards
            };
        }

        private object BuildAccountDto()
        {
            string code = PlayerCareer.ResolveActiveAccessCode(cart.PackagePath, cfg) ?? "";
            string key = cfg.Network?.Keychip ?? "";
            return new
            {
                server = cfg.Network?.Server ?? "play.mumur.net",
                keychip = key,
                keychipValid = LauncherSystemTools.IsValidKeychip(key),
                card = code,
                cardValid = LauncherSystemTools.IsValidCard(code),
                oldCard = ""
            };
        }

        private object BuildControllerDto()
        {
            string kind = LauncherSystemTools.DetectControllerKind(cfg, topology);
            var zones = cfg.Pulse.ZoneSensitivity ?? new Dictionary<string, int>();
            var fnActions = new[]
            {
                new { id = "none", label = "原生直通（不拦截）" },
                new { id = "pet.toggle", label = "桌宠显示开关 (maimai-pet)" },
            };
            string fn1 = string.IsNullOrWhiteSpace(cfg.Pulse.Fn1Action) ? "none" : cfg.Pulse.Fn1Action;
            string fn2 = string.IsNullOrWhiteSpace(cfg.Pulse.Fn2Action) ? "none" : cfg.Pulse.Fn2Action;
            string fn3 = string.IsNullOrWhiteSpace(cfg.Pulse.Fn3Action) ? "none" : cfg.Pulse.Fn3Action;

            return new
            {
                kind,
                singlePlayer = cfg.Display.SinglePlayer,
                sensitivity = zones.Values.Any(v => v != 0) ? (object)"custom" : cfg.Pulse.TouchSensitivity,
                sensZones = new Dictionary<string, int>
                {
                    ["A"] = zones.TryGetValue("A", out int a) ? a : 0,
                    ["B"] = zones.TryGetValue("B", out int b) ? b : 0,
                    ["C"] = zones.TryGetValue("C", out int c) ? c : 0,
                    ["D"] = zones.TryGetValue("D", out int d) ? d : 0,
                    ["E"] = zones.TryGetValue("E", out int e) ? e : 0,
                },
                judgeA = cfg.Timing.AdjustOffsetFrames,
                judgeB = cfg.Timing.JudgeOffsetFrames,
                ledOn = cfg.Pulse.LedSync,
                fnActions,
                fnKeys = new[] { "system.select", fn1, fn2, fn3 }
            };
        }

        private void PollLiveController()
        {
            if (launching && game == null) return;
            var sample = PulseHost.SampleLive(false);
            ulong touch = ((ulong)sample.TouchHi << 32) | sample.TouchLo;
            uint btn = sample.BtnMask;
            if (touch == lastPulseTouch && btn == lastPulseBtn) return;
            lastPulseTouch = touch;
            lastPulseBtn = btn;

            var buttons = new List<int>(8);
            for (int i = 0; i < 8; i++)
                if ((btn & (1u << i)) != 0) buttons.Add(i + 1);

            var zones = new List<int>(16);
            for (int i = 0; i < 34; i++)
                if ((touch & (1UL << i)) != 0) zones.Add(i);

            var sys = new List<string>(4);
            if ((btn & (1u << 8)) != 0) sys.Add("select");
            if ((btn & (1u << 9)) != 0) sys.Add("test");
            if ((btn & (1u << 10)) != 0) sys.Add("service");
            if ((btn & (1u << 11)) != 0) sys.Add("coin");
            if ((btn & (1u << 12)) != 0) sys.Add("card");

            Push("hid", new { ev = "state", buttons = buttons.ToArray(), zones = zones.ToArray(), sys = sys.ToArray() });
        }

        private async void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (e.Source != Home) return;
            int rpcId = 0;
            try
            {
                var msg = json.Deserialize<Dictionary<string, object>>(e.WebMessageAsJson);
                if (msg == null) return;
                rpcId = msg.TryGetValue("id", out var idObj) && idObj != null ? Convert.ToInt32(idObj) : 0;
                string ch = msg.TryGetValue("ch", out var chObj) ? chObj?.ToString() : "";
                var args = msg.TryGetValue("args", out var aObj) && aObj is ArrayList al ? al.ToArray() :
                           msg.TryGetValue("args", out var aArr) && aArr is object[] oa ? oa : Array.Empty<object>();

                object result = await DispatchRpc(ch, args, e.AdditionalObjects);
                if (rpcId != 0) Reply(rpcId, true, result);
            }
            catch (Exception ex)
            {
                if (rpcId != 0) Reply(rpcId, false, null, ex.Message);
                else PushJine("操作未完成：" + ex.Message);
            }
        }

        private async Task<object> DispatchRpc(string ch, object[] args, IReadOnlyList<object> additionalObjects)
        {
            string ArgStr(int i) => i < args.Length && args[i] != null ? args[i].ToString() : "";
            IDictionary<string, object> ArgDict(int i) => i < args.Length ? args[i] as IDictionary<string, object> : null;

            switch (ch)
            {
                case "win":
                    string w = ArgStr(0);
                    if (w == "min") WindowState = FormWindowState.Minimized;
                    else if (w == "max") WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
                    else if (w == "close") Close();
                    return null;

                case "ui-error":
                    return null;

                case "state":
                    if (topology == null)
                    {
                        PulseHost.SyncRulesToKernel(cfg.Pulse);
                        topology = TopologyProbe.Probe();
                        controller = topology.PulseControllers > 0 ? topology.PulseSummary : "";
                        _ = ProbeNetworkQuietAsync();
                        if (cart.Valid && library == null && !scanning) _ = ScanLibraryAsync();
                    }
                    return BuildState();

                case "jine-action":
                    string jid = ArgStr(0);
                    int jidx = args.Length > 1 && args[1] != null ? Convert.ToInt32(args[1]) : 0;
                    if (jineCallbacks.TryGetValue(jid, out var cb))
                    {
                        jineCallbacks.Remove(jid);
                        cb?.Invoke(jidx);
                    }
                    return null;

                case "open-folder":
                    string kind = ArgStr(0);
                    string targetDir = kind == "logs" ? LauncherPaths.LogsDir
                        : kind == "charts" ? MusicLibrary.Pack
                        : cart.Valid ? cart.PackagePath : LauncherPaths.DistRoot;
                    if (kind == "charts") Directory.CreateDirectory(targetDir);
                    if (Directory.Exists(targetDir))
                        Process.Start(new ProcessStartInfo("explorer.exe", "\"" + targetDir + "\"") { UseShellExecute = true });
                    else
                        PushJine("找不到目标文件夹：" + targetDir);
                    return null;

                case "open-logs":
                    Directory.CreateDirectory(LauncherPaths.LogsDir);
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + LauncherPaths.LogsDir + "\"") { UseShellExecute = true });
                    return null;

                case "open-deernet-register":
                    LauncherSystemTools.OpenDeerNetRegister();
                    return null;

                case "deernet-keychip":
                    return await LauncherSystemTools.FetchDeerNetKeychipAsync(t => PushJine(t));

                case "random-card":
                    return LauncherSystemTools.GenerateRandomCard();

                case "account-get":
                    return BuildAccountDto();

                case "account-set":
                {
                    var d = ArgDict(0);
                    string srv = d != null && d.TryGetValue("server", out var sv) ? sv?.ToString()?.Trim() : "";
                    string key = d != null && d.TryGetValue("keychip", out var kv) ? kv?.ToString()?.Trim() : "";
                    string card = d != null && d.TryGetValue("card", out var cv) ? cv?.ToString()?.Trim() : "";
                    if (!string.IsNullOrEmpty(key) && !LauncherSystemTools.IsValidKeychip(key))
                        return new { ok = false, why = "keychip" };
                    if (!string.IsNullOrEmpty(card) && !LauncherSystemTools.IsValidCard(card))
                        return new { ok = false, why = "card" };

                    Save(c =>
                    {
                        if (!string.IsNullOrEmpty(srv)) c.Network.Server = srv;
                        if (!string.IsNullOrEmpty(key)) c.Network.Keychip = key;
                        if (!string.IsNullOrEmpty(card))
                        {
                            UpsertCardInConfig(c, string.IsNullOrWhiteSpace(c.Aime.ActiveCard) ? "Main" : c.Aime.ActiveCard, card, true);
                        }
                    });
                    _ = ProbeNetworkQuietAsync();
                    return new { ok = true };
                }

                case "profile-select":
                {
                    string pid = ArgStr(0);
                    Save(c =>
                    {
                        if (pid == "offline")
                        {
                            c.Network.Mode = "offline";
                            c.Network.ActiveProfile = "offline";
                        }
                        else if (pid == "online")
                        {
                            c.Network.Mode = "online";
                            c.Network.ActiveProfile = "online";
                        }
                        else
                        {
                            var hit = c.Network.Profiles?.FirstOrDefault(p => string.Equals(p.Id, pid, StringComparison.OrdinalIgnoreCase));
                            if (hit != null)
                            {
                                c.Network.Mode = string.IsNullOrWhiteSpace(hit.Mode) ? "online" : hit.Mode;
                                if (!string.IsNullOrWhiteSpace(hit.Server)) c.Network.Server = hit.Server;
                                if (!string.IsNullOrWhiteSpace(hit.AimeDb)) c.Network.AimeDb = hit.AimeDb;
                                if (!string.IsNullOrWhiteSpace(hit.Keychip)) c.Network.Keychip = hit.Keychip;
                                c.Network.ActiveProfile = hit.Id;
                            }
                        }
                    });
                    _ = ProbeNetworkQuietAsync();
                    return new { ok = true };
                }

                case "profile-save":
                {
                    var d = ArgDict(0);
                    string id = d != null && d.TryGetValue("id", out var iv) ? iv?.ToString() : ("ch-" + Guid.NewGuid().ToString("N").Substring(0, 6));
                    string name = d != null && d.TryGetValue("name", out var nv) ? nv?.ToString()?.Trim() : "";
                    string server = d != null && d.TryGetValue("server", out var sv) ? sv?.ToString()?.Trim() : "";
                    if (string.IsNullOrEmpty(name)) return new { ok = false };
                    Save(c =>
                    {
                        if (c.Network.Profiles == null) c.Network.Profiles = new List<AmeChannelProfile>();
                        c.Network.Profiles.RemoveAll(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
                        c.Network.Profiles.Add(new AmeChannelProfile
                        {
                            Id = id,
                            Name = name,
                            Mode = string.IsNullOrEmpty(server) ? "offline" : "online",
                            Server = server ?? ""
                        });
                        c.Network.ActiveProfile = id;
                        c.Network.Mode = string.IsNullOrEmpty(server) ? "offline" : "online";
                        if (!string.IsNullOrEmpty(server)) c.Network.Server = server;
                    });
                    _ = ProbeNetworkQuietAsync();
                    return new { ok = true };
                }

                case "network-heal":
                    await ProbeNetworkQuietAsync();
                    return new { ok = netReachable };

                case "kill-stale-game":
                    int killed = LauncherSystemTools.KillStaleGames();
                    PushState();
                    return new { ok = true, killed };

                case "pick":
                {
                    string pkind = ArgStr(0);
                    if (pkind == "dir")
                    {
                        using (var dlg = new FolderBrowserDialog { Description = "选择包含 Package 或 Sinmai.exe 的 SDEZ 游戏目录", ShowNewFolderButton = false })
                        {
                            if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                            await HandlePickedGameDir(dlg.SelectedPath);
                        }
                    }
                    else
                    {
                        using (var dlg = new OpenFileDialog
                        {
                            Title = "选择自制谱压缩包、谱面文件或 .amemod 插件",
                            Filter = "支持的文件 (*.zip;*.amemod;Music.xml;maidata.txt)|*.zip;*.amemod;Music.xml;maidata.txt|所有文件 (*.*)|*.*",
                            Multiselect = true
                        })
                        {
                            if (dlg.ShowDialog(this) == DialogResult.OK)
                                await HandleIncomingPaths(dlg.FileNames, pkind);
                        }
                    }
                    return null;
                }

                case "setup-cancel":
                    pendingSetupSource = null;
                    pendingSetupKind = null;
                    setupNeedAccount = false;
                    PushState();
                    return null;

                case "setup-skip":
                    pendingSetupSource = null;
                    setupNeedAccount = false;
                    setupDismissed = true;
                    PushState();
                    return null;

                case "setup-run":
                {
                    var choice = ArgDict(0);
                    string ctl = choice != null && choice.TryGetValue("controller", out var cv) ? cv?.ToString() : "auto";
                    if (!string.IsNullOrEmpty(pendingSetupSource))
                    {
                        var inspected = TopologyProbe.InspectCartridge(pendingSetupSource);
                        if (!inspected.Valid)
                        {
                            PushJine("该目录中未找到有效的 Sinmai.exe / AMDaemon.NET.dll，请重新选择。");
                            return null;
                        }
                        cart = inspected;
                        Save(c =>
                        {
                            c.CartridgePath = inspected.PackagePath;
                            c.Pulse.ControllerKind = string.IsNullOrWhiteSpace(ctl) ? "auto" : ctl;
                        }, push: false);
                    }
                    pendingSetupSource = null;
                    setupNeedAccount = true;
                    PushState();
                    _ = ScanLibraryAsync();
                    return null;
                }

                case "setup-finish":
                {
                    var d = ArgDict(0);
                    bool skip = d != null && d.TryGetValue("skip", out var sk) && sk is bool sb && sb;
                    if (!skip && d != null)
                    {
                        string key = d.TryGetValue("keychip", out var kv) ? kv?.ToString()?.Trim() : "";
                        string card = d.TryGetValue("card", out var cv) ? cv?.ToString()?.Trim() : "";
                        if (!string.IsNullOrEmpty(key) && !LauncherSystemTools.IsValidKeychip(key))
                            return new { ok = false, why = "keychip" };
                        if (!string.IsNullOrEmpty(card) && !LauncherSystemTools.IsValidCard(card))
                            return new { ok = false, why = "card" };
                        Save(c =>
                        {
                            if (!string.IsNullOrEmpty(key)) c.Network.Keychip = key;
                            if (!string.IsNullOrEmpty(card)) UpsertCardInConfig(c, "Main", card, true);
                        }, push: false);
                    }
                    setupNeedAccount = false;
                    setupDismissed = true;
                    PushState();
                    return new { ok = true };
                }

                case "drop":
                {
                    string hint = ArgStr(0);
                    var paths = (additionalObjects ?? Array.Empty<object>()).OfType<CoreWebView2File>().Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)).ToArray();
                    if (paths.Length == 0)
                    {
                        PushJine("请直接从资源管理器拖入文件夹、ZIP 或 .amemod 插件。");
                        return null;
                    }
                    await HandleIncomingPaths(paths, hint);
                    return null;
                }

                case "chart-add":
                    using (var dlg = new FolderBrowserDialog { Description = "选择包含 maidata.txt 或 Music.xml 的谱面/曲包文件夹", ShowNewFolderButton = false })
                    {
                        if (dlg.ShowDialog(this) == DialogResult.OK)
                            await ImportChartsAsync(new[] { dlg.SelectedPath });
                    }
                    return true;

                case "chart-delete":
                {
                    int mid = args.Length > 0 && args[0] != null ? Convert.ToInt32(args[0]) : 0;
                    if (OnlineChartsService.DeleteOwnedSong(library, mid, out string msg))
                    {
                        PushJine(msg);
                        await ScanLibraryAsync();
                    }
                    else PushJine(msg);
                    return null;
                }

                case "pack-toggle":
                {
                    string packName = ArgStr(0);
                    bool on = args.Length > 1 && args[1] is bool b && b;
                    if (string.Equals(packName, "A950", StringComparison.OrdinalIgnoreCase))
                    {
                        Directory.CreateDirectory(MusicLibrary.Root);
                        string flag = Path.Combine(MusicLibrary.Root, "disabled");
                        if (on) { if (File.Exists(flag)) File.Delete(flag); }
                        else File.WriteAllText(flag, "1");
                        cachedPackDtos = OnlineChartsService.BuildPackSummaries(library, cart.PackagePath);
                        PushState();
                        PushJine(on ? "已启用私有谱库 A950（下次启动游戏生效）" : "已临时停用私有谱库挂载（谱面文件均保留）");
                    }
                    return null;
                }

                case "pack-delete":
                    PushJine("为保护曲库安全，请在谱库星图右侧按单曲删除，或点「目录」在资源管理器中整理。");
                    return null;

                case "chart-online-list":
                    return await OnlineChartsService.FetchListAsync(ArgDict(0));

                case "chart-online-thumb":
                    return await OnlineChartsService.FetchThumbAsync(ArgStr(0));

                case "chart-online-import":
                {
                    if (importing || launching) return new { ok = false, error = "当前有导入或游戏正在进行" };
                    importing = true;
                    try
                    {
                        var res = await OnlineChartsService.DownloadAndImportAsync(cart.PackagePath, ArgDict(0), (lbl, pct) => SetBusy(lbl, pct));
                        SetBusy(null);
                        await ScanLibraryAsync();
                        return res;
                    }
                    finally
                    {
                        importing = false;
                        SetBusy(null);
                    }
                }

                case "hid-start":
                    lastPulseTouch = ulong.MaxValue;
                    lastPulseBtn = uint.MaxValue;
                    pulseTimer.Start();
                    PollLiveController();
                    return null;

                case "hid-stop":
                case "touch-serial-start":
                case "touch-serial-stop":
                    if (ch == "hid-stop") pulseTimer.Stop();
                    return null;

                case "controller-get":
                    ProbePad();
                    return BuildControllerDto();

                case "controller-set":
                {
                    string key = ArgStr(0);
                    object val = args.Length > 1 ? args[1] : null;
                    Save(c =>
                    {
                        switch (key)
                        {
                            case "kind":
                                c.Pulse.ControllerKind = val?.ToString() ?? "auto";
                                break;
                            case "singlePlayer":
                                c.Display.SinglePlayer = val is bool sp && sp;
                                break;
                            case "ledOn":
                                c.Pulse.LedSync = val is bool lo && lo;
                                break;
                            case "judgeA":
                                c.Timing.AdjustOffsetFrames = ClampFloat(val, -10f, 10f);
                                break;
                            case "judgeB":
                                c.Timing.JudgeOffsetFrames = ClampFloat(val, -10f, 10f);
                                break;
                            case "sensitivity":
                                c.Pulse.TouchSensitivity = val == null ? 0 : Convert.ToInt32(val);
                                if (c.Pulse.ZoneSensitivity != null) c.Pulse.ZoneSensitivity.Clear();
                                break;
                            case "sensZone":
                                if (val is IDictionary<string, object> zd && zd.TryGetValue("zone", out var zObj) && zObj != null)
                                {
                                    if (c.Pulse.ZoneSensitivity == null) c.Pulse.ZoneSensitivity = new Dictionary<string, int>();
                                    int lvl = zd.TryGetValue("level", out var lv) && lv != null ? Convert.ToInt32(lv) : 0;
                                    c.Pulse.ZoneSensitivity[zObj.ToString()] = lvl;
                                }
                                break;
                            case "fnKey":
                                if (val is IDictionary<string, object> fd)
                                {
                                    int slot = fd.TryGetValue("i", out var idxObj) && idxObj != null ? Convert.ToInt32(idxObj) : 0;
                                    string act = fd.TryGetValue("v", out var actObj) && actObj != null ? actObj.ToString() : "none";
                                    if (slot == 2) c.Pulse.Fn1Action = act;
                                    else if (slot == 3) c.Pulse.Fn2Action = act;
                                    else if (slot == 4) c.Pulse.Fn3Action = act;
                                }
                                break;
                        }
                    });
                    return null;
                }

                case "usb-suspend":
                    return await Task.Run(() => LauncherSystemTools.QueryUsbSuspend());

                case "usb-suspend-disable":
                    return await Task.Run(() => LauncherSystemTools.DisableUsbSuspend());

                case "open-power-options":
                    try { Process.Start(new ProcessStartInfo("control.exe", "powercfg.cpl") { UseShellExecute = true }); } catch { }
                    return null;

                case "open-sound-settings":
                    try { Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }); } catch { }
                    return null;

                case "vendor-tool":
                    return LauncherSystemTools.GetVendorToolStatus(cfg, ArgStr(0));

                case "vendor-tool-pick":
                    using (var dlg = new OpenFileDialog { Title = "选择手台官方调参/驱动工具 (.exe)", Filter = "可执行程序 (*.exe)|*.exe" })
                    {
                        if (dlg.ShowDialog(this) == DialogResult.OK)
                            Save(c => c.Pulse.DriverToolPath = dlg.FileName);
                    }
                    return LauncherSystemTools.GetVendorToolStatus(cfg, ArgStr(0));

                case "vendor-tool-open":
                {
                    var st = LauncherSystemTools.GetVendorToolStatus(cfg, ArgStr(0));
                    string p = st?.path;
                    if (!string.IsNullOrEmpty(p) && File.Exists(p))
                        Process.Start(new ProcessStartInfo(p) { WorkingDirectory = Path.GetDirectoryName(p), UseShellExecute = true });
                    return null;
                }

                case "vendor-tool-close":
                {
                    var st = LauncherSystemTools.GetVendorToolStatus(cfg, ArgStr(0));
                    string p = st?.path;
                    if (!string.IsNullOrEmpty(p))
                    {
                        foreach (var pr in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(p)))
                            using (pr) { try { pr.CloseMainWindow(); if (!pr.WaitForExit(800)) pr.Kill(); } catch { } }
                    }
                    return null;
                }

                case "vendor-tool-folder":
                {
                    var st = LauncherSystemTools.GetVendorToolStatus(cfg, ArgStr(0));
                    string p = st?.path;
                    if (!string.IsNullOrEmpty(p) && File.Exists(p))
                        Process.Start(new ProcessStartInfo("explorer.exe", "\"" + Path.GetDirectoryName(p) + "\"") { UseShellExecute = true });
                    return null;
                }

                case "vendor-tool-update":
                    using (var dlg = new OpenFileDialog { Title = "选择手台驱动压缩包 (.zip)", Filter = "ZIP 压缩包 (*.zip)|*.zip" })
                    {
                        if (dlg.ShowDialog(this) == DialogResult.OK)
                            await InstallVendorDriverZip(dlg.FileName, ArgStr(0));
                    }
                    return null;

                case "settings-set":
                {
                    var d = ArgDict(0);
                    if (d == null) return null;
                    Save(c =>
                    {
                        if (d.TryGetValue("boost", out var bv) && bv is bool b) c.Display.RtBoost = b;
                        if (d.TryGetValue("exoskeleton", out var ev) && ev is bool exo) c.Display.ExoskeletonV6 = exo;
                        if (d.TryGetValue("window", out var wv) && wv != null)
                        {
                            string wm = wv.ToString();
                            if (wm == "fill") { c.Display.Singularity = true; c.Display.Pacer = null; }
                            else if (wm == "window") { c.Display.Singularity = false; c.Display.Pacer = "waitable"; }
                            else if (wm == "keep") { c.Display.Singularity = false; c.Display.Pacer = "native"; }
                        }
                        if (d.TryGetValue("monitor", out var mv) && mv != null)
                        {
                            string ms = mv.ToString();
                            if (ms == "auto")
                            {
                                var portrait = topology?.Monitors?.FirstOrDefault(m => m.IsPortrait);
                                if (portrait != null) { c.Display.MonitorIndex = portrait.Index; c.Display.TargetDisplay = portrait.DeviceName; }
                                else { c.Display.TargetDisplay = ""; }
                            }
                            else if (int.TryParse(ms, out int idx))
                            {
                                var mon = topology?.Monitors?.FirstOrDefault(m => m.Index == idx);
                                c.Display.MonitorIndex = idx;
                                c.Display.TargetDisplay = mon?.DeviceName ?? "";
                                if (mon != null) { c.Display.Width = mon.Width; c.Display.Height = mon.Height; }
                            }
                        }
                    });
                    return null;
                }

                case "flash-display":
                {
                    string monVal = ArgStr(0);
                    if (topology == null) topology = TopologyProbe.Probe();
                    MonitorInfoDto target = null;
                    if (int.TryParse(monVal, out int idx))
                        target = topology.Monitors.FirstOrDefault(m => m.Index == idx);
                    target = target ?? TopologyProbe.Pick(cfg.Display, topology) ?? topology.Monitors.FirstOrDefault();
                    MonitorFlash.ShowOn(target);
                    return null;
                }

                case "reset-display":
                    topology = TopologyProbe.Probe();
                    Save(c =>
                    {
                        var best = topology.Monitors.FirstOrDefault(m => m.IsPortrait)
                            ?? topology.Monitors.FirstOrDefault(m => !m.Primary)
                            ?? topology.Monitors.FirstOrDefault();
                        if (best != null)
                        {
                            c.Display.MonitorIndex = best.Index;
                            c.Display.TargetDisplay = best.DeviceName;
                            c.Display.Width = best.Width;
                            c.Display.Height = best.Height;
                        }
                        c.Display.ExoskeletonV6 = true;
                        c.Display.Singularity = best?.IsPortrait == true;
                        c.Display.Pacer = null;
                    });
                    PushJine("显示拓扑已重置为最佳推荐配置。");
                    return null;

                case "sinmod-config-get":
                    return BuildPureSettingsDto();

                case "sinmod-config-set":
                {
                    var patch = ArgDict(0);
                    if (patch != null)
                    {
                        Save(c =>
                        {
                            if (patch.TryGetValue("unlockAll", out var v1) && v1 is bool b1) { c.Gameplay.UnlockAll = b1; c.Gameplay.UtageRatingUnlock = b1; }
                            if (patch.TryGetValue("inifTicket", out var v2) && v2 is bool b2) c.Gameplay.InifTicket = b2;
                            if (patch.TryGetValue("infiniteFreedom", out var v3) && v3 is bool b3) c.Gameplay.InfiniteFreedomTime = b3;
                            if (patch.TryGetValue("showDecimal", out var v5) && v5 is bool b5) c.Gameplay.LevelDecimal = b5;
                            if (patch.TryGetValue("timingDisplay", out var v6) && v6 is bool b6) c.Visuals.TimingBar = b6;
                            if (patch.TryGetValue("centerReticle", out var v7) && v7 is bool b7) c.Visuals.CenterReticle = b7;
                            if (patch.TryGetValue("statusHudStart", out var v8) && v8 is bool b8) c.Visuals.StatusStrip = b8;
                            if (patch.TryGetValue("disableMask", out var v9) && v9 is bool b9) c.Visuals.DisableMask = b9;
                            if (patch.TryGetValue("touchOffsetMs", out var v10) && v10 != null) c.Timing.TouchOffsetMs = ClampFloat(v10, -200f, 200f);

                            if (patch.TryGetValue("aimeCards", out var cardsObj) && cardsObj is IEnumerable rawCards)
                            {
                                var nextCards = new List<AmeCard>();
                                foreach (var item in rawCards)
                                {
                                    if (!(item is IDictionary<string, object> cd)) continue;
                                    string nm = cd.TryGetValue("name", out var nObj) ? nObj?.ToString()?.Trim() : "";
                                    string cdStr = cd.TryGetValue("code", out var cObj) ? cObj?.ToString()?.Trim() : "";
                                    if (LauncherSystemTools.IsValidCard(cdStr))
                                        nextCards.Add(new AmeCard { Name = string.IsNullOrEmpty(nm) ? "Card" : nm, AccessCode = cdStr });
                                }
                                c.Aime.Cards = nextCards;
                            }
                            if (patch.TryGetValue("currentCard", out var curObj) && curObj != null)
                            {
                                string curStr = curObj.ToString().Trim();
                                var match = c.Aime.Cards?.FirstOrDefault(x => string.Equals(x.AccessCode, curStr, StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(x.Name, curStr, StringComparison.OrdinalIgnoreCase));
                                c.Aime.ActiveCard = match != null ? match.Name : curStr;
                            }
                        }, push: false);
                        PlayerCareer.Invalidate();
                        PushState();
                    }
                    return new { ok = true, config = BuildPureSettingsDto() };
                }

                case "plugin-toggle":
                {
                    string modId = ArgStr(0);
                    string res = ModVault.Toggle(cfg, modId, game != null);
                    PushJine(res);
                    PushState();
                    return null;
                }

                case "mod-add":
                    using (var dlg = new OpenFileDialog { Title = "安装原生 Ame.Api / 兼容插件 (.amemod)", Filter = "AME 插件包 (*.amemod)|*.amemod" })
                    {
                        if (dlg.ShowDialog(this) == DialogResult.OK)
                            await InstallModPackageAsync(dlg.FileName);
                    }
                    return null;

                case "plugin-sdk-protocol":
                    return new { ok = true, text = LauncherSystemTools.BuildPluginSdkDoc() };

                case "mcp-agents-list":
                    return LauncherSystemTools.ListMcpAgents();

                case "mcp-agent-register":
                    return LauncherSystemTools.RegisterMcpAgent(ArgStr(0));

                case "report":
                    playback = PlaybackReport.Load();
                    if (playback != null && playback.Length > 0)
                        PushJine(string.Join(" · ", playback));
                    else
                        PushJine("暂无上次游玩记录，打完一局退出后会自动生成诊断摘要。");
                    return null;

                case "expert-diagnose":
                {
                    topology = TopologyProbe.Probe();
                    ProbePad();
                    await ProbeNetworkQuietAsync();
                    var pre = await ConciergeService.RunPreflightAsync(cfg, topology);
                    var issues = ModVault.Catalog(cfg).Errors;
                    string msg = $"P8 预检 {(topology.KernelReady && cart.Valid ? "✓ 就绪" : "⚠ 待处理")} · " +
                        $"手台：{(string.IsNullOrEmpty(controller) ? "键盘模式" : controller)} · " +
                        $"网络：{(string.Equals(cfg.Network.Mode, "offline", StringComparison.OrdinalIgnoreCase) ? "离线游客" : (pre.ServerRttMs >= 0 ? "连通 (" + pre.ServerRttMs + "ms)" : "不可达"))} · " +
                        $"曲库：{cachedChartDtos.Length} 首" +
                        (issues.Count > 0 ? $" · 插件提示 {issues.Count} 项" : "");
                    PushState();
                    PushJine(msg);
                    return null;
                }

                case "start":
                    if (!launching && game == null) _ = LaunchGameAsync();
                    return null;

                case "focus":
                    await FocusRunningGameAsync();
                    return null;

                case "card-swipe":
                {
                    string code = PlayerCareer.ResolveActiveAccessCode(cart.PackagePath, cfg);
                    if (string.IsNullOrEmpty(code))
                    {
                        PushJine("尚未配置 20 位 Aime 卡号，请先去设置页添加。",
                            ("去设置配卡", "open-settings", null, null));
                        return null;
                    }
                    bool tapped = PulseHost.InjectAimeCardTap(code);
                    PushJine(tapped ? $"已向游戏读卡器刷入卡片：{cfg.Aime?.ActiveCard ?? "Main"}" : "刷卡信号发送失败，请确认游戏已进入刷卡界面。");
                    return null;
                }

                case "stop":
                    if (game != null && !game.HasExited)
                    {
                        try
                        {
                            if (!game.CloseMainWindow()) game.Kill();
                            else
                            {
                                await Task.Delay(1500);
                                if (game != null && !game.HasExited) game.Kill();
                            }
                        }
                        catch { }
                    }
                    return null;
            }
            return null;
        }

        private static void UpsertCardInConfig(AmeConfig c, string name, string code, bool makeActive)
        {
            if (c.Aime == null) c.Aime = new AmeAime();
            if (c.Aime.Cards == null) c.Aime.Cards = new List<AmeCard>();
            var hit = c.Aime.Cards.FirstOrDefault(x => x != null &&
                (string.Equals(x.AccessCode, code, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)));
            if (hit != null) { hit.AccessCode = code; if (!string.IsNullOrWhiteSpace(name)) hit.Name = name; }
            else c.Aime.Cards.Add(new AmeCard { Name = string.IsNullOrWhiteSpace(name) ? "Main" : name, AccessCode = code });
            if (makeActive) c.Aime.ActiveCard = hit != null ? hit.Name : (string.IsNullOrWhiteSpace(name) ? "Main" : name);
        }

        private static float ClampFloat(object raw, float min, float max)
        {
            if (raw == null) return 0f;
            float v = Convert.ToSingle(raw, System.Globalization.CultureInfo.InvariantCulture);
            return Math.Max(min, Math.Min(max, v));
        }

        private void ProbePad()
        {
            if (launching && game == null) return;
            string name = PulseHost.SummarizeConnectedBuses(out int count);
            controller = count == 0 ? "" : name;
        }

        private async Task ProbeNetworkQuietAsync()
        {
            try
            {
                if (string.Equals(cfg.Network.Mode, "offline", StringComparison.OrdinalIgnoreCase))
                {
                    netReachable = true;
                }
                else
                {
                    var pre = await ConciergeService.RunPreflightAsync(cfg, topology ?? TopologyProbe.Probe());
                    netReachable = pre.ServerRttMs >= 0;
                }
                Push("checks", BuildChecks());
            }
            catch { }
        }

        private async Task HandlePickedGameDir(string folder)
        {
            var inspected = TopologyProbe.InspectCartridge(folder);
            if (!inspected.Valid)
            {
                PushJine("没找到 Sinmai.exe，请选择包含 Package 的游戏目录或直接选择 Package。");
                return;
            }
            if (!cart.Valid && !setupDismissed)
            {
                pendingSetupSource = inspected.PackagePath;
                pendingSetupKind = "dir";
                PushState();
                return;
            }
            cart = inspected;
            library = null;
            PlayerCareer.Invalidate();
            Save(c => c.CartridgePath = inspected.PackagePath);
            PushJine("已切换游戏卡带目录：" + inspected.PackagePath);
            await ScanLibraryAsync();
        }

        private async Task HandleIncomingPaths(string[] paths, string hint)
        {
            if (paths == null || paths.Length == 0) return;
            if (!string.IsNullOrEmpty(hint) && hint.StartsWith("vendor-tool:", StringComparison.OrdinalIgnoreCase))
            {
                string kind = hint.Substring("vendor-tool:".Length);
                await InstallVendorDriverZip(paths[0], kind);
                return;
            }
            if (paths.Length == 1 && (string.Equals(Path.GetExtension(paths[0]), ".amemod", StringComparison.OrdinalIgnoreCase) ||
                (Directory.Exists(paths[0]) && File.Exists(Path.Combine(paths[0], "plugin.json")))))
            {
                await InstallModPackageAsync(paths[0]);
                return;
            }
            if (paths.Length == 1 && Directory.Exists(paths[0]) && TopologyProbe.ResolvePackageDir(paths[0]) != null)
            {
                await HandlePickedGameDir(paths[0]);
                return;
            }
            await ImportChartsAsync(paths);
        }

        private async Task InstallVendorDriverZip(string zipPath, string kind)
        {
            if (!File.Exists(zipPath) || !zipPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                PushJine("目前支持直接解压 .zip 驱动压缩包，或点「选 .exe」直接关联已解压的驱动工具。");
                return;
            }
            try
            {
                SetBusy("正在解压手台驱动工具…", 40);
                string dst = Path.Combine(LauncherPaths.DistRoot, "tools", "drivers", string.IsNullOrWhiteSpace(kind) ? "controller" : kind);
                await Task.Run(() =>
                {
                    if (Directory.Exists(dst)) Directory.Delete(dst, true);
                    Directory.CreateDirectory(dst);
                    ZipFile.ExtractToDirectory(zipPath, dst);
                });
                string exe = Directory.EnumerateFiles(dst, "*.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (!string.IsNullOrEmpty(exe))
                {
                    Save(c => c.Pulse.DriverToolPath = exe);
                    PushJine("驱动工具已更新：" + Path.GetFileName(exe));
                }
                else PushJine("已解压驱动包，但未在其中发现 .exe 可执行文件。");
            }
            catch (Exception ex) { PushJine("驱动包解压失败：" + ex.Message); }
            finally { SetBusy(null); }
        }

        private async Task InstallModPackageAsync(string pkgPath)
        {
            if (importing || launching) { PushJine("请等游戏结束或当前任务完成后再安装插件。"); return; }
            if (MessageBox.Show(this, "插件会在游戏进程内运行本地代码，请仅安装信任的插件包：\n\n" + pkgPath + "\n\n确认安装？",
                "安装插件", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            importing = true;
            SetBusy("正在校验并安装插件…", 50);
            try
            {
                var next = ConfigStore.FromJson(ConfigStore.ToJson(cfg));
                string result = await Task.Run(() => ModVault.Install(pkgPath, next));
                cfg = next;
                PushJine(result);
            }
            finally
            {
                importing = false;
                SetBusy(null);
                PushState();
            }
        }

        private async Task ScanLibraryAsync()
        {
            if (!cart.Valid) return;
            int token = ++generation;
            string pkg = cart.PackagePath;
            scanning = true;
            try
            {
                var result = await Task.Run(() =>
                {
                    var lib = MusicLibrary.Scan(pkg);
                    var charts = OnlineChartsService.ProjectConstellationSongs(lib);
                    var packs = OnlineChartsService.BuildPackSummaries(lib, pkg);
                    return (lib, charts, packs);
                });
                if (token != generation) return;
                library = result.lib;
                cachedChartDtos = result.charts;
                cachedPackDtos = result.packs;
                PushState();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                if (token != generation) return;
                PushJine("部分曲包无法读取，请检查磁盘连接或目录权限。");
            }
            finally
            {
                if (token == generation) scanning = false;
            }
        }

        private async Task ImportChartsAsync(string[] paths)
        {
            if (!cart.Valid) { PushJine("请先选择或拖入 SDEZ 游戏文件夹。"); return; }
            if (importing || launching) { PushJine("请等当前操作或游戏结束后再导入。"); return; }
            importing = true;
            generation++;
            SetBusy("正在导入曲谱与音频…", 20);
            try
            {
                string pkg = cart.PackagePath;
                var report = new Progress<string>(s => SetBusy(s, 65));
                string result = await Task.Run(() =>
                    new ChartImport(pkg, MusicLibrary.Scan(pkg), ((IProgress<string>)report).Report).Run(paths));
                SetBusy(null);
                PushJine(result);
            }
            catch (Exception ex)
            {
                SetBusy(null);
                PushJine("导入未完成：" + ex.Message);
            }
            finally
            {
                importing = false;
                SetBusy(null);
                await ScanLibraryAsync();
            }
        }

        private async Task FocusRunningGameAsync()
        {
            if (game == null || game.HasExited) return;
            int pid = game.Id;
            var hwnd = PlayWindow(pid);
            if (hwnd == IntPtr.Zero) { PushJine("游戏窗口还在初始化中，请稍候。"); return; }
            ActivateWindow(hwnd);
            await Task.Delay(120);
            if (game == null || game.Id != pid || game.HasExited) return;
            if (IsGameForeground(pid)) WindowState = FormWindowState.Minimized;
            else PushJine("未能自动切到前台，请按 Alt + Tab 切换到游戏窗口。");
        }

        private async Task LaunchGameAsync()
        {
            if (!cart.Valid || topology?.KernelReady != true)
            {
                PushJine("请先检查游戏卡带路径与 runtime 核心组件。");
                return;
            }
            var existing = Process.GetProcessesByName("Sinmai");
            foreach (var p in existing) p.Dispose();
            if (existing.Length > 0)
            {
                PushJine("检测到已有 Sinmai.exe 正在运行，请先结束上一局或点击「清理残留进程」。");
                PushState();
                return;
            }

            pulseTimer.Stop();
            var originalState = WindowState;
            launching = true;
            stageText = "准备卡带槽…";
            ++displayRevision;
            PushState();
            Push("stage", stageText);

            try
            {
                topology = TopologyProbe.Probe();
                var selected = TopologyProbe.Pick(cfg.Display, topology);
                if (selected != null && !string.IsNullOrEmpty(cfg.Display.TargetDisplay) &&
                    !string.Equals(selected.DeviceName, cfg.Display.TargetDisplay, StringComparison.OrdinalIgnoreCase))
                    PushJine($"原目标屏幕未连接，本次自动切换到屏幕 {selected.Index}。");

                PulseHost.ReleaseHardwareForGame();
                var session = ConfigStore.FromJson(ConfigStore.ToJson(cfg));
                var duration = Stopwatch.StartNew();

                var start = await Task.Run(() => AmeInjector.LaunchCartridge(session, topology));
                if (start.CanSkipCharts)
                {
                    if (!DirectPlay.AskSkip(this, start)) { PushJine("已取消启动，私有谱库保持原样。"); return; }
                    start = await Task.Run(() => AmeInjector.LaunchSession(session, topology, false));
                }
                if (!start.Ok) { PushJine("游戏未能启动：" + start.Message); return; }

                try { game = Process.GetProcessById(start.Pid); } catch (ArgumentException) { }
                stageText = "AME-ZERO 运行中";
                PushState();
                Push("stage", stageText);

                uint code = 0;
                bool exited;
                {
                    var wait = Task.Run(() => GameSession.Wait(start, session.Display.RtBoost != false, out code));
                    if (selected != null && game != null)
                    {
                        bool handedOff = false;
                        for (int i = 0; i < 80 && !wait.IsCompleted; i++)
                        {
                            var hwnd = PlayWindow(game.Id);
                            if (hwnd != IntPtr.Zero)
                            {
                                var front = GetForegroundWindow();
                                if (front == Handle && i % 3 == 0) ActivateWindow(hwnd);
                                if (IsGameForeground(game.Id))
                                {
                                    handedOff = true;
                                    if (WindowState != FormWindowState.Minimized)
                                        WindowState = FormWindowState.Minimized;
                                    break;
                                }
                                if (front != IntPtr.Zero && front != Handle) break;
                            }
                            await Task.WhenAny(wait, Task.Delay(200));
                        }
                        if (!handedOff && !wait.IsCompleted) Push("stage", "后台运行中");
                    }
                    exited = await wait;
                }

                duration.Stop();
                game?.Dispose();
                game = null;

                var report = await Task.Run(() => ConciergeService.BuildDepartureReceipt(session, code, duration.Elapsed));
                report.Playback.Save();
                playback = report.Playback.Lines.ToArray();
                PlayerCareer.Invalidate();

                if (!report.DisplayRestored) PushJine("屏幕方向尚未完全恢复，请检查显示器状态。");
                else if (!exited || code != 0) PushJine($"游戏异常退出（0x{code:X8}），可点设置页「打开运行日志目录」排查。");
                else if (!string.IsNullOrEmpty(report.Playback.Warning)) PushJine(report.Playback.Warning);
            }
            catch (Exception ex)
            {
                PushJine("启动发生异常：" + ex.Message);
            }
            finally
            {
                game?.Dispose();
                game = null;
                PulseHost.NotifyGameExited();
                launching = false;
                stageText = "运行中";
                if (WindowState == FormWindowState.Minimized) WindowState = originalState;
                ReloadConfig();
                try
                {
                    PulseHost.SyncRulesToKernel(cfg.Pulse);
                    topology = TopologyProbe.Probe();
                    controller = topology.PulseControllers > 0 ? topology.PulseSummary : "";
                }
                catch { }
                PlayerCareer.Invalidate();
                PushState();
                if (library == null && !scanning) await ScanLibraryAsync();
            }
        }
    }
}
