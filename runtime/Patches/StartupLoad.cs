using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Diagnostics;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using MAI2.Util;
using Manager;
using Process;
using UnityEngine;
using Type = System.Type;

namespace AmeRuntime.Patches
{
    // The player creates its XML workers once. On this build they need the
    // configured pack paths, but do not use textures. Begin their original
    // workload while the game is waiting for bundles; the normal startup
    // process still does every completion and error check.
    internal static class StartupLoad
    {
        private static FieldInfo _powerState, _workers;
        private static object _waitingForAssets;
        private static bool _scheduled;
        private static readonly Stopwatch Loading = new Stopwatch();
        internal static int Readers { get; private set; } = 16;

        // Applies to the actual game assembly, not the development reference.
        // Unknown versions retain the game's own ordering and Start handling.
        internal static bool Supported => typeof(PowerOnProcess).Assembly.ManifestModule.ModuleVersionId ==
            Ame.Packages.GameEdition.Supported;

        internal static void Install(Harmony h)
        {
            if (!Supported || Environment.GetEnvironmentVariable("AME_LOAD_SERIAL")=="1")
            {
                AmeLog.Info("[Startup] using original load order");
                return;
            }
            _powerState=AccessTools.Field(typeof(PowerOnProcess),"_state");
            _workers=AccessTools.Field(typeof(DataManager),"_threads");
            if (_powerState==null || !_powerState.FieldType.IsEnum || _workers==null ||
                !Enum.IsDefined(_powerState.FieldType,"WaitAsset")) return;
            _waitingForAssets=Enum.Parse(_powerState.FieldType,"WaitAsset");
            h.Patch(AccessTools.Method(typeof(PowerOnProcess),"OnUpdate"),
                postfix:new HarmonyMethod(typeof(StartupLoad),nameof(AfterPowerUpdate)));
            h.Patch(AccessTools.Method(typeof(PowerOnProcess),"OnStart"),
                postfix:new HarmonyMethod(typeof(StartupLoad),nameof(ShortenReadyLabels)));
            h.Patch(AccessTools.Method(typeof(DataManager),nameof(DataManager.IsLoaded)),
                postfix:new HarmonyMethod(typeof(StartupLoad),nameof(Checked)));
            h.Patch(AccessTools.DeclaredMethod(typeof(StartupProcess),"OnUpdate"),
                transpiler:new HarmonyMethod(typeof(StartupLoad),nameof(ShortenCompletedNotice)));
            // These are outstanding asynchronous requests on Unity's own
            // queue, not extra OS threads. Avoid 16 files per display refresh.
            Readers=Math.Min(80, Math.Max(16,Environment.ProcessorCount*5));
            PackPaths.Install(h);
            CatalogueXml.Install(h);
            ScreenAssets.Enabled=Environment.GetEnvironmentVariable("AME_DIRECT_PLAY")=="1";
            AmeLog.Info("[Startup] parallel data preparation, bundle queue depth="+Readers);
        }

        // On this exact assembly the only 2 s stopwatch comparison occurs in
        // Ready, after the delivery, network, settings and party checks. An
        // unrecognized or ambiguous instruction sequence is left untouched.
        private static IEnumerable<CodeInstruction> ShortenCompletedNotice(IEnumerable<CodeInstruction> source)
        {
            var code=new List<CodeInstruction>(source);
            var elapsed=AccessTools.PropertyGetter(typeof(Stopwatch),nameof(Stopwatch.ElapsedMilliseconds));
            int match=-1;
            for (int i=1;i+2<code.Count;i++)
            {
                if (!code[i-1].Calls(elapsed) || code[i].opcode!=OpCodes.Ldc_I4 ||
                    !Equals(code[i].operand,2000) || code[i+1].opcode!=OpCodes.Conv_I8 ||
                    (code[i+2].opcode!=OpCodes.Ble && code[i+2].opcode!=OpCodes.Ble_S)) continue;
                if (match>=0) return code;
                match=i;
            }
            if (match>=0) code[match].operand=120;
            return code;
        }

        // This build uses _waitTime only to hold three completed status labels.
        // A running check has its own timer, which is never changed here.
        private static void ShortenReadyLabels(ref float ____waitTime)
        {
            if (____waitTime>0.12f) ____waitTime=0.12f;
        }

