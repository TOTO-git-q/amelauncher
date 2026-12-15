using System;
using System.Collections.Generic;
using System.IO;
using Ame.Packages;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Process;
using UnityEngine;

namespace AmeRuntime.Patches
{
    /// <summary>
    /// Sinmai is built with the Unity player log switched off, so engine errors (a bundle that will not
    /// open, a script that throws every frame) disappear without a trace. This puts them in ame_runtime.log
    /// and reports how the boot-time asset bundle load went, so a missing picture has a written cause.
    /// </summary>
    internal static class GameDiagnostics
    {
        private const int MaxDistinctUnityMessages = 200;
        private const int MaxFailedBundlesListed = 12;

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, int> UnitySeen = new Dictionary<string, int>();
        private static bool _unityCapReported;

        private static readonly List<string> FailedBundles = new List<string>();
        private static int _bundlesLoaded, _bundlesFailed;
        private static bool _bundleLoadFinished;
        private static AccessTools.FieldRef<AssetBundleManager, int> _totalNumber;
        private static bool _attractChecked;
        private static HashSet<int> _mountedSongs;

        internal static void Install(Harmony h)
        {
            Application.logMessageReceivedThreaded += OnUnityLog;

            _totalNumber = AccessTools.FieldRefAccess<AssetBundleManager, int>("totalNumber");
            h.Patch(AccessTools.Method(typeof(AssetBundleManager), "OnSucess"),
                prefix: new HarmonyMethod(typeof(GameDiagnostics), nameof(OnBundleLoaded)));
            h.Patch(AccessTools.Method(typeof(AdvertiseProcess), "OnStart"),
                postfix: new HarmonyMethod(typeof(GameDiagnostics), nameof(OnAttractStart)));
            h.Patch(AccessTools.Method(typeof(MusicSelectProcess), "OnStart"),
                postfix: new HarmonyMethod(typeof(GameDiagnostics), nameof(CheckSelection)));
            if (Environment.GetEnvironmentVariable("AME_FRAME_DIAGNOSTICS") == "1")
            {
                TraceMenu(h,typeof(MusicSelectProcess),"OnStart");
                TraceMenu(h,typeof(ResultProcess),"OnStart");
                TraceMenu(h,typeof(Monitor.ResultMonitor),"Initialize","SetStartData");
                TraceMenu(h,typeof(ProcessBase),"CreateInstanceAndSetParent");
                TraceMenu(h,typeof(Manager.UserData),"CreateGhost","CreateUserRivalScoreData");
                TraceMenu(h,typeof(EntryProcess),"SetupUi","OnStart");
                TraceMenu(h,typeof(PhotoShootProcess),"OnStart");
                TraceMenu(h,typeof(NotesListManager),"CreateNormalNotesList","CreateScore");
                TraceMenu(h,typeof(MusicSelectProcess),"registerMusic","CategoryTabSort");
                TraceMenu(h,typeof(UI.DaisyChainList.DaisyChainList),"Initialize");
                TraceMenu(h,typeof(Monitor.Game.GameSpritePreLoader),"Awake");
                TraceMenu(h,typeof(Monitor.Game.GameCtrl),"CreateNotePool","CreateNoteLuncher");
                TraceMenu(h,typeof(SlideManager),"ThreadRun");
                TraceMenu(h,typeof(DataManager),"Load","LoadMusic","LoadItem","LoadItemIcon","LoadItemFrame",
                    "LoadItemPlate","LoadItemTitle","LoadTaskChara","LoadTaskMap","LoadEtc","LoadMusicBase",
                    "LoadPass","LoadFesta","LoadShopItem","LoadItemMission","LoadItemTicket","LoadCircle");
                if(StartupLoad.Supported)
                {
                    WatchState(h,typeof(PowerOnProcess));
                    WatchState(h,typeof(StartupProcess));
                    TraceMenu(h,typeof(PowerOnProcess),"OnStart","SetupUi");
                    TraceMenu(h,typeof(StartupProcess),"OnStart","SetupUi");
                    TraceMenu(h,typeof(AssetManager),"Initialize");
                    TraceMenu(h,typeof(OptionDataManager),"Initialize","CheckAssetBundle");
                    TraceMenu(h,typeof(AmManager),"StartTouchPanel");
                    TraceMenu(h,typeof(IO.NewTouchPanel),"Start");
                    TraceMenu(h,typeof(OperationManager),"Initialize");
                    h.Patch(AccessTools.DeclaredMethod(typeof(SlideManager),"RotatePoints"),
                        postfix:new HarmonyMethod(typeof(GameDiagnostics),nameof(CountPath)));
                    h.Patch(AccessTools.DeclaredMethod(typeof(SlideManager),"ThreadRun"),
                        postfix:new HarmonyMethod(typeof(GameDiagnostics),nameof(PathSummary)));
                }
            }
            AmeLog.Info("GameDiagnostics installed (Unity errors and the asset bundle load are written to this log).");
        }

