using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Ame.Packages;

namespace AmeLauncher
{
    public sealed partial class MainForm : Form
    {
        private readonly WebView2 web = new WebView2 { Dock = DockStyle.Fill, AllowExternalDrop = true };
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
        private readonly Timer pulseTimer = new Timer { Interval = 16 };
        private readonly Timer gameTimer = new Timer { Interval = 2000 };
        private AmeConfig cfg;
        private DateTime configStamp;
        private TopologySnapshotDto topology;
        private CartridgeInfoDto cart;
        private MusicLibrary library;
        private object[] cachedChartDtos = Array.Empty<object>();
        private object[] cachedPackDtos = Array.Empty<object>();
        private Process game;
        private RunningMods live;
        private bool launching, importing, scanning, stopping;
        private string busyLabel;
        private int? busyPct;
        private string stageText = "运行中";
        private int generation, machineRevision, reachRevision;
        private string controller = "";
        /// <summary>Milliseconds to the game server and the card server, -1 for no answer; null while nobody has asked yet.</summary>
        private int[] reach;
        private DateTime reachAt;

        // First-time setup: the folder picked but not confirmed yet, then the account page.
        private CartridgeInfoDto pending;
        private bool setupNeedAccount;

        // Live controller test tracking
        private ulong lastPulseTouch = ulong.MaxValue;
        private uint lastPulseBtn = uint.MaxValue;

        // The buttons of the message on screen. There is one message at a time.
        private string offerId;
        private Action[] offer = Array.Empty<Action>();

        private const string Home = "https://ame.deck/index.html";

        public MainForm()
        {
            SetupFrame();
            Controls.Add(web);
            configStamp = ConfigStamp();
            cfg = ConfigStore.LoadChecked(LauncherPaths.ConfigPath);
            cart = TopologyProbe.InspectCartridge(cfg.CartridgePath);
            pulseTimer.Tick += (_, __) => PollLiveController();
            gameTimer.Tick += (_, __) => WatchGame();

            Load += async (_, __) => await Initialize();
            Activated += (_, __) => CatchUp();
            FormClosing += (_, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing && (importing || (launching && game == null)))
                {
                    e.Cancel = true;
                    PushJine(importing ? "还在导入，等它完成再关。" : "游戏正在启动，等一下再关。");
                    return;
                }
                pulseTimer.Dispose();
                gameTimer.Dispose();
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

        private void PushJine(string text, params (string Label, Action Run)[] actions)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            offerId = "j-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            offer = actions.Select(a => a.Run).ToArray();
            Push("jine", new { id = offerId, text, actions = actions.Select(a => a.Label).ToArray() });
        }

        // ---- settings

        private static DateTime ConfigStamp() => File.GetLastWriteTimeUtc(LauncherPaths.ConfigPath);

        private void Save(Action<AmeConfig> change, bool push = true)
        {
            cfg = ConfigStore.Change(LauncherPaths.ConfigPath, change);
            configStamp = ConfigStamp();
            if (push) PushState();
        }

        private bool ReloadConfig()
        {
            try
            {
                var stamp = ConfigStamp();
                cfg = ConfigStore.LoadChecked(LauncherPaths.ConfigPath);
                configStamp = stamp;
                var next = TopologyProbe.InspectCartridge(cfg.CartridgePath);
                if (!string.Equals(next.PackagePath, cart.PackagePath, StringComparison.OrdinalIgnoreCase) || next.Valid != cart.Valid) Seat(next);
                return true;
            }
            catch (Exception ex)
            {
                LauncherLog.Write("[settings] " + ex);
                PushJine("暂时读不了设置文件 ame.json，原文件没有动。");
                return false;
            }
        }

        /// <summary>Another game folder. Its songs are read again by whoever calls this.</summary>
        private void Seat(CartridgeInfoDto next)
        {
            cart = next;
            generation++;
            scanning = false;
            library = null;
            songs = new Dictionary<int, Track>();
            cachedChartDtos = cachedPackDtos = Array.Empty<object>();
            PushLibrary();
        }

        /// <summary>
        /// Back in front: the game or a text editor may have saved the settings, and by now Windows may play through
        /// another device or the server may be gone.
        /// </summary>
        private void CatchUp()
        {
            if (topology == null || importing || launching && game == null) return;
            if (ConfigStamp() != configStamp && ReloadConfig())
            {
                PushState();
                Push("config", null);
                if (cart.Valid && library == null && !scanning) _ = ScanLibraryAsync();
                _ = ReachAsync();
            }
            else if (DateTime.UtcNow - reachAt > TimeSpan.FromMinutes(5)) _ = ReachAsync(quiet: true);
            MachineChanged();
        }

        // ---- screens, sound and controllers