        private static void AfterPowerUpdate(PowerOnProcess __instance)
        {
            if (_scheduled || !_waitingForAssets.Equals(_powerState.GetValue(__instance))) return;
            _scheduled=true;
            try
            {
                GameManager.StreamingAssetsPath=Application.streamingAssetsPath;
                var data=Singleton<DataManager>.Instance;
                if (data==null || _workers.GetValue(data)!=null) return;
                Loading.Start();
                data.Load();
                AmeLog.Info("[Startup] XML workers started during resource load");
            }
            catch (Exception ex)
            {
                Loading.Reset();
                AmeLog.Warn("[Startup] early data preparation unavailable",ex);
            }
        }

        private static void Checked(bool __result)
        {
            if (!__result || !Loading.IsRunning) return;
            Loading.Stop();
            ScreenAssets.Entry.Begin();
            AmeLog.Info("[Startup] data ready at "+Loading.ElapsedMilliseconds+" ms");
        }
    }

    // Windows also lists unconnected Bluetooth modem endpoints as COM ports.
    // Only the built-in panel's auto-probe needs this filtered view. No system
    // settings, explicit serial mappings or other devices' discovery change.
    internal static class PanelPorts
    {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        private static extern uint QueryDosDeviceW(string device,StringBuilder path,int length);

        internal static void Install(Harmony h)
        {
            if (!StartupLoad.Supported || Environment.GetEnvironmentVariable("AME_LOAD_SERIAL")=="1") return;
            h.Patch(AccessTools.DeclaredMethod(typeof(IO.NewTouchPanel),"Start",Type.EmptyTypes),
                transpiler:new HarmonyMethod(typeof(PanelPorts),nameof(UsePanelPorts)));
        }

