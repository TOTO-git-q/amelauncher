using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Ame.Packages;
using HarmonyLib;
using Api = Ame.Api;

namespace AmeRuntime.ModHost
{
    public sealed class DiscoveredPlugin
    {
        public AmePluginManifest Manifest { get; internal set; }
        public string PluginDir { get; internal set; }
        public string DllPath { get; internal set; }
        public bool Enabled { get; internal set; }
    }

    // One host, one activation and one lifetime for either plugin contract.
    public static class AmePluginHost
    {
        internal static AmeLifecycle Lifecycle { get; private set; }
        internal static AmeFocusStack FocusStack { get; private set; }
        internal static AmeActionRegistry Actions { get; private set; }
        internal static HitFeedback Feedback { get; private set; }
        internal static AmeJudgeFeed JudgeFeed { get; private set; }
        internal static AmeInputFeed InputFeed { get; private set; }
        internal static AmePlayState PlayState { get; private set; }
        internal static AmeDeviceState DeviceState { get; private set; }
        internal static AmeNativeOptionsStub NativeOptions { get; private set; }
        internal static AmeOverlayMenu OverlayMenu { get; private set; }
        internal static AmeAssetOverrideHub AssetOverrides { get; private set; }
        internal static AmePartnerSlotHub PartnerSlots { get; private set; }

        private static readonly EventSlot<Action> Update = new EventSlot<Action>();
        private static readonly EventSlot<Action> Late = new EventSlot<Action>();
        private static readonly EventSlot<Action> Gui = new EventSlot<Action>();
        private static readonly List<PluginScope> Loaded = new List<PluginScope>();
        private static readonly HashSet<string> Unavailable = new HashSet<string>(PackagePaths.Names);
        private static PluginCatalog _catalog;
        private static string _assets;
        private static bool _watch;
        private static int _wanted;
        private static volatile bool _faultPending;
        private static int _nextCheck;
        private static DateTime _lastWrite;
        private static volatile string[] _roots = Array.Empty<string>();
        public static int LoadedCount => Loaded.Count;

        // Compatibility for existing diagnostic tools that cast every entry
        // to SinMod.Api.IPlugin. Never execute assemblies during discovery.
        public static List<DiscoveredPlugin> DiscoverPlugins(string modsDir) =>
            PluginCatalog.Scan(modsDir, AmeRuntimeConfig.Current.Mods).All
                .Where(unit => !unit.Spec.Native)
                .Select(unit => new DiscoveredPlugin {
                    Manifest = unit.Spec, PluginDir = unit.Folder,
                    DllPath = unit.Entry, Enabled = unit.Ready
                }).ToList();

        public static List<DiscoveredPlugin> DiscoverAllPlugins(string modsDir) =>
            PluginCatalog.Scan(modsDir, AmeRuntimeConfig.Current.Mods).All
                .Select(unit => new DiscoveredPlugin {
                    Manifest = unit.Spec, PluginDir = unit.Folder,
                    DllPath = unit.Entry, Enabled = unit.Ready
                }).ToList();

