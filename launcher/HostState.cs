using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Ports;
using System.Linq;
using System.Threading.Tasks;
using Ame.Packages;

namespace AmeLauncher
{
    // What the pages show. Each value is read from the settings, the machine or the running game at that moment.
    // Where the machine will do something else than was asked for, the text says what it will do.
    public sealed partial class MainForm
    {
        private sealed class Chip
        {
            public string state { get; }   // ok | warn | bad | wait | none
            public string text { get; }
            internal Chip(string state, string text) { this.state = state; this.text = text; }
        }

        private bool Offline => ChannelProfiles.Offline(cfg.Network);

        // ---- the four chips on the first page

        private object BuildChecks() => new
        {
            controller = PadChip(), touch = TouchChip(), network = NetworkChip(), audio = SoundChip(),
            leftover = !launching && game == null && ConciergeService.CountProcesses("Sinmai") != 0
        };

        private Chip PadChip() => controller.Length == 0
            ? new Chip("none", "没有检测到手台，可以用键盘玩。") : new Chip("ok", "手台已连接：" + controller + "。");

        private Chip TouchChip()
        {
            if (controller == "Maimoller" || controller == "ADX") return new Chip("ok", controller + " 的触屏和按键走同一条 USB 线。");
            string port = (cfg.Pulse.SerialTouchPort ?? "").Trim();
            if (port.Length != 0)
                return SerialPort.GetPortNames().Contains(port, StringComparer.OrdinalIgnoreCase)
                    ? new Chip("ok", "串口触屏：" + port + "。") : new Chip("warn", "串口触屏 " + port + " 没有接上。");
            return new Chip("none", "没有手台触屏。" + (cfg.Pulse.PolarTouch ? "用触摸屏也能点。" : ""));
        }

        private Chip NetworkChip()
        {
            var n = cfg.Network;
            if (Offline) return new Chip("none", "离线渠道：只能游客游玩，成绩记在本机。");
            if (reach == null) return new Chip("wait", "正在连接 " + n.Server + "…");
            if (reach[0] < 0) return new Chip("bad", "连不上 " + n.Server + "。现在进游戏只能当游客，成绩会记在本机。");
            if (reach[1] < 0) return new Chip("warn", $"{n.Server} 能连上，刷卡服务器 {n.AimeDb} 连不上，暂时刷不了卡。");
            return new Chip("ok", $"{n.Server} · {reach[0]} ms，刷卡服务器 · {reach[1]} ms。");
        }

        private Chip SoundChip()
        {
            var output = topology?.Output;
            if (output == null || string.IsNullOrEmpty(output.name)) return new Chip("bad", "没有找到播放设备，游戏会没有声音。");
            return output.bluetooth ? new Chip("warn", output.name + " 是蓝牙设备，声音会慢一截，打歌请换有线的。")
                : new Chip("ok", output.name + "，" + SoundNote() + "。");
        }

        private string SoundNote()
        {
            string buffer = Math.Max(3, Math.Min(20, cfg.Audio.BufferMs)) + " ms 缓冲";   // the kernel's own limits
            switch (cfg.Audio.SessionFormat(topology))
            {
                case "off": return "由游戏自己输出（ame.json 里 audio.mode 是 off）";
                case "native8": return "独占播放，8 声道，请求 " + buffer;
                case "shared":
                    return topology?.Output?.bluetooth == true ? "蓝牙设备只能共享播放"
                        : cfg.Audio.Exclusive ? "这个设备不支持独占，会用共享播放" : "共享播放，别的程序也能出声";
                default: return "独占播放，双声道，请求 " + buffer;
            }
        }

        // ---- screen

        private object BuildSettings()
        {
            var d = cfg.Display;
            return new
            {
                monitor = string.IsNullOrWhiteSpace(d.TargetDisplay) ? "auto" : ChosenScreen()?.Index.ToString() ?? "missing",
                window = WindowMode(),
                windowNote = ScreenNote(),
                early = TopologyProbe.Plan(d, topology) == "singularity",
                boost = d.RtBoost != false,
                exclusive = cfg.Audio.Exclusive,
                soundNote = SoundNote(),
            };
        }

        // How the picture is asked for: straight to the panel, in a window, left to the game, or by a pacer set by hand.
        private string WindowMode()
        {
            var d = cfg.Display;
            string pacer = (d.Pacer ?? "").Trim().ToLowerInvariant();
            return !d.ExoskeletonV6 || pacer == "native" ? "keep" : pacer == "vblank" || pacer == "scanline" ? "custom"
                : pacer == "waitable" || !d.Singularity ? "window" : "fill";
        }