        /// <summary>A screen, sound device or controller came or went. Windows tells several times for one plug.</summary>
        private async void MachineChanged()
        {
            if (launching || topology == null || IsDisposed || Disposing) return;
            int revision = ++machineRevision;
            await Task.Delay(500);
            if (revision != machineRevision || launching || IsDisposed || Disposing || !IsHandleCreated) return;
            try { await RefreshMachineAsync(); }
            catch (Exception ex) { LauncherLog.Write("[devices] " + ex); }
        }

        private async Task RefreshMachineAsync()
        {
            int revision = ++machineRevision;
            var now = await Task.Run(() => TopologyProbe.Probe());
            if (revision != machineRevision || launching && game == null) return;
            TakeMachine(now);
            PushState();
        }

        private void TakeMachine(TopologySnapshotDto now)
        {
            topology = now;
            controller = now.PulseControllers > 0 ? now.PulseSummary : "";
        }

        // ---- a running game

        /// <summary>What the game reports while it runs: which plugins are on and the scores it wrote down.</summary>
        private void WatchGame()
        {
            if (game == null) return;
            if (live != null && live.Poll()) PushState();
            if (PlayerCareer.Book.Version() != scoreVersion) _ = PushScoresAsync();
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
                LauncherLog.Write("[page] " + ex);
                if (rpcId != 0) Reply(rpcId, false, null, ex.Message);
                else PushJine("没有完成：" + ex.Message);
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
                    LauncherLog.Write("[script] " + ArgStr(0));
                    return null;

                case "state":
                    if (topology == null)
                    {
                        PulseHost.SyncRulesToKernel(cfg.Pulse);
                        TakeMachine(TopologyProbe.Probe());
                        _ = ReachAsync();
                        _ = StartBookAsync();
                        if (cart.Valid && library == null && !scanning) _ = ScanLibraryAsync();
                    }
                    else PushLibrary();
                    return BuildState();

                case "jine-action":
                {
                    int choice = args.Length > 1 && args[1] != null ? Convert.ToInt32(args[1]) : 0;
                    if (ArgStr(0) != offerId || choice < 0 || choice >= offer.Length) return null;
                    var run = offer[choice];
                    offer = Array.Empty<Action>();
                    run();
                    return null;
                }

                case "open-folder":
                {
                    string kind = ArgStr(0);
                    string folder = kind == "logs" ? LocalStore.DirectoryFor("logs") : kind == "charts" ? MusicLibrary.Pack
                        : cart.Valid ? cart.PackagePath : LauncherPaths.DistRoot;
                    if (kind == "charts") Directory.CreateDirectory(folder);
                    OpenFolder(folder);
                    return null;
                }

                case "random-card":
                    return LauncherSystemTools.GenerateRandomCard();

                case "account-get":
                    return BuildAccount();

                case "account-set":
                {
                    if (game != null || launching) return new { ok = false, error = "先退出游戏，再改账号。" };
                    var d = ArgDict(0);
                    string server = Field(d, "server"), aimeDb = Field(d, "aimeDb"), key = Field(d, "keychip");
                    if (key.Length != 0 && !LauncherSystemTools.IsValidKeychip(key)) return new { ok = false, error = BadKeychip };
                    Save(c => ChannelProfiles.UpdateAccount(c.Network, server, aimeDb, key));
                    _ = ReachAsync();
                    return new { ok = true };
                }

                case "profile-select":
                {
                    if (game != null || launching) return new { ok = false, error = "先退出游戏，再切换渠道。" };
                    string pid = ArgStr(0);
                    if (pid != "online" && pid != "offline" && ChannelProfiles.Find(cfg.Network, pid) == null)
                        return new { ok = false, error = "找不到这个渠道。" };
                    Save(c => ChannelProfiles.Select(c.Network, pid));
                    _ = ReachAsync();
                    return new { ok = true };
                }

                case "profile-save":
                {
                    if (game != null || launching) return new { ok = false, error = "先退出游戏，再添加渠道。" };
                    var d = ArgDict(0);
                    string name = Field(d, "name"), server = Field(d, "server"), aimeDb = Field(d, "aimeDb"), key = Field(d, "keychip");
                    if (name.Length == 0 || server.Length == 0) return new { ok = false, error = "渠道的名称和服务器都要填。" };
                    if (key.Length != 0 && !LauncherSystemTools.IsValidKeychip(key)) return new { ok = false, error = BadKeychip };
                    Save(c =>
                    {
                        if (c.Network.Profiles == null) c.Network.Profiles = new List<AmeChannelProfile>();
                        string id = "ch-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                        c.Network.Profiles.Add(new AmeChannelProfile
                        {
                            Id = id, Name = name, Mode = "online", Server = server,
                            AimeDb = aimeDb.Length == 0 ? ChannelProfiles.CardServer(server) : aimeDb, Keychip = key.Length == 0 ? null : key
                        });
                        ChannelProfiles.Select(c.Network, id);
                    });
                    _ = ReachAsync();
                    return new { ok = true };
                }

