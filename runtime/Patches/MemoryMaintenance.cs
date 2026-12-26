using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Scripting;

namespace AmeRuntime.Patches
{
    internal static class MemoryMaintenance
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessMemory
        {
            internal uint Size, Faults;
            internal UIntPtr PeakWorking, Working, PeakPaged, Paged, PeakNonpaged, Nonpaged, Page, PeakPage, Private;
        }
        [DllImport("kernel32.dll")] private static extern bool K32GetProcessMemoryInfo(IntPtr process, ref ProcessMemory memory, uint size);

        private static readonly CleanupPlan Plan = new CleanupPlan();
        private static AsyncOperation _pending;
        private static long _submitted, _completionUs;
        private static bool _unreported;
        private static bool _installed, _pressure, _disabled;
        private static int _budget = 96;
        private static long _lastCheck;
        private static bool _measured, _wasTight, _postSong, _allowPrefetch;
        private static readonly long Clock = Stopwatch.Frequency;

        // All optional work uses the same admission rule, including the
        // very next selector update after cancelling a batch. On-demand
        // loading never waits for memory or an asynchronous unload.
        internal static bool CanPrefetch => _allowPrefetch && !_pressure && !_disabled &&
            !Plan.Pending && ModHost.AmePluginHost.Lifecycle?.Pages.CanMaintain == true && DualSide.CanMaintain;
        private static readonly bool Detailed=Environment.GetEnvironmentVariable("AME_FRAME_DIAGNOSTICS")=="1";
        private static readonly WeakReference[] OldPages=new WeakReference[32];
        private static readonly int[] Kinds=new int[32];
        private static uint _retired;
        private static long _preparing, _beginManaged, _endManaged, _afterManaged;
        internal static void BeforePlay() { if (Detailed) _preparing=GC.GetTotalMemory(false); }
        internal static void Ready() { if (Detailed) _beginManaged=GC.GetTotalMemory(false); }
        internal static void ExitBegin() { if (Detailed) _endManaged=GC.GetTotalMemory(false); }
        internal static void ExitEnd()
        {
            _postSong=true;
            if (!Detailed) return;
            _afterManaged=GC.GetTotalMemory(false);
            try
            {
                int alive=0,games=0,selection=0,results=0;
                for(int i=0;i<OldPages.Length;++i)
                {
                    if(OldPages[i]?.IsAlive!=true)continue;
                    ++alive;
                    if(Kinds[i]==(int)SinMod.Api.GamePhase.Game) ++games;
                    if(Kinds[i]==(int)SinMod.Api.GamePhase.MusicSelect) ++selection;
                    if(Kinds[i]==(int)SinMod.Api.GamePhase.Result) ++results;
                }
                AmeLog.Info($"[Footprint] setup={_preparing} ready={_beginManaged} exit={_endManaged} released={_afterManaged} used={Profiler.GetMonoUsedSizeLong()} reserved={Profiler.GetMonoHeapSizeLong()} observed={Math.Min(_retired,32u)} alive={alive} games={games} selection={selection} results={results}");
            }
            catch(Exception e) { AmeLog.Warn("[Footprint] unavailable",e); }
        }
        internal static MemorySample Read()
        {
            long managed = GC.GetTotalMemory(false);
            var sample = new MemorySample { Managed = managed, Unity = -1, Private = -1, WorkingSet = -1,
                Driver = -1, Available = -1, Video = -1, VideoBudget = -1, MonoReserved=-1, UnityReserved=-1, CommitAvailable=-1 };
            var system = Ame.Platform.MemoryHeadroom.Read();
            sample.Available=system.Physical;
            sample.CommitAvailable=system.Commit;
            var process = new ProcessMemory { Size = (uint)Marshal.SizeOf(typeof(ProcessMemory)) };
            if (K32GetProcessMemoryInfo(new IntPtr(-1), ref process, process.Size))
            {
                sample.Private = (long)process.Private.ToUInt64();
                sample.WorkingSet = (long)process.Working.ToUInt64();
            }
            // The graphics driver allocation is not local GPU residency.
            long unity = Profiler.GetTotalAllocatedMemoryLong();
            if (unity > 0) sample.Unity = unity;
            long monoReserved=Profiler.GetMonoHeapSizeLong();
            if (monoReserved>0) sample.MonoReserved=monoReserved;
            long unityReserved=Profiler.GetTotalReservedMemoryLong();
            if (unityReserved>0) sample.UnityReserved=unityReserved;
            long driver = Profiler.GetAllocatedMemoryForGraphicsDriver();
            if (driver > 0) sample.Driver = driver;
            FrameEvents.Video(ref sample);
            return sample;
        }

