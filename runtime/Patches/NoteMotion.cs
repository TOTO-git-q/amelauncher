using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using NotesManager=Manager.NotesManager;

namespace AmeRuntime.Patches
{
    // Read the player's clock once, after its normal update. Interpose only
    // at the visual arithmetic, never at a timing getter or a judge method.
    internal static class NoteMotion
    {
        private static bool _observed, _enabled;
        private static int _patched;
        [PerSide] private static bool _playing;
        [PerSide] private static VisualStepClock _clock;
        [PerSide] private static int _samples, _resets, _heads, _touch, _stars, _adjusted, _unmatched;
        [PerSide] private static double _sourceTotal, _visualTotal, _maxChange;
        [PerSide] private static int[] SourceError=new int[251], VisualError=new int[251];

        internal static void Install(Harmony h)
        {
            if (!StartupLoad.Supported) return;
            h.Patch(AccessTools.DeclaredMethod(typeof(NotesManager),nameof(NotesManager.UpdateTimer),Type.EmptyTypes),
                postfix:new HarmonyMethod(typeof(NoteMotion),nameof(Sample)));
            _observed=true;
            if (Environment.GetEnvironmentVariable("AME_SESSION_NOTE_CLOCK")!="60") return;
            var assembly=typeof(NotesManager).Assembly;
            var methods=new List<MethodInfo>();
            foreach (var typeName in new[]{"NoteBase","TouchNoteB","SlideRoot","SlideFan"})
            {
                var type=assembly.GetType("Monitor."+typeName,false);
                if (type==null) return;
                var method=AccessTools.DeclaredMethod(type,typeName.StartsWith("Slide",StringComparison.Ordinal)
                    ? "MoveStarLane" : "GetNoteYPosition", Type.EmptyTypes);
                if (method==null) return;
                methods.Add(method);
            }
            _patched=0;
            foreach (var method in methods)
                h.Patch(method,transpiler:new HarmonyMethod(typeof(NoteMotion),nameof(Interpolate)));
            if (_patched!=methods.Count) { AmeLog.Info("[Motion] unrecognized draw path, using game time"); return; }
            _enabled=true;
            AmeLog.Info("[Motion] native portrait 60 Hz, position interpolation only");
        }

        internal static void Begin()
        {
            if (!_observed) return;
            _clock=default;
            _samples=_resets=_heads=_touch=_stars=_adjusted=_unmatched=0;
            _sourceTotal=_visualTotal=_maxChange=0;
            Array.Clear(SourceError,0,SourceError.Length);
            Array.Clear(VisualError,0,VisualError.Length);
            _playing=true;
        }

        private static void Sample()
        {
            if (!_playing) return;
            float source=NotesManager.GetCurrentMsec();
            float lastSource=_clock.Source, lastDraw=_clock.Visual;
            if(!_enabled) { FrameEvents.NoteClock(source,source,0); return; }
            float draw=_clock.Sample(source);
            FrameEvents.NoteClock(source,draw,source==lastSource ? 3u : _clock.Continuous ? 1u : 2u);
            if (!PlayProbe.Enabled || source<=0 || lastSource<=0 || source==lastSource) return;
            if (!_clock.Continuous) _resets++;
            _samples++;
            double raw=Math.Abs(source-lastSource-VisualStepClock.Period);
            double visual=Math.Abs(draw-lastDraw-VisualStepClock.Period);
            _sourceTotal+=raw;
            _visualTotal+=visual;
            _maxChange=Math.Max(_maxChange,Math.Abs(source-draw));
            SourceError[Math.Min(250,(int)Math.Ceiling(raw*10))]++;
            VisualError[Math.Min(250,(int)Math.Ceiling(visual*10))]++;
        }

        private static int P95(int[] histogram)
        {
            int need=(_samples*95+99)/100;
            for (int i=0;i<histogram.Length;i++)
                if ((need-=histogram[i])<=0) return i*100;
            return 25000;
        }

        internal static void End()
        {
            if (!_playing) return;
            _playing=false;
            if (!PlayProbe.Enabled || _samples==0) return;
            int meanRaw=(int)Math.Round(_sourceTotal*1000/_samples);
            int meanDraw=(int)Math.Round(_visualTotal*1000/_samples);
            AmeLog.Info($"[Probe] motion samples={_samples} resets={_resets} rawMeanUs={meanRaw} drawMeanUs={meanDraw} rawP95Us={P95(SourceError)} drawP95Us={P95(VisualError)} maxAdjustUs={(int)Math.Round(_maxChange*1000)} heads={_heads} touchDraws={_touch} stars={_stars} adjusted={_adjusted} unmatched={_unmatched}");
        }

        private static float Draw(float raw)
        {
            if (!_playing || !_enabled) return raw;
            if (raw!=_clock.Source)
            {
                if (PlayProbe.Enabled) _unmatched++;
                return raw;
            }
            if (PlayProbe.Enabled && raw!=_clock.Visual) _adjusted++;
            return _clock.Visual;
        }
        private static float Head(float raw) { if (PlayProbe.Enabled) _heads++; return Draw(raw); }
        private static float Touch(float raw) { if (PlayProbe.Enabled) _touch++; return Draw(raw); }
        private static float Star(float raw) { if (PlayProbe.Enabled) _stars++; return Draw(raw); }

        // This version computes head progress after setting NoteStat. Leave
        // the time used for state/visibility transitions completely intact.
        // Both MoveStarLane methods only animate transforms and sprite color.
        private static IEnumerable<CodeInstruction> Interpolate(IEnumerable<CodeInstruction> instructions,MethodBase original)
        {
            var code=new List<CodeInstruction>(instructions);
            string name=original.DeclaringType.Name;
            bool head=name=="NoteBase", touch=name=="TouchNoteB";
            var timer=AccessTools.DeclaredMethod(typeof(NotesManager),nameof(NotesManager.GetCurrentMsec),Type.EmptyTypes);
            if (code.Count<10 || !code[0].Calls(timer) || code[1].opcode!=OpCodes.Stloc_0) return code;
            int at=-1;
            for (int i=0;i<code.Count-4;i++)
            {
                bool match;
                if (head)
                    match=i>=3 && code[i].opcode==OpCodes.Ldloc_0 && code[i-1].opcode==OpCodes.Add &&
                          code[i-2].opcode==OpCodes.Mul && code[i+1].opcode==OpCodes.Sub;
                else if (touch)
                    match=code[i].opcode==OpCodes.Ldloc_0 && code[i+1].opcode==OpCodes.Ldarg_0 &&
                          (code[i+2].operand as FieldInfo)?.Name=="StartMsec" &&
                          (code[i+4].operand as MethodInfo)?.Name=="GetTouchDispTimes";
                else match=code[i].Calls(timer);
                if (!match) continue;
                if (at!=-1) return code;
                at=i;
            }
            if (at<0) return code;
            var helper=AccessTools.DeclaredMethod(typeof(NoteMotion),head?nameof(Head):touch?nameof(Touch):nameof(Star));
            code.Insert(at+1,new CodeInstruction(OpCodes.Call,helper));
            _patched++;
            return code;
        }
    }
}