        private MonitorInfoDto ChosenScreen() => topology?.Monitors.FirstOrDefault(m =>
            string.Equals(m.DeviceName, cfg.Display.TargetDisplay, StringComparison.OrdinalIgnoreCase));

        private string ScreenNote()
        {
            string window = WindowMode(), plan = TopologyProbe.Plan(cfg.Display, topology);
            bool missing = !string.IsNullOrWhiteSpace(cfg.Display.TargetDisplay) && ChosenScreen() == null;
            var used = TopologyProbe.Pick(cfg.Display, topology);
            if (used == null) return "没有选屏幕，游戏会开成普通窗口。";
            string screen = $"屏幕 {used.Index}（{used.Width}×{used.Height}，{used.Hz} Hz）";
            if (plan == "singularity") return "会直接输出到" + screen + "。";
            string how = plan == "native" ? "由游戏自己输出" : window == "custom" ? "按 ame.json 里的 pacer = " + plan + " 输出" : "用无边框窗口";
            string why = missing ? "选的屏幕没接上，这次" : window != "fill" ? "" :
                !used.IsPortrait ? "这块不是竖屏，这次" :
                used.Hz != 59 && used.Hz != 60 ? "竖屏直出只支持 60 Hz，这次" :
                used.Orientation != 1 && used.Orientation != 3 ? "这块屏幕没有旋转过，不需要直出，这次" :
                "屏幕的顺序变了，点「重置」可以重新认，这次";
            return $"{why}会在{screen}上{how}。";
        }

        // ---- channels

        private object BuildProfiles()
        {
            var n = cfg.Network;
            string main = n.PrimaryOnline?.Server ?? n.Server;
            var items = new List<object>
            {
                new { id = "online", name = "联网 · " + main, custom = false },
                new { id = "offline", name = "离线 · 成绩记在本机", custom = false },
            };
            foreach (var p in n.Profiles ?? new List<AmeChannelProfile>())
                if (!string.IsNullOrWhiteSpace(p?.Id))
                    items.Add(new
                    {
                        id = p.Id,
                        name = (string.IsNullOrWhiteSpace(p.Name) ? p.Id : p.Name) + " · " + (string.Equals(p.Mode, "offline", StringComparison.OrdinalIgnoreCase) ? "离线" : p.Server),
                        custom = true
                    });
            return new { activeId = ChannelProfiles.Find(n, n.ActiveProfile)?.Id ?? (Offline ? "offline" : "online"), items };
        }

        private object BuildAccount()
        {
            var n = cfg.Network;
            var custom = Offline ? null : ChannelProfiles.Find(n, n.ActiveProfile);
            return new
            {
                channel = custom == null ? "" : string.IsNullOrWhiteSpace(custom.Name) ? custom.Id : custom.Name,
                server = n.Server ?? "",
                aimeDb = n.AimeDb ?? "",
                keychip = n.Keychip ?? "",
                keychipShared = custom != null && string.IsNullOrWhiteSpace(custom.Keychip) && !string.IsNullOrWhiteSpace(n.Keychip),
                old = setupNeedAccount ? OldAccount() : null,
            };
        }

        private object OldAccount()
        {
            var old = ConciergeService.FromLegacy(cart.PackagePath);
            string card = old.Aime.Cards.FirstOrDefault()?.AccessCode ?? "", key = LauncherSystemTools.IsValidKeychip(old.Network.Keychip) ? old.Network.Keychip : "";
            return old.Network.Server.Length + card.Length + key.Length == 0 ? null
                : new { server = old.Network.Server, aimeDb = old.Network.AimeDb, keychip = key, card };
        }

        // ---- plugins

        private object[] BuildPlugins(PluginCatalog catalog)
        {
            var rows = catalog.All.Select(m =>
            {
                string note, state;
                bool on = live?.Ids?.Contains(m.Id) == true;
                if (live?.Ids == null) { state = m.Enabled && m.Problem != null ? "bad" : m.Enabled ? "ready" : "off"; note = m.Enabled ? m.Problem ?? "" : "已停用"; }
                else if (on) { state = m.Enabled ? "on" : "wait"; note = m.Enabled ? "运行中" : "回到菜单后停用"; }
                else if (!m.Enabled) { state = "off"; note = "已停用"; }
                else if (live.Failed.Contains(m.Id)) { state = "bad"; note = "这次没能启动，原因在日志里"; }
                else if (m.Problem != null) { state = "bad"; note = m.Problem; }
                else { state = "wait"; note = m.Spec.CanToggle ? "回到菜单后启用" : "下次启动游戏生效"; }
                return (object)new
                {
                    id = m.Id, name = string.IsNullOrWhiteSpace(m.Spec.Name) ? m.Id : m.Spec.Name,
                    version = (string.IsNullOrWhiteSpace(m.Spec.Version) ? "" : "v" + m.Spec.Version + " · ") + (m.Spec.Native ? "原生" : "兼容层"),
                    description = m.Spec.Description ?? "",
                    enabled = m.Enabled, hot = m.Spec.CanToggle, state, note
                };
            });
            // A folder whose manifest cannot be read is not loaded either.
            return rows.Concat(catalog.Errors.Select(e => (object)new { id = "", name = e, version = "", description = "", enabled = false, hot = false, state = "bad", note = "没有加载" })).ToArray();
        }