        private static readonly Dictionary<System.Type, System.Reflection.FieldInfo> PhaseFields =
            new Dictionary<System.Type, System.Reflection.FieldInfo>();
        private static object _last;
        private static void WatchState(Harmony h,System.Type type)
        {
            PhaseFields[type]=AccessTools.Field(type,"_state");
            h.Patch(AccessTools.DeclaredMethod(type,"OnUpdate"),postfix:new HarmonyMethod(typeof(GameDiagnostics),nameof(StateChanged)));
        }
        private static void StateChanged(object __instance)
        {
            var type=__instance.GetType();
            if (!PhaseFields.TryGetValue(type,out var field) || field==null) return;
            var step=field.GetValue(__instance);
            if (Equals(_last,step)) return;
            _last=step;
            AmeLog.Info($"[BootSpeed] {type.Name} {step}");
        }

        // During diagnostics compare every rotated sample, including the timing
        // component, bit for bit in the order in which the worker computes them.
        [ThreadStatic] private static ulong _pathHash;
        [ThreadStatic] private static long _paths, _points;
        private static unsafe void CountPath(ref List<Vector4> __0)
        {
            if (__0==null) return;
            const ulong prime=1099511628211UL;
            unchecked
            {
                if (_paths++==0) _pathHash=14695981039346656037UL;
                _points+=__0.Count;
                _pathHash=(_pathHash^(uint)__0.Count)*prime;
                foreach (var v in __0)
                {
                    Vector4 p=v;
                    uint* parts=(uint*)&p;
                    for(int i=0;i<4;i++) _pathHash=(_pathHash^parts[i])*prime;
                }
            }
        }
        private static void PathSummary()
        {
            AmeLog.Info($"[BootSpeed] paths={_paths} points={_points} checksum={_pathHash:X16}");
            _points=_paths=0;
        }

        // Optional profiling of coarse selection phases. No per-song patches on a normal launch.
        private static void TraceMenu(Harmony h, System.Type type, params string[] names)
        {
            foreach (var name in names)
            {
                try {
                    foreach(var method in AccessTools.GetDeclaredMethods(type))
                    {
                        if (method.Name != name || method.IsAbstract || method.ContainsGenericParameters) continue;
                        h.Patch(method, prefix:new HarmonyMethod(typeof(GameDiagnostics),nameof(BeginPhase)),
                            postfix:new HarmonyMethod(typeof(GameDiagnostics),type==typeof(UI.DaisyChainList.DaisyChainList)?nameof(EndList):nameof(EndPhase)));
                    }
                }
                catch (Exception ex) { AmeLog.Warn("[Menu] profiler unavailable for "+type.Name+"."+name,ex); }
            }
        }
        private static void BeginPhase(out long __state) => __state = System.Diagnostics.Stopwatch.GetTimestamp();
        private static void EndList(object __instance, long __state)
        {
            long elapsed=(System.Diagnostics.Stopwatch.GetTimestamp()-__state)*1000/System.Diagnostics.Stopwatch.Frequency;
            AmeLog.Info($"[Menu] {__instance.GetType().Name}.Initialize ms={elapsed}");
        }
        private static void EndPhase(System.Reflection.MethodBase __originalMethod, long __state)
        {
            long duration = System.Diagnostics.Stopwatch.GetTimestamp()-__state;
            long elapsed = duration*1000/System.Diagnostics.Stopwatch.Frequency;
            if (elapsed>=10) AmeLog.Info($"[Menu] {__originalMethod.DeclaringType.Name}.{__originalMethod.Name} ms={elapsed}");
        }

