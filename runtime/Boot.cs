using System;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;

namespace AmeRuntime
{
    /// <summary>
    /// Direct Mono-embedding entry point invoked by ame_kernel.dll (ZERO MelonLoader, ZERO SinMod.dll).
    /// </summary>
    public static class Boot
    {
        // A stage is marked Succeeded only once it has actually run to completion.
        private const int NotReached = 0, Running = 1, Succeeded = 2, Failed = 3;
        private static int _early;
        private static int _game;
        private static string _configPath;
        private static string _runtimeDir;
        private static string _modsDir;
        private static string _assetsDir;
        private static string _rootDir;
        public static Harmony CoreHarmony { get; private set; }

        public static string RootDir => _rootDir;
        public static string RuntimeDir => _runtimeDir;
        public static string ModsDir => _modsDir;
        public static string AssetsDir => _assetsDir;

        /// <summary>
        /// Invoked by ame_kernel.dll immediately after mono_jit_init_version, before Assembly-CSharp loads.
        /// </summary>
        public static void EarlyInit(string configPath)
        {
            if (Interlocked.CompareExchange(ref _early, Running, NotReached) != NotReached) return;
            try
            {
                _rootDir = Environment.GetEnvironmentVariable("AME_ROOT_DIR") ?? Path.GetDirectoryName(typeof(Boot).Assembly.Location);
                _runtimeDir = Environment.GetEnvironmentVariable("AME_RUNTIME_DIR") ?? Path.GetDirectoryName(typeof(Boot).Assembly.Location);
                _modsDir = Environment.GetEnvironmentVariable("AME_MODS_DIR") ?? Path.Combine(_rootDir, "mods");
                _assetsDir = Environment.GetEnvironmentVariable("AME_ASSETS_DIR") ?? Path.Combine(_rootDir, "assets");
                _configPath = !string.IsNullOrWhiteSpace(configPath)
                    ? configPath
                    : Environment.GetEnvironmentVariable("AME_CONFIG_PATH");

                AmeLog.Init(_rootDir);
                AmeLog.Info($"EarlyInit start | root={_rootDir} runtime={_runtimeDir} mods={_modsDir}");

                // Resolve the contract before the game enumerates managed types.
                // The resolver and plugin context themselves depend on it.
                var api = Assembly.LoadFrom(Path.Combine(_runtimeDir, "Ame.Api.dll"));
                if (!string.Equals(api.GetName().Name, "Ame.Api", StringComparison.Ordinal))
                    throw new FileLoadException("Ame.Api.dll is not the expected contract.");
                var apiUnity = Assembly.LoadFrom(Path.Combine(_runtimeDir, "Ame.Api.Unity.dll"));
                if (!string.Equals(apiUnity.GetName().Name, "Ame.Api.Unity", StringComparison.Ordinal))
                    throw new FileLoadException("Ame.Api.Unity.dll is not the expected contract.");
                AmeLog.Info("Mod contract ready: " + api.GetName().Version + " + Unity " + apiUnity.GetName().Version);
                AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;

                AmeRuntimeConfig.Load(_configPath);
                AmeLog.Info($"Config loaded | server={AmeRuntimeConfig.Current.Network.Server} offsetA={AmeRuntimeConfig.Current.Timing.AdjustOffsetFrames:0.00} exoKernel={ExoskeletonLink.IsKernelLoaded}");
                _early = Succeeded;
            }
            catch (Exception ex)
            {
                _early = Failed;
                AmeLog.Error("EarlyInit failed", ex);
            }

            // Unity 2018.4 opens Assembly-CSharp from memory (mono_image_open_from_data_with_name +
            // mono_assembly_load_from_full), a path no assembly-open hook sees. Mono raises AssemblyLoad
            // for every load path, so the hand-off to the game hangs off that event.
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            foreach (Assembly loaded in AppDomain.CurrentDomain.GetAssemblies())
                if (IsGameAssembly(loaded)) { OnGameAssemblyLoaded(_configPath); break; }
        }

        private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs e)
        {
            if (IsGameAssembly(e.LoadedAssembly)) OnGameAssemblyLoaded(_configPath);
        }