                case "profile-delete":
                {
                    if (game != null || launching) return new { ok = false, error = "先退出游戏，再删除渠道。" };
                    string pid = ArgStr(0);
                    if (ChannelProfiles.Find(cfg.Network, pid) == null) return new { ok = false, error = "这个渠道已经不在了。" };
                    Save(c => ChannelProfiles.Remove(c.Network, pid));
                    _ = ReachAsync();
                    return new { ok = true };
                }

                case "network-heal":
                    await ReachAsync();
                    return NetworkChip();

                case "kill-stale-game":
                {
                    if (game != null || launching) return new { killed = 0 };
                    int killed = await Task.Run(() => LauncherSystemTools.KillStaleGames());
                    PushState();
                    return new { killed };
                }

                case "pick":
                {
                    string pkind = ArgStr(0);
                    if (pkind == "dir")
                    {
                        using (var dlg = new FolderBrowserDialog { Description = "选择放着 Package 或 Sinmai.exe 的游戏文件夹", ShowNewFolderButton = false })
                        {
                            if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                            await HandlePickedGameDir(dlg.SelectedPath);
                        }
                    }
                    else
                    {
                        using (var dlg = new OpenFileDialog
                        {
                            Title = "选择自制谱压缩包、谱面文件、成绩表或 .amemod 插件",
                            Filter = "支持的文件 (*.zip;*.amemod;*.csv;Music.xml;maidata.txt)|*.zip;*.amemod;*.csv;Music.xml;maidata.txt|所有文件 (*.*)|*.*",
                            Multiselect = true
                        })
                        {
                            if (dlg.ShowDialog(this) == DialogResult.OK)
                                await HandleIncomingPaths(dlg.FileNames, "");
                        }
                    }
                    return null;
                }

                case "setup-cancel":
                    // Back to the first page. The drive of the last folder may be there again.
                    pending = null;
                    setupNeedAccount = false;
                    if (!cart.Valid && ReloadConfig() && cart.Valid) _ = ScanLibraryAsync();
                    PushState();
                    return null;

                case "setup-run":
                    if (pending == null) return null;
                    pending = TopologyProbe.InspectCartridge(pending.PackagePath);
                    if (!pending.Valid) PushJine("这个文件夹里已经找不到游戏了，请重新选。");
                    else
                    {
                        string root = pending.PackagePath;
                        Seat(pending);
                        // Another folder for a launcher that is already set up asks for nothing more.
                        setupNeedAccount = !LauncherSystemTools.IsValidKeychip(cfg.Network.Keychip) || PlayerCareer.ActiveCode(cfg).Length == 0;
                        Save(c => c.CartridgePath = root, push: false);
                        _ = ScanLibraryAsync();
                    }
                    pending = null;
                    PushState();
                    return null;

                case "setup-finish":
                {
                    var d = ArgDict(0);
                    if (d != null)
                    {
                        string server = Field(d, "server"), aimeDb = Field(d, "aimeDb"), key = Field(d, "keychip"), card = CardWallet.Digits(Field(d, "card"));
                        if (key.Length != 0 && !LauncherSystemTools.IsValidKeychip(key)) return new { ok = false, error = BadKeychip };
                        if (Field(d, "card").Length != 0 && !LauncherSystemTools.IsValidCard(card)) return new { ok = false, error = BadCard };
                        Save(c =>
                        {
                            ChannelProfiles.UpdateAccount(c.Network, server, aimeDb, key);
                            if (card.Length != 0) UseCard(c, "Main", card);
                        }, push: false);
                        _ = ReachAsync();
                    }
                    setupNeedAccount = false;
                    PushState();
                    return new { ok = true };
                }

                case "drop":
                {
                    string hint = ArgStr(0);
                    var paths = (additionalObjects ?? Array.Empty<object>()).OfType<CoreWebView2File>().Select(f => f.Path).Where(p => !string.IsNullOrEmpty(p)).ToArray();
                    if (paths.Length == 0)
                    {
                        PushJine("请直接从资源管理器里拖文件或文件夹进来。");
                        return null;
                    }
                    await HandleIncomingPaths(paths, hint);
                    return null;
                }

                case "chart-add":
                    using (var dlg = new FolderBrowserDialog { Description = "选择放着 maidata.txt 或 Music.xml 的谱面文件夹", ShowNewFolderButton = false })
                    {
                        if (dlg.ShowDialog(this) == DialogResult.OK)
                            await ImportChartsAsync(new[] { dlg.SelectedPath });
                    }
                    return null;