        // Unity calls this from whichever thread raised the message.
        private static void OnUnityLog(string message, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            try
            {
                string key = message ?? "";
                if (key.Length > 400) key = key.Substring(0, 400);
                int count;
                lock (Gate)
                {
                    UnitySeen.TryGetValue(key, out count);
                    if (count == 0 && UnitySeen.Count >= MaxDistinctUnityMessages)
                    {
                        if (_unityCapReported) return;
                        _unityCapReported = true;
                        AmeLog.Info($"[Unity] more than {MaxDistinctUnityMessages} different engine errors; further new ones are not written.");
                        return;
                    }
                    UnitySeen[key] = ++count;
                }
                if (count == 1)
                {
                    string where = type == LogType.Exception ? FirstLine(stackTrace) : "";
                    AmeLog.Info($"[Unity] {type}: {key.Trim()}{(where.Length > 0 ? "  @ " + where : "")}");
                }
                else if (count == 10 || count == 100 || count == 1000 || count == 10000)
                {
                    AmeLog.Info($"[Unity] {type} seen {count}x: {FirstLine(key)}");
                }
            }
            catch { }
        }

        // Stock OnSucess(path, bundle) caches whatever LoadFromFileAsync gave back; a null bundle means
        // the file could not be opened, and every picture in it falls back to the game's placeholder.
        private static void OnBundleLoaded(AssetBundleManager __instance, string __0, AssetBundle __1)
        {
            try
            {
                int total = _totalNumber != null ? _totalNumber(__instance) : 0;
                bool finished;
                lock (Gate)
                {
                    if (__1 == null)
                    {
                        _bundlesFailed++;
                        FailedBundles.Add(__0);
                    }
                    else _bundlesLoaded++;
                    finished = total > 0 && _bundlesLoaded + _bundlesFailed >= total;
                }
                if (finished) LogBundleSummary(total, final: true);
            }
            catch { }
        }

        private static void OnAttractStart()
        {
            try
            {
                if (_attractChecked) return;
                _attractChecked = true;
                // This is a one-way scheduling hint. No startup dependency
                // on the launcher, and no file that can survive this session.
                try
                {
                    using (var self=System.Diagnostics.Process.GetCurrentProcess())
                    using (var title=System.Threading.EventWaitHandle.OpenExisting(
                        @"Local\AmeLauncher.Title."+self.Id)) title.Set();
                }
                catch (Exception) { }
                CheckLocalSongs();
                var mgr = AccessTools.Field(typeof(AssetManager), "assetBundleManager")?.GetValue(AssetManager.Instance()) as AssetBundleManager;
                int total = mgr != null && _totalNumber != null ? _totalNumber(mgr) : 0;
                LogBundleSummary(total, final: false);
            }
            catch (Exception ex) { AmeLog.Warn("[Assets] could not read the bundle load state", ex); }
        }

        // Compare the actual in-memory catalogue with the library mounted for this session.
        private static void CheckLocalSongs()
        {
            try
            {
                var expected = new HashSet<int>();
                var options = Path.Combine(Directory.GetCurrentDirectory(),"option");
                if (!Directory.Exists(options)) return;
                foreach (var folder in Directory.GetDirectories(options))
                {
                    string music = Path.Combine(folder,"music");
                    if (!File.Exists(Path.Combine(folder,".ame-library")) || !Directory.Exists(music)) continue;
                    foreach (var path in Directory.GetDirectories(music,"music*"))
                        if (int.TryParse(Path.GetFileName(path).Substring(5),out int id)) expected.Add(id);
                }
                if (expected.Count == 0) return;
                _mountedSongs = new HashSet<int>(expected);
                int count = expected.Count;
                foreach(var song in Singleton<DataManager>.Instance.GetMusics()) expected.Remove(song.Key);
                string summary = $"[Library] {count - expected.Count}/{count} local songs in game catalogue";
                if (expected.Count == 0) AmeLog.Info(summary);
                else AmeLog.Warn(summary + " missing IDs " + string.Join(",",new List<int>(expected).ConvertAll(x=>x.ToString()).ToArray()));
            }
            catch(Exception e) { AmeLog.Warn("[Library] catalogue check failed", e); }
        }

