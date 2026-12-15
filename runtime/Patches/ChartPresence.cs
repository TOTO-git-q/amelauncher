using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Process;

namespace AmeRuntime.Patches
{
    // Selection checks both players for each difficulty. Read the mounted library
    // once in the background. This is a list-building hint only: actual chart loads,
    // unrecognized names and downloaded score fallbacks stay live. The launcher
    // keeps the mounted packs fixed until exit and rebuilds this index each run.
    internal static class ChartPresence
    {
        private sealed class Index
        {
            internal readonly string Directory = Environment.CurrentDirectory;
            internal readonly Dictionary<string,bool> Files = new Dictionary<string,bool>(StringComparer.Ordinal);
        }

        private static volatile Index _ready;
        private static bool _started;
        [ThreadStatic] private static Index _current;
        [ThreadStatic] private static int _hits, _probes;

        internal static void Install(Harmony h)
        {
            var score = AccessTools.Method(typeof(DLMusicScoreManager), "ExistsMusicScore",
                new[] { typeof(Manager.MaiStudio.MusicData), typeof(int), typeof(GameManager.TargetID), typeof(string).MakeByRefType() });
            h.Patch(score, transpiler: new HarmonyMethod(typeof(ChartPresence),nameof(LocalTest)));
            h.Patch(AccessTools.Method(typeof(NotesListManager),"CreateNormalNotesList"),
                prefix: new HarmonyMethod(typeof(ChartPresence), nameof(Enter)),
                finalizer: new HarmonyMethod(typeof(ChartPresence), nameof(Leave)));
            h.Patch(AccessTools.Method(typeof(AdvertiseProcess),"OnStart"),
                postfix: new HarmonyMethod(typeof(ChartPresence),nameof(Queue)));
        }

        private static void Queue()
        {
            if (_started) return;
            try
            {
                // All Unity and catalogue access stays on the main thread.
                var paths = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in Singleton<DataManager>.Instance.GetMusics())
                {
                    var song = entry.Value;
                    if (song?.notesData == null) continue;
                    foreach (var notes in song.notesData)
                    {
                        string path = notes?.file?.path;
                        if (string.IsNullOrEmpty(path) || !path.EndsWith(".ma2",StringComparison.OrdinalIgnoreCase)) continue;
                        if ((int)song.utagePlayStyle == 1)
                        {
                            paths.Add(path.Replace(".ma2","_L.ma2"));
                            paths.Add(path.Replace(".ma2","_R.ma2"));
                        }
                        else paths.Add(path);
                    }
                }
                if (paths.Count == 0) return;
                var index = new Index();
                new Thread(() => Read(index,paths)) { Name="AmeChartIndex", IsBackground=true, Priority=ThreadPriority.BelowNormal }.Start();
                _started = true;
            }
            catch (Exception ex) { AmeLog.Warn("[Library] using live chart checks",ex); }
        }

        private static void Read(Index index, HashSet<string> paths)
        {
            try
            {
                var timer = Stopwatch.StartNew();
                int present = 0;
                foreach (var path in paths)
                {
                    bool exists=File.Exists(path);
                    index.Files.Add(path,exists);
                    if (exists) present++;
                }
                if (index.Directory != Environment.CurrentDirectory) return;
                _ready = index; // Immutable after publication. Never block the menu on this thread.
                AmeLog.Info($"[Library] indexed {paths.Count} chart paths ({present} present) in {timer.ElapsedMilliseconds} ms (background)");
            }
            catch (Exception ex) { AmeLog.Warn("[Library] using live chart checks",ex); }
        }

        private static IEnumerable<CodeInstruction> LocalTest(IEnumerable<CodeInstruction> code)
        {
            var original = AccessTools.Method(typeof(File),nameof(File.Exists),new[] {typeof(string)});
            var check = AccessTools.Method(typeof(ChartPresence),nameof(Exists));
            foreach (var op in code)
            {
                if (op.Calls(original)) op.operand = check;
                yield return op;
            }
        }

        private static void Enter(out Index __state)
        {
            __state = _current;
            var ready = _ready;
            _current = ready != null && ready.Directory == Environment.CurrentDirectory ? ready : null;
            _hits = _probes = 0;
        }

        private static bool Exists(string path)
        {
            if (_current != null)
            {
                _probes++;
                if (path!=null && _current.Files.TryGetValue(path,out bool exists)) { _hits++; return exists; }
            }
            return File.Exists(path);
        }

        private static void Leave(Index __state)
        {
            _current = __state;
            if (_probes > 0) AmeLog.Info($"[Library] selection chart checks {_hits}/{_probes} from index");
        }
    }
}