        internal static void Initialize(Harmony coreHarmony, string modsDir, string assetsDir)
        {
            if (_catalog != null) return;
            Lifecycle = new AmeLifecycle();
            FocusStack = new AmeFocusStack();
            Actions = new AmeActionRegistry();
            JudgeFeed = new AmeJudgeFeed();
            Feedback = new HitFeedback(coreHarmony);
            InputFeed = new AmeInputFeed();
            PlayState = new AmePlayState();
            DeviceState = new AmeDeviceState();
            NativeOptions = new AmeNativeOptionsStub();
            OverlayMenu = new AmeOverlayMenu();
            AssetOverrides = new AmeAssetOverrideHub();
            PartnerSlots = new AmePartnerSlotHub();

            if (coreHarmony != null)
            {
                AmeKernelHooks.Install(coreHarmony);
                AmeJudgeHooks.Install(coreHarmony);
            }
            _assets = assetsDir;
            _catalog = PluginCatalog.Scan(modsDir, AmeRuntimeConfig.Current.Mods);
            foreach (string issue in _catalog.Errors) AmeLog.Warn("[ModHost] " + issue);
            string skipped = Environment.GetEnvironmentVariable("AME_MODS_SKIPPED");
            if (!string.IsNullOrEmpty(skipped))
                foreach (string id in skipped.Split(',')) if (PackagePaths.IsId(id)) Unavailable.Add(id);
            var initial = _catalog.Replan(u => u.Enabled, Unavailable);
            foreach (var item in initial.All)
                if (item.Problem != null) AmeLog.Warn("[ModHost] " + item.Id + ": " + item.Problem);
            if (coreHarmony!=null) ThemeService.Begin();
            Activate(initial);
            if (coreHarmony!=null) ThemeService.Bind(coreHarmony);
            _watch = _catalog.All.Any(u => u.Spec.CanToggle) && !string.IsNullOrEmpty(AmeRuntimeConfig.ConfigPath);
            _nextCheck = Environment.TickCount + 2000;
            if (_watch) _lastWrite = File.GetLastWriteTimeUtc(AmeRuntimeConfig.ConfigPath);
        }

        // Snapshot the allowed directories for the assembly resolver, which
        // may run off the Unity thread. Never search sibling plugin folders.
        private static void PublishRoots(string loading = null)
        {
            var dirs = Loaded.Select(s => s.Unit.Folder).ToList();
            if (loading != null) dirs.Add(loading);
            _roots = dirs.ToArray();
        }

        internal static Assembly ResolvePrivateDependency(string name, Assembly requester)
        {
            if (requester == null || requester.IsDynamic || string.IsNullOrEmpty(requester.Location)) return null;
            string folder = Path.GetDirectoryName(requester.Location);
            if (!Array.Exists(_roots, d => PackagePaths.Names.Equals(d, folder))) return null;
            string dll = PackagePaths.Under(folder, name + ".dll");
            return File.Exists(dll) ? LoadLocal(dll) : null;
        }

        private static Assembly LoadLocal(string path)
        {
            var assembly = Assembly.LoadFrom(path);
            if (!PackagePaths.Names.Equals(Path.GetFullPath(path), assembly.Location))
                throw new FileLoadException("同名程序集已从其他目录载入。", Path.GetFileName(path));
            return assembly;
        }

        private static void Activate(PluginCatalog plan)
        {
            foreach (ModUnit unit in plan.Ordered)
            {
                if (!unit.CheckDependencies() || Loaded.Exists(s => s.Id == unit.Id)) continue;
                PluginScope scope = null;
                try
                {
                    PublishRoots(unit.Folder);
                    var type = LoadLocal(unit.Entry).GetType(unit.Spec.EntryType, throwOnError: true);
                    Type contract = unit.Spec.Native ? typeof(Api.IPlugin) : typeof(SinMod.Api.IPlugin);
                    if (!contract.IsAssignableFrom(type) || type.IsAbstract || type.ContainsGenericParameters)
                        throw new InvalidDataException("入口与 " + unit.Spec.Contract + " 不匹配。");
                    if (unit.Spec.Native)
                    {
                        var plugin = (Api.IPlugin)Activator.CreateInstance(type);
                        scope = new PluginScope(unit, _assets, plugin.OnDisable, null);
                        plugin.OnLoad(scope);
                        plugin.OnEnable();
                    }
                    else
                    {
                        var plugin = (SinMod.Api.IPlugin)Activator.CreateInstance(type);
                        scope = new PluginScope(unit, _assets, plugin.OnDisable,
                            values => (plugin as SinMod.Api.IPluginSettingsAware)?.OnSettingsChanged(values));
                        var adapter = new LegacyAdapter(scope);
                        plugin.OnLoad(adapter);
                        plugin.OnEnable(adapter);
                    }
                    if (scope.Faulted) throw new InvalidOperationException("启用期间回调失败。");
                    ThemeService.Offer(scope);
                    Loaded.Add(scope);
                    AmeLog.Info($"[ModHost] Loaded & enabled: {unit.Id} v{unit.Spec.Version} ({unit.Spec.Contract}, assetsRoot={scope.PackageRoot})");
                }
                catch (Exception e)
                {
                    scope?.Dispose();
                    unit.Reject("启动失败");
                    Unavailable.Add(unit.Id);
                    AmeLog.Error("[ModHost] Failed loading plugin " + unit.Id, e);
                }
                finally { PublishRoots(); }
            }
            _wanted = plan.All.Count(u => u.Enabled);
            Report();
        }