        internal static void Install(Harmony harmony)
        {
            if (!StartupLoad.Supported || Environment.GetEnvironmentVariable("AME_ORIGINAL_CLEANUP") == "1") return;
            var site = AccessTools.DeclaredMethod(typeof(MAI2System.SystemConfig), "unloadUnusedAndGC", Type.EmptyTypes);
            if (site == null || site.ReturnType != typeof(void)) return;
            harmony.Patch(site, transpiler: new HarmonyMethod(typeof(MemoryMaintenance), nameof(ObserveUnload)));
            _installed = true;
        }

        internal static void Attach() => Application.lowMemory += LowMemory;
        internal static void Detach()
        {
            Application.lowMemory -= LowMemory;
            if (_pending != null) _pending.completed -= Completed;
            _pending = null;
            ChartJackets.CancelSelection();
        }
        private static void LowMemory() { _pressure = true; Plan.LowMemory(); }
        internal static void Retired(object instance,int kind)
        {
            Plan.Retired();
            if (!Detailed) return;
            uint i=_retired++%32;
            OldPages[i]=new WeakReference(instance);
            Kinds[i]=kind;
        }

        // Poll infrequently, and never do OS / profiler queries on an active
        // gameplay frame. Trimming only relinquishes the cache's own roots.
        internal static void Tick()
        {
            if (_disabled) return;
            if (_pending != null && _pending.isDone) Completed(_pending);
            if (ModHost.AmePluginHost.Lifecycle?.Pages.CanMaintain != true || !DualSide.CanMaintain) return;
            long now = Stopwatch.GetTimestamp();
            if (!_unreported && !_pressure && !_postSong && now - _lastCheck < 2 * Clock) return;
            _lastCheck = now;
            try
            {
                var sample = Read();
                FlushCompletion(sample);
                _budget = _pressure ? 24 : sample.CoverBudget;
                _allowPrefetch = !_pressure && sample.Prefetch(_allowPrefetch);
                if (!_allowPrefetch)
                {
                    ChartJackets.CancelSelection();
                    ScreenAssets.Result.Release();
                }
                _pressure = false;
                ChartJackets.Maintain(_budget);
                if (!_measured || _postSong || _wasTight!=sample.Tight)
                {
                    _measured = true;
                    _wasTight=sample.Tight;
                    Report(_postSong?"sample afterSong=1":"sample", sample);
                    _postSong=false;
                }
            }
            catch (Exception ex) { Fallback(ex); }
        }

        private static void Fallback(Exception e)
        {
            _disabled = true;
            Plan.Failed();
            AmeLog.Warn("[Memory] original cleanup retained", e);
        }

        private struct CleanupCall
        {
            internal long Begin;
            internal bool ManagedOnly;
        }