        // ---- the whole page

        private object BuildState()
        {
            var catalog = ModVault.Catalog(cfg);
            return new
            {
                setupDone = cart.Valid,
                lostRoot = cart.Valid ? "" : cfg.CartridgePath ?? "",
                pending = pending == null ? null : new { source = pending.PackagePath, version = AppInfo.Game(pending.PackagePath), packs = pending.OptionPackCount, loaders = pending.LegacyItems.Count },
                needAccount = setupNeedAccount,
                busy = string.IsNullOrEmpty(busyLabel) ? null : new { label = busyLabel, pct = busyPct },
                running = game != null || launching,
                started = game != null,
                stage = stageText,
                game = !cart.Valid ? null : new { version = AppInfo.Game(cart.PackagePath), root = cart.PackagePath, optionPacks = cart.OptionPackCount },
                player = !cart.Valid ? null : PlayerCareer.Read(cfg),
                profiles = BuildProfiles(),
                checks = BuildChecks(),
                plugins = BuildPlugins(catalog),
                displays = (topology?.Monitors ?? new List<MonitorInfoDto>())
                    .Select(m => new { n = m.Index, w = m.Width, h = m.Height, hz = m.Hz, primary = m.Primary }).ToArray(),
                settings = BuildSettings(),
                about = new
                {
                    release = AppInfo.Release, built = AppInfo.Built, kernel = AppInfo.Kernel,
                    mcp = $"\"{LauncherSystemTools.McpCommandPath}\" --mcp"
                },
            };
        }

        // ---- play settings

        // ame-hud draws these three, and its own saved value wins over the shared one.
        private static readonly string[] HudOptions = { "timingBar", "centerReticle", "disableMask" };

        private bool HudOption(string key, bool shared)
        {
            string own = cfg.Mods.TryGetValue("ame-hud", out var values) && values != null && values.TryGetValue(key, out string text) ? (text ?? "").Trim() : "";
            return own == "1" || own.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                (own != "0" && !own.Equals("false", StringComparison.OrdinalIgnoreCase) && shared);
        }

        private object BuildPlaySettings()
        {
            var g = cfg.Gameplay;
            var hud = ModVault.Catalog(cfg).All.FirstOrDefault(m => PackagePaths.Names.Equals(m.Id, "ame-hud"));
            string active = PlayerCareer.ActiveCode(cfg);
            var always = new List<string> { "不闭店" };
            if (g.WarningSkip) always.Add("跳过开机警告");
            if (g.InfiniteTime) always.Add("选歌不倒计时");
            if (g.QuickRetry) always.Add("按住 3·4·5·6 重开");
            if (g.FastTrackSkip) always.Add("按住 2·3·6·7 跳过这首");
            return new
            {
                unlockAll = g.UnlockAll,
                inifTicket = g.InifTicket,
                infiniteFreedom = g.InfiniteFreedomTime,
                syncPortal = cfg.Display.SingularityTearing != false && (cfg.Display.SingularityQueueAhead ?? !cfg.Display.SingularityTearing.HasValue),
                showDecimal = g.LevelDecimal,
                timingDisplay = HudOption("timingBar", cfg.Visuals.TimingBar),
                centerReticle = HudOption("centerReticle", cfg.Visuals.CenterReticle),
                disableMask = HudOption("disableMask", cfg.Visuals.DisableMask),
                statusHudStart = cfg.Visuals.StatusStrip,
                hudOn = hud?.Ready == true,
                touchOffsetMs = cfg.Timing.TouchOffsetMs,
                always = "一直开着：" + string.Join("、", always) + "。" + (g.QuickRetry || g.FastTrackSkip ? "两个按住的快捷要先在游戏里打开 TRACK SKIP。" : ""),
                cards = cfg.Aime.Cards.Where(c => c != null && CardWallet.IsCode(c.AccessCode)).Select(c =>
                {
                    string code = CardWallet.Digits(c.AccessCode);
                    return new { name = string.IsNullOrWhiteSpace(c.Name) ? "Card " + code.Substring(16) : c.Name, code, active = code == active };
                }).ToArray(),
            };
        }