        private static void Report()
        {
            int native = Loaded.Count(s => s.Unit.Spec.Native);
            int blocked = Math.Max(0, _wanted - Loaded.Count) + _catalog.Errors.Count;
            AmeLog.Info($"[ModHost] {Loaded.Count}/{_wanted} enabled plugins running: {string.Join(", ", Loaded.Select(s => s.Id))}");
            AmeLog.Info($"[ModHost] state active={Loaded.Count} native={native} legacy={Loaded.Count-native} blocked={blocked}");
        }

        internal static IDisposable RegisterFrame(Action callback, Api.Frame phase)
        {
            if (phase == Api.Frame.Update) return Update.Subscribe(callback);
            if (phase == Api.Frame.LateUpdate) return Late.Subscribe(callback);
            if (phase == Api.Frame.Gui) return Gui.Subscribe(callback);
            throw new ArgumentOutOfRangeException(nameof(phase));
        }

        internal static void RequestFaultCleanup() => _faultPending = true;

        private static void StopWhere(Predicate<PluginScope> stop)
        {
            for (int i = Loaded.Count - 1; i >= 0; i--)
            {
                if (!stop(Loaded[i])) continue;
                Loaded[i].Dispose();
                Loaded.RemoveAt(i);
            }
            PublishRoots();
        }

        private static void CleanupFaults()
        {
            _faultPending = false;
            // Loaded is always in dependency order, including hot activations.
            foreach (var item in Loaded)
                if (item.Faulted || item.Unit.Dependencies.Any(d => Unavailable.Contains(d.Id)))
                    Unavailable.Add(item.Id);
            int previous = Loaded.Count;
            StopWhere(s => Unavailable.Contains(s.Id));
            if (previous != Loaded.Count) Report();
        }

        internal static void Refresh(Dictionary<string,Dictionary<string,string>> mods)
        {
            var plan = _catalog.Replan(u => u.Spec.CanToggle ? u.Spec.IsEnabled(mods) : u.Enabled, Unavailable);
            var active = new HashSet<string>(Loaded.Select(s => s.Id), PackagePaths.Names);
            var targets = new HashSet<string>(plan.Ordered.Select(u => u.Id), PackagePaths.Names);
            // A hot provider becoming available must never boot a cold consumer
            // or try to activate an asset layer that was not mounted at startup.
            bool needsRestart = plan.All.Any(u => !u.Spec.CanToggle && active.Contains(u.Id) != targets.Contains(u.Id));
            bool newlyBlocked = plan.All.Any(u => u.Enabled && !u.Ready && !Unavailable.Contains(u.Id) &&
                (active.Contains(u.Id) || !_catalog.All.Any(v => v.Id == u.Id && v.Enabled)));
            if (needsRestart || newlyBlocked)
            {
                AmeLog.Warn("[ModHost] Dependency or restart constraint: change deferred.");
                return;
            }
            AmeRuntimeConfig.Current.Mods = mods;
            if (active.SetEquals(targets)) return;
            StopWhere(s => !targets.Contains(s.Id));
            Activate(plan);
        }

        private static void PollPreferences()
        {
            _nextCheck = Environment.TickCount + 2000;
            try
            {
                string path = AmeRuntimeConfig.ConfigPath;
                DateTime stamp = File.GetLastWriteTimeUtc(path);
                if (stamp == _lastWrite || !File.Exists(path)) return;
                var mods = ModPreferences.Read(path);
                _lastWrite = stamp;
                Refresh(mods);
            }
            catch (Exception e) { AmeLog.Warn("[ModHost] Preferences unchanged", e); }
        }