                case "chart-delete":
                {
                    if (importing || launching) { PushJine("等游戏退出或当前任务完成后再删。"); return null; }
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
                    bool on = args.Length > 1 && args[1] is bool b && b;
                    if (ArgStr(0) != MusicLibrary.OwnCode) throw new InvalidOperationException("只有我的谱库可以开关。");
                    Directory.CreateDirectory(MusicLibrary.Root);
                    string flag = Path.Combine(MusicLibrary.Root, "disabled");
                    if (on) File.Delete(flag); else File.WriteAllText(flag, "1");
                    cachedPackDtos = OnlineChartsService.BuildPackSummaries(library);
                    PushLibrary();
                    PushJine((on ? "我的谱库已启用" : "我的谱库已停用，谱面都还在") + "，下次启动游戏生效。");
                    return null;
                }

                case "chart-online-list":
                    return await OnlineChartsService.FetchListAsync(ArgDict(0));

                case "chart-online-thumb":
                    return await OnlineChartsService.FetchThumbAsync(ArgStr(0));

                case "chart-online-import":
                {
                    if (importing || launching) return new { ok = false, error = "等游戏退出或当前任务完成后再导入。" };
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
                    pulseTimer.Stop();
                    return null;

                case "controller-get":
                    return BuildController();

                case "controller-set":
                {
                    string key = ArgStr(0);
                    object val = args.Length > 1 ? args[1] : null;
                    bool on = val is bool flag && flag;
                    Save(c =>
                    {
                        switch (key)
                        {
                            case "singlePlayer": c.Display.SinglePlayer = on; break;
                            case "ledOn": c.Pulse.LedSync = on; break;
                            case "judgeA": c.Timing.AdjustOffsetFrames = ClampFloat(val, -10f, 10f); break;
                            case "judgeB": c.Timing.JudgeOffsetFrames = ClampFloat(val, -10f, 10f); break;
                            case "fn1": c.Pulse.Fn1Action = val?.ToString() ?? "none"; break;
                            case "fn2": c.Pulse.Fn2Action = val?.ToString() ?? "none"; break;
                            case "fn3": c.Pulse.Fn3Action = val?.ToString() ?? "none"; break;
                            default: throw new InvalidOperationException("未知的设置：" + key);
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
                    return LauncherSystemTools.DriverTool(cfg);

                case "vendor-tool-pick":
                    using (var dlg = new OpenFileDialog { Title = "选择手台厂商的调参或驱动程序 (.exe)", Filter = "程序 (*.exe)|*.exe" })
                        if (dlg.ShowDialog(this) == DialogResult.OK) Save(c => c.Pulse.DriverToolPath = dlg.FileName);
                    return LauncherSystemTools.DriverTool(cfg);

                case "vendor-tool-open":
                {
                    string tool = LauncherSystemTools.DriverTool(cfg).path;
                    if (tool != null) Process.Start(new ProcessStartInfo(tool) { WorkingDirectory = Path.GetDirectoryName(tool), UseShellExecute = true })?.Dispose();
                    return null;
                }

                case "vendor-tool-close":
                {
                    string tool = LauncherSystemTools.DriverTool(cfg).path;
                    if (tool != null)
                        await Task.Run(() =>
                        {
                            foreach (var p in LauncherSystemTools.Processes(tool))
                                using (p)
                                    try { p.CloseMainWindow(); if (!p.WaitForExit(1500)) p.Kill(); }
                                    catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }
                        });
                    return LauncherSystemTools.DriverTool(cfg);
                }

                case "vendor-tool-folder":
                {
                    string tool = LauncherSystemTools.DriverTool(cfg).path;
                    if (tool != null) OpenFolder(Path.GetDirectoryName(tool));
                    return null;
                }

                case "vendor-tool-update":
                    using (var dlg = new OpenFileDialog { Title = "选择手台驱动压缩包 (.zip)", Filter = "ZIP 压缩包 (*.zip)|*.zip" })
                        if (dlg.ShowDialog(this) == DialogResult.OK) await InstallDriverZipAsync(dlg.FileName);
                    return LauncherSystemTools.DriverTool(cfg);

                case "settings-set":
                {
                    var d = ArgDict(0);
                    if (d == null) return null;
                    Save(c =>
                    {
                        if (d.TryGetValue("boost", out var bv) && bv is bool boost) c.Display.RtBoost = boost;
                        if (d.TryGetValue("exclusive", out var av) && av is bool alone)
                        {
                            c.Audio.Mode = null;
                            c.Audio.ExclusiveWasapi = alone;
                        }
                        if (d.TryGetValue("window", out var wv))
                        {
                            string way = wv?.ToString();
                            if (way != "fill" && way != "window" && way != "keep") throw new InvalidOperationException("未知的呈现模式。");
                            c.Display.ExoskeletonV6 = true;
                            c.Display.Singularity = way == "fill";
                            c.Display.Pacer = way == "fill" ? null : way == "keep" ? "native" : "waitable";
                        }
                        if (d.TryGetValue("monitor", out var mv))
                        {
                            bool auto = mv?.ToString() == "auto";
                            var screen = auto ? TopologyProbe.Best(topology) : topology?.Monitors.FirstOrDefault(m => m.Index.ToString() == mv?.ToString());
                            if (screen == null) throw new InvalidOperationException("这块屏幕没有接上。");
                            UseScreen(c.Display, screen, auto);
                        }
                    });
                    return null;
                }

                case "flash-display":
                {
                    if (topology == null) TakeMachine(TopologyProbe.Probe());
                    var used = TopologyProbe.Pick(cfg.Display, topology);
                    var target = topology.Monitors.FirstOrDefault(m => m.Index.ToString() == ArgStr(0)) ?? used;
                    MonitorFlash.ShowOn(target, target == used ? "舞萌会显示在这块屏幕上" : "没有选这块屏幕");
                    return null;
                }

                case "reset-display":
                    await RefreshMachineAsync();
                    if (TopologyProbe.Best(topology) == null) { PushJine("没有找到屏幕。"); return null; }
                    Save(c =>
                    {
                        UseScreen(c.Display, TopologyProbe.Best(topology), true);
                        c.Display.ExoskeletonV6 = c.Display.Singularity = true;
                        c.Display.Pacer = null;
                    });
                    PushJine("已改回自动。" + ScreenNote());
                    return null;

                case "sinmod-config-get":
                    return BuildPlaySettings();

                case "sinmod-config-set":
                {
                    var patch = ArgDict(0);
                    if (patch == null) return null;
                    foreach (string name in patch.Keys)
                        if (Array.IndexOf(PlayKeys, name) < 0) throw new InvalidOperationException("未知的设置：" + name);
                    Save(c =>
                    {
                        void Take(string name, Action<bool> set) { if (patch.TryGetValue(name, out var v) && v is bool on) set(on); }
                        // ame-hud keeps a value of its own that would win over the one set here.
                        void Hud(string option) { if (c.Mods.TryGetValue("ame-hud", out var own)) own?.Remove(option); }
                        Take("unlockAll", on => c.Gameplay.UnlockAll = c.Gameplay.UtageRatingUnlock = on);
                        Take("inifTicket", on => c.Gameplay.InifTicket = on);
                        Take("infiniteFreedom", on => c.Gameplay.InfiniteFreedomTime = on);
                        Take("scoreAutoSave", on => c.Gameplay.ScoreAutoSave = on);
                        Take("scoreCarryOver", on => c.Gameplay.ScoreCarryOver = on);
                        Take("offlineScores", on => c.Gameplay.OfflineScores = on);
                        Take("syncPortal", on =>
                        {
                            c.Display.SingularityQueueAhead = on;
                            if (on) c.Display.SingularityTearing = null;
                        });
                        Take("showDecimal", on => c.Gameplay.LevelDecimal = on);
                        Take("timingDisplay", on => { c.Visuals.TimingBar = on; Hud("timingBar"); });
                        Take("centerReticle", on => { c.Visuals.CenterReticle = on; Hud("centerReticle"); });
                        Take("disableMask", on => { c.Visuals.DisableMask = on; Hud("disableMask"); });
                        Take("statusHudStart", on => c.Visuals.StatusStrip = on);
                        if (patch.TryGetValue("touchOffsetMs", out var offset) && offset != null) c.Timing.TouchOffsetMs = ClampFloat(offset, -200f, 200f);
                    });
                    return BuildPlaySettings();
                }

                case "card-add":
                {
                    var d = ArgDict(0);
                    string code = CardWallet.Digits(Field(d, "code")), name = Field(d, "name"), shown = "";
                    if (!LauncherSystemTools.IsValidCard(code)) return new { ok = false, error = BadCard };
                    bool known = cfg.Aime.Cards.Any(c => c != null && CardWallet.Digits(c.AccessCode) == code);
                    Save(c => shown = UseCard(c, name, code));
                    return new { ok = true, name = shown, known };
                }

                case "card-use":
                {
                    string code = ArgStr(0);
                    Save(c =>
                    {
                        if (c.Aime.Cards.Any(x => x != null && CardWallet.Digits(x.AccessCode) == code)) UseCard(c, "", code);
                    });
                    return null;
                }

                case "card-delete":
                {
                    string code = ArgStr(0);
                    Save(c =>
                    {
                        string active = PlayerCareer.ActiveCode(c);
                        c.Aime.Cards.RemoveAll(x => x == null || CardWallet.Digits(x.AccessCode) == code);
                        if (active != code) return;
                        // The kernel swipes the first card when the named one is gone. Say so in the file as well.
                        c.Aime.ActiveCard = c.Aime.Cards.FirstOrDefault(x => CardWallet.IsCode(x.AccessCode))?.Name ?? "";
                    });
                    return null;
                }

                case "plugin-toggle":
                {
                    if (args.Length < 2 || !(args[1] is bool enabled))
                        return new { ok = false, message = "缺少启停状态。" };
                    // A game that runs takes the change by itself; only while it is being started the answer would be a guess.
                    if (importing || launching && game == null || !ReloadConfig())
                        return new { ok = false, message = "正在启动或安装，等一下再改。" };
                    bool applied = ModVault.SetEnabled(cfg, ArgStr(0), enabled, game != null, out string message);
                    configStamp = ConfigStamp();
                    PushState();
                    return new { ok = applied, message };
                }

                case "mod-add":
                    using (var dlg = new OpenFileDialog { Title = "选择插件包 (.amemod)", Filter = "AME 插件包 (*.amemod)|*.amemod" })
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
                {
                    var lines = PlaybackReport.Load();
                    PushJine(lines.Length == 0 ? "还没有游玩记录。打完一局退出后就有了。" : string.Join("\n", lines));
                    return null;
                }

                case "expert-diagnose":
                    PushJine(await CheckUpAsync());
                    return null;

                case "start":
                    if (!launching && game == null) _ = LaunchGameAsync();
                    return null;

                case "focus":
                    await FocusRunningGameAsync();
                    return null;

                case "card-swipe":
                {
                    if (!ReloadConfig()) return null;
                    string code = PlayerCareer.ActiveCode(cfg);
                    if (code.Length == 0) PushJine("卡包里还没有卡。", ("去加一张", () => Push("open", "settings")));
                    else PushJine(PulseHost.InjectAimeCardTap(code) ? $"已发送刷卡：{ScoreDesk.CardName(cfg)}。游戏停在登录界面时会认这张卡。" : "没能发出刷卡，读卡通道没有打开。");
                    return null;
                }

                case "stop":
                    await StopGameAsync();
                    return null;

                case "scores":
                case "scores-folder":
                case "scores-export":
                case "scores-import":
                case "scores-claim":
                case "scores-undo":
                case "scores-not-mine":
                    return await ScoreRpc(ch, args);
            }
            throw new InvalidOperationException("未知的操作：" + ch);
        }

        private const string BadKeychip = "Keychip 是 8 到 31 位的字母、数字和横线。";
        private const string BadCard = "卡号是 20 位数字。";

        private static readonly string[] PlayKeys =
        {
            "unlockAll", "inifTicket", "infiniteFreedom", "scoreAutoSave", "scoreCarryOver", "offlineScores", "syncPortal", "showDecimal",
            "timingDisplay", "centerReticle", "disableMask", "statusHudStart", "touchOffsetMs"
        };

        private static string Field(IDictionary<string, object> d, string name) =>
            d != null && d.TryGetValue(name, out var value) ? value?.ToString().Trim() ?? "" : "";

        /// <summary>
        /// Makes a card the active one, adding it first when the wallet does not have this number. The number is the
        /// card: a name that is taken gets a new card beside the old one, never a new number for it.
        /// </summary>
        /// <returns>The name the card goes by.</returns>
        private static string UseCard(AmeConfig c, string name, string code)
        {
            var card = c.Aime.Cards.FirstOrDefault(x => x != null && CardWallet.Digits(x.AccessCode) == code);
            if (card == null)
            {
                card = new AmeCard { Name = name, AccessCode = code };
                c.Aime.Cards.Add(card);
            }
            // The active card is remembered by name, so it needs one no other card has.
            card.Name = CardWallet.FreeName(card.Name, code, PlayerCareer.Wallet(c));
            return c.Aime.ActiveCard = card.Name;
        }

        private static void UseScreen(AmeDisplay d, MonitorInfoDto screen, bool automatic)
        {
            d.TargetDisplay = automatic ? "" : screen.DeviceName;
            d.MonitorIndex = screen.Index;
            d.Width = screen.Width;
            d.Height = screen.Height;
        }

        private static float ClampFloat(object raw, float min, float max)
        {
            if (raw == null) return 0f;
            float v = Convert.ToSingle(raw, System.Globalization.CultureInfo.InvariantCulture);
            return Math.Max(min, Math.Min(max, v));
        }

        /// <summary>Asks both servers. A quiet check keeps showing the last answer until there is a new one.</summary>
        private async Task ReachAsync(bool quiet = false)
        {
            int revision = ++reachRevision;
            var network = cfg.Network;
            reachAt = DateTime.UtcNow;
            if (!quiet)
            {
                reach = null;
                Push("checks", BuildChecks());
            }
            var times = await ConciergeService.ReachAsync(network);
            if (revision != reachRevision) return;
            reach = times;
            Push("checks", BuildChecks());
        }

        /// <summary>The first start with the score book: earlier saves are taken in once.</summary>
        private async Task StartBookAsync()
        {
            var settings = cfg;
            string package = cart.PackagePath;
            try
            {
                string taken = await Task.Run(() => PlayerCareer.Start(package, settings));
                if (taken == null) return;
                LauncherLog.Write("[scores] " + taken);
                await PushScoresAsync();
            }
            catch (Exception ex) { LauncherLog.Write("[scores] " + ex); }
        }

        private async Task HandlePickedGameDir(string folder)
        {
            if (importing || launching) { PushJine("等游戏退出或当前任务完成后再换游戏文件夹。"); return; }
            var inspected = TopologyProbe.InspectCartridge(folder);
            if (!inspected.Valid)
            {
                PushJine("这里没有找到 Sinmai.exe。请选放着 Package 的游戏文件夹，或者直接选 Package。");
                return;
            }
            if (!cart.Valid)
            {
                pending = inspected;
                PushState();
                return;
            }
            Seat(inspected);
            Save(c => c.CartridgePath = inspected.PackagePath);
            PushJine("游戏文件夹换成了 " + inspected.PackagePath);
            await ScanLibraryAsync();
        }

        private async Task HandleIncomingPaths(string[] paths, string hint)
        {
            if (paths == null || paths.Length == 0) return;
            if (hint == "vendor-tool") { await InstallDriverZipAsync(paths[0]); return; }
            string kind = paths.Length == 1 ? Path.GetExtension(paths[0]).ToLowerInvariant() : "";
            bool folder = paths.Length == 1 && Directory.Exists(paths[0]);
            if (kind == ".amemod" || folder && File.Exists(Path.Combine(paths[0], "plugin.json"))) await InstallModPackageAsync(paths[0]);
            else if (kind == ".csv") await ImportScoresAsync(paths[0]);
            else if (folder && TopologyProbe.ResolvePackageDir(paths[0]) != null) await HandlePickedGameDir(paths[0]);
            else await ImportChartsAsync(paths);
        }

        private async Task InstallDriverZipAsync(string zip)
        {
            if (!File.Exists(zip) || !zip.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                PushJine("只能解压 .zip。别的格式先自己解开，再点「选 .exe」。");
                return;
            }
            string folder = LauncherSystemTools.DriverFolder, temp = folder + ".new-" + Guid.NewGuid().ToString("N");
            SetBusy("正在解压驱动工具…");
            try
            {
                string tool = await Task.Run(() =>
                {
                    Directory.CreateDirectory(temp);
                    ZipFile.ExtractToDirectory(zip, temp);
                    string found = LauncherSystemTools.MainProgram(temp);
                    if (found == null) return null;
                    if (Directory.Exists(folder)) Directory.Delete(folder, true);
                    Directory.Move(temp, folder);
                    return folder + found.Substring(temp.Length);
                });
                if (tool == null) { PushJine("这个压缩包里没有 .exe，原来的工具没有动。"); return; }
                Save(c => c.Pulse.DriverToolPath = tool);
                PushJine("驱动工具换成了 " + Path.GetFileName(tool) + "。");
            }
            catch (Exception ex) { PushJine("没有解压成功：" + ex.Message); }
            finally
            {
                SetBusy(null);
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
                catch (Exception ex) when (LocalStore.Recoverable(ex)) { }
            }
        }

        private async Task InstallModPackageAsync(string pkgPath)
        {
            if (importing || launching) { PushJine("等游戏退出或当前任务完成后再装插件。"); return; }
            if (MessageBox.Show(this, "插件会在游戏里运行它自己的代码，只装信得过的：\n\n" + pkgPath + "\n\n安装吗？",
                "安装插件", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;

            importing = true;
            SetBusy("正在检查并安装插件…");
            try
            {
                var next = ConfigStore.FromJson(ConfigStore.ToJson(cfg));
                PushJine(await Task.Run(() => ModVault.Install(pkgPath, next)));
            }
            finally
            {
                importing = false;
                SetBusy(null);
                ReloadConfig();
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
                    var packs = OnlineChartsService.BuildPackSummaries(lib);
                    return (lib, charts, packs);
                });
                if (token != generation) return;
                library = result.lib;
                songs = library.Songs.GroupBy(s => s.id).ToDictionary(g => g.Key, g => g.First());
                cachedChartDtos = result.charts;
                cachedPackDtos = result.packs;
                PushLibrary();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                if (token != generation) return;
                PushJine("有曲包读不出来，请检查磁盘有没有接好。");
            }
            finally
            {
                if (token == generation) scanning = false;
            }
        }

        /// <summary>The songs change only with a scan, so they do not travel with every state.</summary>
        private void PushLibrary() => Push("library", new { ready = library != null, charts = cachedChartDtos, packs = cachedPackDtos, issues = library?.Issues.ToArray() ?? Array.Empty<string>() });

        private async Task ImportChartsAsync(string[] paths)
        {
            if (!cart.Valid) { PushJine("先选好游戏文件夹，再导入谱面。"); return; }
            if (importing || launching) { PushJine("等游戏退出或当前任务完成后再导入。"); return; }
            importing = true;
            generation++;
            SetBusy("正在导入谱面…");
            try
            {
                string pkg = cart.PackagePath;
                var report = new Progress<string>(s => { if (importing) SetBusy(s); });
                string result = await Task.Run(() =>
                    new ChartImport(pkg, MusicLibrary.Scan(pkg), ((IProgress<string>)report).Report).Run(paths));
                SetBusy(null);
                PushJine(result);
            }
            catch (Exception ex)
            {
                SetBusy(null);
                PushJine("没有导入成功：" + ex.Message);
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
            if (hwnd == IntPtr.Zero) { PushJine("游戏窗口还没出来，等一下。"); return; }
            ActivateWindow(hwnd);
            await Task.Delay(120);
            if (game == null || game.Id != pid || game.HasExited) return;
            if (IsGameForeground(pid)) WindowState = FormWindowState.Minimized;
            else PushJine("没能切到游戏，请按 Alt + Tab 换过去。");
        }

        private async Task StopGameAsync()
        {
            var ending = game;
            if (ending == null || stopping) return;
            stopping = true;
            try
            {
                if (ending.CloseMainWindow()) await Task.Run(() => ending.WaitForExit(6000));
                if (!ending.HasExited) ending.Kill();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }
        }

        private async Task LaunchGameAsync()
        {
            if (!cart.Valid || topology?.KernelReady != true)
            {
                PushJine(!cart.Valid ? "还没有选好游戏文件夹。" : "缺少游戏运行组件，请重新安装启动器。");
                return;
            }
            if (ConciergeService.CountProcesses("Sinmai") > 0)
            {
                PushJine("已经有一个 Sinmai 在运行。先退出它，或者点「结束残留进程」。");
                PushState();
                return;
            }

            pulseTimer.Stop();
            var originalState = WindowState;
            launching = true;
            stopping = false;
            stageText = "正在准备…";
            ++machineRevision;
            PushState();

            try
            {
                TakeMachine(TopologyProbe.Probe());
                var selected = TopologyProbe.Pick(cfg.Display, topology);
                if (selected != null && !string.IsNullOrEmpty(cfg.Display.TargetDisplay) &&
                    !string.Equals(selected.DeviceName, cfg.Display.TargetDisplay, StringComparison.OrdinalIgnoreCase))
                    PushJine($"选的屏幕没接上，这次用屏幕 {selected.Index}。");

                PulseHost.ReleaseHardwareForGame();
                var session = ConfigStore.FromJson(ConfigStore.ToJson(cfg));
                var duration = Stopwatch.StartNew();

                var start = await Task.Run(() => AmeInjector.LaunchCartridge(session, topology));
                if (start.CanSkipCharts)
                {
                    if (!DirectPlay.AskSkip(this, start)) { PushJine("没有启动，谱库没有动。"); return; }
                    start = await Task.Run(() => AmeInjector.LaunchSession(session, topology, false));
                }
                if (!start.Ok) { PushJine("没有启动成功：" + start.Message); return; }

                try { game = Process.GetProcessById(start.Pid); } catch (ArgumentException) { }
                stageText = "运行中";
                live = new RunningMods(Path.Combine(LauncherPaths.LogsDir, "ame_runtime.log"));
                gameTimer.Start();
                PushState();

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
                        if (!handedOff && !wait.IsCompleted) Push("stage", stageText = "在后台运行");
                    }
                    exited = await wait;
                }

                duration.Stop();
                game?.Dispose();
                game = null;

                var report = await Task.Run(() => ConciergeService.BuildDepartureReceipt(session, code, duration.Elapsed));
                report.Playback.Save();

                if (!report.DisplayRestored) PushJine("屏幕方向还没有恢复，请看一下显示器。");
                else if (!stopping && (!exited || code != 0)) PushJine($"游戏意外退出（0x{code:X8}）。", ("打开日志", () => OpenFolder(LauncherPaths.LogsDir)));
                else if (!string.IsNullOrEmpty(report.Playback.Warning)) PushJine(report.Playback.Warning);
            }
            catch (Exception ex)
            {
                LauncherLog.Write("[launch] " + ex);
                PushJine("启动时出错：" + ex.Message);
            }
            finally
            {
                game?.Dispose();
                game = null;
                gameTimer.Stop();
                live = null;
                PulseHost.NotifyGameExited();
                launching = stopping = false;
                if (WindowState == FormWindowState.Minimized) WindowState = originalState;
                ReloadConfig();
                try
                {
                    PulseHost.SyncRulesToKernel(cfg.Pulse);
                    TakeMachine(TopologyProbe.Probe());
                }
                catch (Exception ex) { LauncherLog.Write("[devices] " + ex); }
                PushState();
                Push("config", null);
                await PushScoresAsync();
                if (library == null && !scanning) await ScanLibraryAsync();
            }
        }
    }
}