        private static bool IsGameAssembly(Assembly asm) =>
            string.Equals(asm.GetName().Name, "Assembly-CSharp", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Runs once Assembly-CSharp.dll is loaded, BEFORE Scene 0 Awake/Start.
        /// </summary>
        public static void OnGameAssemblyLoaded(string configPath)
        {
            if (Interlocked.CompareExchange(ref _game, Running, NotReached) != NotReached) return;
            if (_early == NotReached) EarlyInit(configPath);
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;

            AmeLog.Info("OnGameAssemblyLoaded: installing AmeRuntime patches and plugin host...");
            try
            {
                CoreHarmony = new Harmony("amelauncher.runtime.core");
            }
            catch (Exception ex)
            {
                _game = Failed;
                AmeLog.Error("Harmony could not start; no patches or mods were installed", ex);
                return;
            }

            // Each group installs on its own: a group whose types fail to load must not take the mods down with it.
            // Groups log a WARN and carry on when one of their patches fails, so the status counts those too.
            int problemsBefore = AmeLog.ProblemCount;
            int failed = 0;
            failed += Install("GameDiagnostics", () => Patches.GameDiagnostics.Install(CoreHarmony));
            failed += Install("StartupLoad", () => Patches.StartupLoad.Install(CoreHarmony));
            failed += Install("FastStartupChecks", () => Patches.FastStartupChecks.Install(CoreHarmony));
            failed += Install("Stage preparation", () => Patches.PreparedCards.Install(CoreHarmony));
            failed += Install("Memory", () => Patches.MemoryMaintenance.Install(CoreHarmony));
            failed += Install("PanelPorts", () => Patches.PanelPorts.Install(CoreHarmony));
            failed += Install("SlideSamples", () => Patches.SlideSamples.Install(CoreHarmony));
            failed += Install("TitleStart", () => Patches.TitleStart.Install(CoreHarmony));
            failed += Install("AssetManifestUnion", () => Patches.AssetManifestUnion.Install(CoreHarmony));
            failed += Install("ChartJackets", () => Patches.ChartJackets.Install(CoreHarmony));
            failed += Install("TrackBackground", () => Patches.TrackBackground.Install(CoreHarmony));
            failed += Install("PlayProbe", () => Patches.PlayProbe.Install(CoreHarmony));
            failed += Install("NoteMotion", () => Patches.NoteMotion.Install(CoreHarmony));
            failed += Install("MusicClock", () => Patches.MusicClock.Install(CoreHarmony));
            failed += Install("CriServer", () => Patches.CriServer.Install(CoreHarmony));
            failed += Install("AnswerSound", () => Patches.AnswerSound.Install(CoreHarmony));
            failed += Install("CoreFixes", () => Patches.CoreFixes.Install(CoreHarmony));
            failed += Install("PlaybackAudio", () => Patches.PlaybackAudio.Install(CoreHarmony));
            failed += Install("GuestCamera", () => Patches.GuestCamera.Install(CoreHarmony));
            failed += Install("ChartPresence", () => Patches.ChartPresence.Install(CoreHarmony));
            failed += Install("DisplayAndTiming", () => Patches.DisplayAndTiming.Install(CoreHarmony));
            failed += Install("ArcadeFlow", () => Patches.ArcadeFlow.Install(CoreHarmony));
            failed += Install("ScoreKeeper", () => Patches.ScoreKeeper.Install(CoreHarmony));
            failed += Install("ScoreAndNetwork", () => Patches.ScoreAndNetwork.Install(CoreHarmony));
            failed += Install("LoginDownloads", () => Patches.LoginDownloads.Install(CoreHarmony));
            failed += Install("CardReader", () => Patches.CardReader.Install());
            failed += Install("ChartDecimal", () => Patches.ChartDecimal.Install(CoreHarmony));
            failed += Install("DualSide", () => Patches.DualSide.Install(CoreHarmony));
            failed += Install("AmePulseBridge", () => Patches.AmePulseBridge.Install(CoreHarmony));
            failed += Install("ModHost", () => ModHost.AmePluginHost.Initialize(CoreHarmony, _modsDir, _assetsDir));
            failed += Install("Selection", () => Patches.SelectionNavigation.Install(CoreHarmony));
            failed += Install("UnityTicker", () => Patches.UnityTickerBootstrap.Install(CoreHarmony));

            int problems = AmeLog.ProblemCount - problemsBefore;
            int mods = ModHost.AmePluginHost.LoadedCount;
            _game = failed == 0 ? Succeeded : Failed;
            if (failed > 0)
                AmeLog.Error($"AmeRuntime bootstrap INCOMPLETE: {failed} install group(s) failed, {problems} problem(s) logged above ({mods} mods running).");
            else if (problems > 0)
                AmeLog.Warn($"AmeRuntime bootstrap DEGRADED: {problems} problem(s) logged above ({mods} mods running).");
            else
                AmeLog.Info($"AmeRuntime bootstrap COMPLETE ({mods} mods running).");
        }

        private static int Install(string group, Action install)
        {
            try
            {
                install();
                return 0;
            }
            catch (Exception ex)
            {
                AmeLog.Error($"[{group}] install failed", ex);
                return 1;
            }
        }

        private static Assembly ResolveAssembly(object sender, ResolveEventArgs args)
        {
            try
            {
                string simpleName = new AssemblyName(args.Name).Name;
                if (string.IsNullOrWhiteSpace(simpleName) || simpleName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
                // The shared contracts always come from this distribution.
                string candidate = Path.Combine(_runtimeDir ?? "", simpleName + ".dll");
                if (File.Exists(candidate)) return Assembly.LoadFrom(candidate);
                return ModHost.AmePluginHost.ResolvePrivateDependency(simpleName, args.RequestingAssembly);
            }
            catch { }
            return null;
        }
    }
}