        private static uint _prevSideMask;
        private static int _unityPlayerState; // 0 = unknown, 1 = loaded, -1 = desktop CLR test host

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr GetModuleHandleW(string lpModuleName);

        private static bool IsUnityRuntimeLoaded()
        {
            int st = _unityPlayerState;
            if (st != 0) return st > 0;
            bool loaded = GetModuleHandleW("UnityPlayer.dll") != IntPtr.Zero;
            _unityPlayerState = loaded ? 1 : -1;
            return loaded;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void PollUnityKeyboardShortcuts(ref uint mask)
        {
            if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F8))
                Actions.TryInvoke("hud.toggle", 0);
            if (Lifecycle != null && !Lifecycle.IsInGameplay && UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F7))
            {
                if (!Actions.TryInvoke("features.toggle", 0))
                    Actions.TryInvoke("menu.toggle", 0);
            }
            if (UnityEngine.Input.GetKey(UnityEngine.KeyCode.Alpha3)) mask |= Patches.AmePulseBridge.BTN_SELECT;
            if (UnityEngine.Input.GetKey(UnityEngine.KeyCode.Pause)) mask |= Patches.AmePulseBridge.BTN_SERVICE;
            if (UnityEngine.Input.GetKey(UnityEngine.KeyCode.ScrollLock)) mask |= Patches.AmePulseBridge.BTN_TEST;
        }

        internal static string ConfiguredSideAction(int slot)
        {
            var p = AmeRuntimeConfig.Current.Pulse;
            if (p == null) return "none";
            string raw = slot == 1 ? p.Fn1Action : slot == 2 ? p.Fn2Action : p.Fn3Action;
            return string.IsNullOrWhiteSpace(raw) ? "none" : raw.Trim();
        }

        internal static bool ShouldCaptureSideButton(int slot)
        {
            if (Actions == null || Lifecycle == null || Lifecycle.IsInGameplay) return false;
            return Actions.HasHandler(ConfiguredSideAction(slot));
        }

        private static void PollSideButtonsAndShortcuts()
        {
            if (Actions == null) return;
            uint mask = Patches.AmePulseBridge.RawButtonMask;
            if (IsUnityRuntimeLoaded())
                PollUnityKeyboardShortcuts(ref mask);

            uint rising = mask & ~_prevSideMask;
            _prevSideMask = mask;
            if (Lifecycle != null && Lifecycle.IsInGameplay) return;

            if ((rising & Patches.AmePulseBridge.BTN_SELECT) != 0 && ShouldCaptureSideButton(1))
                Actions.TryInvoke(ConfiguredSideAction(1), 0);
            if ((rising & Patches.AmePulseBridge.BTN_SERVICE) != 0 && ShouldCaptureSideButton(2))
                Actions.TryInvoke(ConfiguredSideAction(2), 0);
            if ((rising & Patches.AmePulseBridge.BTN_TEST) != 0 && ShouldCaptureSideButton(3))
                Actions.TryInvoke(ConfiguredSideAction(3), 0);
        }

        internal static void TickUpdate()
        {
            if (_watch && Lifecycle.Pages.CanMaintain &&
                unchecked(Environment.TickCount - _nextCheck) >= 0) PollPreferences();
            PollSideButtonsAndShortcuts();
            Dispatch(Update);
        }

        private static void Dispatch(EventSlot<Action> slot)
        {
            if (_faultPending) CleanupFaults();
            foreach (var callback in slot.Snapshot)
            {
                callback();
                if (_faultPending) CleanupFaults();
            }
        }

        internal static void TickLateUpdate() => Dispatch(Late);
        internal static void TickOnGui() => Dispatch(Gui);
        internal static void ShutdownAll()
        {
            _watch = false;
            StopWhere(s => true);
            Lifecycle?.Pages.Dispose();
            ThemeService.Stop();
            Unavailable.Clear();
            _faultPending = false;
            _catalog = null;
        }
    }
}
