using System;
using System.Reflection;
using HarmonyLib;
using Monitor;
using Ame.Api;

namespace AmeRuntime.ModHost
{
    // The hot path is a mask read. There is no plugin invocation during
    // judgement. Only build the presentation adapter on first use.
    internal sealed class HitFeedback
    {
        private int _perfect, _critical;
        private readonly Harmony _owner;
        private bool _bound;
        internal HitBurst Hidden { get; private set; }

        internal HitFeedback(Harmony owner) => _owner=owner;

        internal IDisposable Hide(HitBurst kinds)
        {
            if (kinds==HitBurst.None || (kinds & ~(HitBurst.Perfect|HitBurst.Critical))!=0)
                throw new ArgumentOutOfRangeException(nameof(kinds));
            if (!_bound && _owner!=null) Bind();
            Adjust(kinds,1);
            return new CallbackDisposable(()=>Adjust(kinds,-1));
        }

        private void Adjust(HitBurst kinds,int delta)
        {
            if ((kinds & HitBurst.Perfect)!=0) _perfect+=delta;
            if ((kinds & HitBurst.Critical)!=0) _critical+=delta;
            Hidden=(_perfect>0 ? HitBurst.Perfect : 0) | (_critical>0 ? HitBurst.Critical : 0);
        }

        private void Bind()
        {
            if (!Patches.StartupLoad.Supported)
                throw new NotSupportedException("This game build has no verified hit feedback adapter.");
            var names = new[]{"Initialize","InitializeEx","InitializeCenter","InitializeHold","InitializeBreak","FinishHold"};
            var sites = new MethodInfo[names.Length];
            for(int i=0;i<sites.Length;++i)
            {
                sites[i]=AccessTools.DeclaredMethod(typeof(TouchEffect),names[i],new[]{typeof(NoteJudge.ETiming)});
                if(sites[i]==null || sites[i].IsStatic || sites[i].ReturnType!=typeof(void))
                    throw new MissingMethodException(typeof(TouchEffect).FullName,names[i]);
            }
            int n=0;
            try
            {
                for(;n<sites.Length;++n)
                    _owner.Patch(sites[n],prefix:new HarmonyMethod(typeof(HitFeedback),
                        names[n]=="FinishHold" ? nameof(EndHold) : nameof(Draw)));
                _bound=true;
            }
            catch
            {
                while(n>0)
                {
                    --n;
                    _owner.Unpatch(sites[n],HarmonyPatchType.Prefix,_owner.Id);
                }
                throw;
            }
        }

        private static bool Draw(NoteJudge.ETiming __0)
        {
            var hidden=AmePluginHost.Feedback.Hidden;
            if(hidden==HitBurst.None)return true;
            switch (NoteJudge.ConvertJudge(__0))
            {
                case NoteJudge.JudgeBox.Perfect:return (hidden & HitBurst.Perfect)==0;
                case NoteJudge.JudgeBox.Critical:return (hidden & HitBurst.Critical)==0;
                default:return true;
            }
        }

        private static bool EndHold(TouchEffect __instance,NoteJudge.ETiming __0)
        {
            if(Draw(__0))return true;
            // The normal path also stops the looping hold effect. Suppress
            // only the release burst, never the stop.
            __instance.StopHoldPlay();
            return false;
        }
    }
}