        internal static bool IsModem(string path,string port,string chosen)
        {
            const string prefix=@"\Device\BthModem";
            if (string.IsNullOrEmpty(port) || string.Equals(port,chosen?.Trim(),StringComparison.OrdinalIgnoreCase) ||
                path==null || path.Length<=prefix.Length || !path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                return false;
            for(int i=prefix.Length;i<path.Length;i++)
                if (path[i]<'0' || path[i]>'9') return false;
            return true;
        }

        private static bool _logged;
        private static string[] Candidates()
        {
            var ports=SerialPort.GetPortNames();
            try
            {
                string chosen=AmeRuntimeConfig.Current?.Pulse?.SerialTouchPort;
                var candidates=new List<string>(ports.Length);
                var path=new StringBuilder(512);
                foreach (var port in ports)
                {
                    path.Length=0;
                    if (QueryDosDeviceW(port,path,path.Capacity)==0 || !IsModem(path.ToString(),port,chosen))
                        candidates.Add(port);
                }
                if (candidates.Count==ports.Length) return ports;
                if (!_logged)
                {
                    _logged=true;
                    AmeLog.Info("[Startup] touch panel auto-probe ignored "+(ports.Length-candidates.Count)+" Bluetooth modem ports");
                }
                return candidates.ToArray();
            }
            catch (Exception) { return ports; }
        }

        private static IEnumerable<CodeInstruction> UsePanelPorts(IEnumerable<CodeInstruction> instructions)
        {
            var list=AccessTools.Method(typeof(SerialPort),nameof(SerialPort.GetPortNames),Type.EmptyTypes);
            var candidates=AccessTools.Method(typeof(PanelPorts),nameof(Candidates));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(list)) instruction.operand=candidates;
                yield return instruction;
            }
        }
    }

    // A single SVG path is sampled at high resolution before the eight
    // rotations. Reuse the unrotated result for this worker and path only.
    // Each call still receives its own list for the player's in-place rotation.
    internal static class SlideSamples
    {
        [ThreadStatic] private static Batch _worker;
        private sealed class Batch
        {
            internal bool HasPath, Lerp;
            internal int Segments, Hits, Computed;
            internal Vector4[] Base;
        }

        internal static void Install(Harmony h)
        {
            if (!StartupLoad.Supported || Environment.GetEnvironmentVariable("AME_LOAD_SERIAL")=="1") return;
            var type=typeof(SlideManager);
            var sample=AccessTools.DeclaredMethod(type,"GetPoints");
            if(sample==null || sample.GetParameters().Length!=4 ||
                sample.GetParameters()[2].ParameterType!=typeof(List<Vector4>).MakeByRefType()) return;
            // Enable the worker last: a partial installation never reuses data.
            h.Patch(AccessTools.DeclaredMethod(type,"loadXML"),
                prefix:new HarmonyMethod(typeof(SlideSamples),nameof(NextPath)));
            h.Patch(sample,prefix:new HarmonyMethod(typeof(SlideSamples),nameof(Read)),
                postfix:new HarmonyMethod(typeof(SlideSamples),nameof(Capture)));
            h.Patch(AccessTools.DeclaredMethod(type,"ThreadRun"),
                prefix:new HarmonyMethod(typeof(SlideSamples),nameof(Begin)),
                finalizer:new HarmonyMethod(typeof(SlideSamples),nameof(End)));
        }

        private static void Begin() => _worker=new Batch();
        private static void NextPath()
        {
            if(_worker==null) return;
            _worker.HasPath=true;
            _worker.Base=null;
        }

        private static bool Read(int __1, ref List<Vector4> __2, bool __3, out bool __state)
        {
            var batch=_worker;
            __state=false;
            if (batch==null || !batch.HasPath || __2==null || __2.Count!=0) return true;
            if (batch.Base==null || batch.Segments!=__1 || batch.Lerp!=__3)
            {
                __state=true;
                return true;
            }
            __2.AddRange(batch.Base);
            batch.Hits++;
            return false;
        }

        private static void Capture(int __1,ref List<Vector4> __2,bool __3,bool __state)
        {
            if (!__state || __2==null || __2.Count==0 || _worker==null) return;
            _worker.Segments=__1;
            _worker.Lerp=__3;
            _worker.Base=__2.ToArray();
            _worker.Computed++;
        }

        private static void End()
        {
            var batch=_worker;
            _worker=null;
            if (batch!=null) AmeLog.Info($"[Startup] slide samples computed={batch.Computed} reused={batch.Hits}");
        }
    }

    // One launch request behaves like pressing Start at the *first* title.
    // Keep the game's decision, including availability, credit and login
    // checks. No keyboard events, card reads or selection inputs are sent.
    internal static class TitleStart
    {
        private static bool _first=true, _armed;
        private static float _ready;

        internal static void Install(Harmony h)
        {
            if (!StartupLoad.Supported || Environment.GetEnvironmentVariable("AME_DIRECT_PLAY")!="1") return;
            var poll=AccessTools.DeclaredMethod(typeof(AdvertiseProcess),"IsGotoEntry",Type.EmptyTypes);
            if (poll==null || poll.ReturnType!=typeof(bool)) return;
            h.Patch(AccessTools.Method(typeof(AdvertiseProcess),nameof(AdvertiseProcess.OnStart)),
                postfix:new HarmonyMethod(typeof(TitleStart),nameof(FirstTitle)));
            h.Patch(poll,transpiler:new HarmonyMethod(typeof(TitleStart),nameof(UseStartIntent)),
                postfix:new HarmonyMethod(typeof(TitleStart),nameof(Decided)));
            h.Patch(AccessTools.Method(typeof(AdvertiseProcess),"OnRelease"),
                prefix:new HarmonyMethod(typeof(TitleStart),nameof(Clear)));
        }

        private static void FirstTitle()
        {
            ScreenAssets.Entry.Stop();
            if (!_first) ScreenAssets.Entry.Release();
            _armed=_first;
            _first=false;
            _ready=Time.realtimeSinceStartup+0.20f;
        }

        private static void Clear() => _armed=false;

        private static bool StartPressed()
        {
            if (InputManager.IsButtonDown()) return true;
            if (!_armed) return false;
            float elapsed=Time.realtimeSinceStartup-_ready;
            if (elapsed>5f) { Clear(); ScreenAssets.Entry.Release(); }
            return _armed && elapsed>=0f;
        }

        private static void Decided(bool __result)
        {
            if (!__result || !_armed) return;
            Clear();
            AmeLog.Info("[Startup] first title accepted Start, returning control at entry");
        }

        private static IEnumerable<CodeInstruction> UseStartIntent(IEnumerable<CodeInstruction> instructions)
        {
            var original=AccessTools.Method(typeof(InputManager),nameof(InputManager.IsButtonDown),Type.EmptyTypes);
            var button=AccessTools.Method(typeof(TitleStart),nameof(StartPressed));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(original)) instruction.operand=button;
                yield return instruction;
            }
        }
    }
}