        // ---- controller

        private object BuildController()
        {
            var actions = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("none", "交给游戏"),
                new KeyValuePair<string, string>("card.swipe", "刷当前的卡（登录界面）"),
                new KeyValuePair<string, string>("card.next", "换下一张卡"),
            };
            var pet = ModVault.Catalog(cfg).All.FirstOrDefault(m => PackagePaths.Names.Equals(m.Id, "maimai-pet"));
            if (pet != null) actions.Add(new KeyValuePair<string, string>("pet.toggle", "显示或收起桌宠" + (pet.Ready ? "" : "（桌宠没启用）")));
            var keys = new[] { cfg.Pulse.Fn1Action, cfg.Pulse.Fn2Action, cfg.Pulse.Fn3Action }.Select(a => string.IsNullOrWhiteSpace(a) ? "none" : a.Trim()).ToArray();
            foreach (string key in keys)
                if (actions.All(a => a.Key != key)) actions.Add(new KeyValuePair<string, string>(key, key + "（没有插件认识）"));
            return new
            {
                singlePlayer = cfg.Display.SinglePlayer,
                judgeA = cfg.Timing.AdjustOffsetFrames,
                judgeB = cfg.Timing.JudgeOffsetFrames,
                ledOn = cfg.Pulse.LedSync,
                fnActions = actions.Select(a => new { id = a.Key, label = a.Value }).ToArray(),
                fnKeys = keys,
            };
        }

        // ---- check-up

        private async Task<string> CheckUpAsync()
        {
            await RefreshMachineAsync();
            await ReachAsync();
            var usb = await Task.Run(() => LauncherSystemTools.QueryUsbSuspend());
            var lines = new List<string>();
            void Say(string state, string text) => lines.Add((state == "ok" ? "✓ " : state == "none" ? "－ " : state == "bad" ? "✕ " : "！ ") + text);
            void Show(Chip chip) => Say(chip.state, chip.text);

            if (!cart.Valid) Say("bad", "没有选好游戏目录。");
            else Say("ok", $"{AppInfo.Game(cart.PackagePath)}，{cart.OptionPackCount} 个扩展包" + (library == null ? "。" : $"，{library.Songs.Count} 首歌。"));
            if (cart.LegacyItems.Count != 0) Say("none", $"游戏目录里有 {cart.LegacyItems.Count} 个旧加载器的文件，从这里启动时不会加载。");
            Say(topology.KernelReady && ConciergeService.KernelComplete() ? "ok" : "bad", topology.KernelReady && ConciergeService.KernelComplete()
                ? $"运行组件齐全（内核 {AppInfo.Kernel}）。" : "运行组件缺失或版本不对，请重新安装启动器。");
            Show(NetworkChip());
            bool key = LauncherSystemTools.IsValidKeychip(cfg.Network.Keychip), card = PlayerCareer.ActiveCode(cfg).Length != 0;
            Say(key || Offline ? "ok" : "warn", key ? "Keychip 已填。" : Offline ? "离线不需要 Keychip。" : "Keychip 没填或格式不对，联网会被服务器拒绝。");
            Say(card ? "ok" : "warn", card ? $"当前的卡是「{ScoreDesk.CardName(cfg)}」。" : "卡包里还没有卡，只能当游客。");
            Show(PadChip());
            Show(TouchChip());
            if (controller.Length != 0 && usb != null && (usb.ac != 0 || usb.dc != 0)) Say("warn", "USB 选择性暂停开着，手台可能会断触。手台页可以一键关掉。");
            Say(WindowMode() == "fill" && TopologyProbe.Plan(cfg.Display, topology) != "singularity" ? "warn" : "ok", ScreenNote());
            Show(SoundChip());
            var catalog = ModVault.Catalog(cfg);
            var broken = catalog.All.Where(m => m.Enabled && m.Problem != null).Select(m => m.Id + "：" + m.Problem).Concat(catalog.Errors).ToList();
            if (broken.Count == 0) Say("ok", $"{catalog.All.Count(m => m.Enabled)} 个插件启用，{catalog.All.Count(m => !m.Enabled)} 个停用。");
            foreach (string problem in broken) Say("bad", "插件 " + problem);
            var scores = await Task.Run(() => ScoreDesk.Health(cfg));
            Say(scores.State, scores.Text);
            if (!launching && game == null && ConciergeService.CountProcesses("Sinmai") != 0) Say("warn", "还有一个 Sinmai 进程没退出，启动页可以结束它。");
            PushState();
            return string.Join("\n", lines);
        }
    }
}