        // A valid Music.xml entry alone does not prove the player can choose a chart.
        // Read the first real score list, including the application's own enable flags.
        private static void CheckSelection()
        {
            var songs = _mountedSongs;
            if (songs == null) return;
            try
            {
                var notes=Singleton<NotesListManager>.Instance.GetNotesList();
                if (notes==null || notes.Count==0) return;
                _mountedSongs=null;
                int tracks=0, charts=0;
                foreach (int id in songs)
                {
                    if (!notes.TryGetValue(id,out var song) || song?.IsExistsScore==null || song.IsEnable==null) continue;
                    int before = charts;
                    for (int i=0; i<Math.Min(song.IsExistsScore.Count,song.IsEnable.Count); ++i)
                        if (song.IsExistsScore[i] && song.IsEnable[i]) charts++;
                    if (charts>before) tracks++;
                }
                AmeLog.Info($"[Library] selection local={tracks} mounted={songs.Count} charts={charts}");
            }
            catch(Exception e) { AmeLog.Warn("[Library] selection check failed",e); }
        }

        // Written once when the last bundle reports back, and once at the first attract screen if that comes
        // first (a loader that stalls never reaches "finished", and that is exactly the case worth seeing).
        private static void LogBundleSummary(int total, bool final)
        {
            int ok, failed; string list;
            lock (Gate)
            {
                if (_bundleLoadFinished) return;
                if (final) _bundleLoadFinished = true;
                ok = _bundlesLoaded; failed = _bundlesFailed;
                // folder + reason -> count, e.g. "specialeffect 33 (built with Unity 2020.3.48f1)"
                var groups = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (string n in FailedBundles)
                {
                    int slash = n.IndexOf('/');
                    string g = (slash > 0 ? n.Substring(0, slash) : "(root)") + "|" + WhyFailed(n);
                    groups.TryGetValue(g, out int c); groups[g] = c + 1;
                }
                var parts = new List<string>();
                foreach (var kv in groups)
                {
                    int bar = kv.Key.IndexOf('|');
                    parts.Add($"{kv.Key.Substring(0, bar)} {kv.Value} ({kv.Key.Substring(bar + 1)})");
                }
                int shown = Math.Min(MaxFailedBundlesListed, FailedBundles.Count);
                list = "by folder " + string.Join(", ", parts.ToArray()) + "; first: " + string.Join(", ", FailedBundles.GetRange(0, shown).ToArray());
            }
            int pending = Math.Max(0, total - ok - failed);
            string line = final
                ? $"[Assets] asset bundle load finished: {ok} of {total} loaded, {failed} failed"
                : $"[Assets] asset bundles at the first attract screen: {ok} of {total} loaded, {failed} failed, {pending} still loading";
            if (failed > 0) line += $"; failed {list} (their pictures show as the game's placeholder art)";
            if (failed > 0) AmeLog.Warn(line); else AmeLog.Info(line);
        }

        // A bundle Unity refuses without saying why: the usual cause is one built by a newer Unity than the game's.
        private static string WhyFailed(string bundle)
        {
            try
            {
                string path = Singleton<OptionDataManager>.Instance.GetAssetBundlePath(bundle);
                if (path == null) return "no file";
                string built = EffectBundles.Writer(path);
                return built != null && built != Application.unityVersion
                    ? $"built with Unity {built}; the game runs {Application.unityVersion}"
                    : "Unity would not open it";
            }
            catch (Exception ex) { return "unreadable: " + ex.GetType().Name; }
        }

        private static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int nl = s.IndexOfAny(new[] { '\r', '\n' });
            return (nl < 0 ? s : s.Substring(0, nl)).Trim();
        }
    }
}