        // Adapt exactly the known four instructions. Preserve the game's
        // own GC.Collect at its call site. No shared "skip next" flag across
        // nested requests and no extra collections scheduled by AME.
        private static IEnumerable<CodeInstruction> ObserveUnload(IEnumerable<CodeInstruction> code, ILGenerator generator)
        {
            var body = new List<CodeInstruction>(code);
            var unload = AccessTools.DeclaredMethod(typeof(Resources), nameof(Resources.UnloadUnusedAssets));
            var collect = AccessTools.DeclaredMethod(typeof(GC), nameof(GC.Collect), Type.EmptyTypes);
            if (body.Count != 4 || !body[0].Calls(unload) || body[1].opcode != OpCodes.Pop ||
                !body[2].Calls(collect) || body[3].opcode != OpCodes.Ret ||
                body.Exists(i => i.labels.Count != 0 || i.blocks.Count != 0))
                throw new NotSupportedException("Unrecognized cleanup method");

            var call = generator.DeclareLocal(typeof(CleanupCall));
            var done = generator.DefineLabel();
            body[3].labels.Add(done);
            yield return new CodeInstruction(OpCodes.Ldloca, call);
            yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(MemoryMaintenance), nameof(Begin)));
            yield return new CodeInstruction(OpCodes.Brfalse, done);
            yield return body[2];
            yield return new CodeInstruction(OpCodes.Ldloc, call);
            yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(MemoryMaintenance), nameof(Collected)));
            yield return body[3];
        }

        private static bool Begin(out CleanupCall call)
        {
            call = default;
            if (!_disabled && _installed)
            {
                try
                {
                    if (_pending != null && _pending.isDone) Completed(_pending);
                    if (GarbageCollector.GCMode == GarbageCollector.Mode.Disabled) return false;
                    var sample = Read();
                    FlushCompletion(sample);
                    var action = Plan.Decide(false, sample);
                    bool managed = action == CleanupPlan.Action.ManagedOnly;
                    if (Detailed || managed || action == CleanupPlan.Action.Run)
                        AmeLog.Info($"[Memory] request={action} reason={Plan.Reason} {sample}");
                    if (!managed && action != CleanupPlan.Action.Run)
                    {
                        AmeLog.Info($"[Memory] coalesced={action} count={Plan.Merged}");
                        return false;
                    }
                    if (!managed) ChartJackets.Maintain(_pressure ? 24 : sample.CoverBudget);
                    call = new CleanupCall { Begin = Stopwatch.GetTimestamp(), ManagedOnly = managed };
                }
                catch (Exception ex) { Fallback(ex); }
            }
            if (!call.ManagedOnly) Submit();
            return true;
        }

        private static void Submit()
        {
            long start = Stopwatch.GetTimestamp();
            var request = Resources.UnloadUnusedAssets();
            if (request == null || _disabled || !_installed) return;
            try
            {
                Plan.Submitted();
                _submitted = start;
                FrameEvents.Cleanup(1, (Stopwatch.GetTimestamp() - start) * 1000000L / Clock);
                _pending = request;
                request.completed += Completed;
            }
            catch (Exception ex) { Fallback(ex); }
        }

        private static void Collected(CleanupCall call)
        {
            if (call.Begin == 0) return;
            try
            {
                long elapsed = (Stopwatch.GetTimestamp() - call.Begin) * 1000000L / Clock;
                if (call.ManagedOnly) Plan.Collected(GC.GetTotalMemory(false));
                FrameEvents.Cleanup(call.ManagedOnly ? 4u : 2u, elapsed);
                AmeLog.Info($"[Memory] synchronousUs={elapsed} managedOnly={call.ManagedOnly}");
            }
            catch (Exception ex) { Fallback(ex); }
        }

        private static void Completed(AsyncOperation request)
        {
            if (request == null || !ReferenceEquals(_pending, request)) return;
            _pending = null;
            try
            {
                request.completed -= Completed;
                _completionUs = (Stopwatch.GetTimestamp() - _submitted) * 1000000L / Clock;
                _unreported = true;
                FrameEvents.Cleanup(3, _completionUs);
            }
            catch (Exception ex) { Fallback(ex); }
        }

        // Completion can arrive on a gameplay frame. Publish the timestamp
        // immediately, sample process memory only at the next safe point.
        private static void FlushCompletion(MemorySample sample)
        {
            if (!_unreported) return;
            _unreported = false;
            Plan.Complete(sample);
            Report("unloadUs=" + _completionUs, sample);
        }

        private static void Report(string reason,MemorySample sample) =>
            AmeLog.Info($"[Memory] {reason} completed={Plan.Completed} merged={Plan.Merged} {sample} {ChartJackets.Statistics}");
    }
}
