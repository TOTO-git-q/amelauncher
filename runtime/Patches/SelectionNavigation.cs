using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Manager;
using Monitor;
using Process;
using Process.SubSequence;
using AmeRuntime.ModHost;
using Area=Manager.InputManager.TouchPanelArea;
using Button=Manager.InputManager.ButtonSetting;

namespace AmeRuntime.Patches
{
    internal static class SelectionNavigation
    {
        private static readonly MethodInfo Freedom = AccessTools.PropertyGetter(typeof(GameManager),nameof(GameManager.IsFreedomMode));
        private static bool _tailReady, _shortcuts;
        private static int _counts;

        private sealed class Players : IDisposable
        {
            internal readonly CategoryPress[] Keys={new CategoryPress(),new CategoryPress()};
            public Players() { }
            public void Dispose() { foreach (var press in Keys) press.Reset(); }
        }

        internal static void Install(Harmony h)
        {
            if(!StartupLoad.Supported)return;
            var update=AccessTools.DeclaredMethod(typeof(GenreSelectSequence),"Update");
            var scrolling=AccessTools.DeclaredMethod(typeof(MusicSelectSequence),"Update");
            HarmonyMethod Hook(string name)=>new HarmonyMethod(typeof(SelectionNavigation),name);
            // Previously installed packages can still supply the legacy
            // handler. Never sample a press or adjust a count twice.
            if (!LegacyPlayOptions.Handles(update,"GenreTailFix"))
            {
                MethodInfo co=AccessTools.DeclaredMethod(typeof(MusicSelectMonitor),"PlayCoroutine");
                var sites=new MethodInfo[]{update,
                    AccessTools.DeclaredMethod(typeof(GenreSelectSequence),"CheckButton"),
                    AccessTools.DeclaredMethod(typeof(MusicSelectMonitor),"OnStartGenreSelect"),
                    co==null ? null : AccessTools.EnumeratorMoveNext(co)};
                if (Freedom!=null && Array.TrueForAll(sites,s=>s!=null))
                {
                    _counts=0;
                    foreach (var method in sites) h.Patch(method,transpiler:Hook(nameof(UseExistingTail)));
                    _tailReady=_counts==5;
                }
            }

            if (LegacyPlayOptions.CategoryKeys && scrolling!=null && !LegacyPlayOptions.Handles(scrolling,"MusicSelectCategoryInput"))
            {
                h.Patch(AccessTools.DeclaredMethod(typeof(MusicSelectSequence),"OnStartSequence"),prefix:Hook(nameof(Reset)));
                h.Patch(scrolling,prefix:Hook(nameof(Begin)),transpiler:Hook(nameof(AtCategoryBranches)),
                    finalizer:Hook(nameof(End)));
            }
            AmeLog.Info($"[Selection] categoryChecks={(_tailReady?_counts:0)} keys={(_shortcuts?1:0)}");
        }

        private static bool IncludeTail()
        {
            bool free=GameManager.IsFreedomMode;
            if (!_tailReady || free) return free;
            var owner=AmePluginHost.Lifecycle.Pages.Newest(SinMod.Api.GamePhase.MusicSelect)?.Owner as MusicSelectProcess;
            try { return CategoryPress.KeepLast(free,owner?.IsConnectCategoryEnable); }
            catch(Exception) { return free; }
        }

        private static IEnumerable<CodeInstruction> UseExistingTail(IEnumerable<CodeInstruction> code)
        {
            var all=new List<CodeInstruction>(code);
            for(int i=2;i+5<all.Count;++i)
            {
                if(!all[i].Calls(Freedom) || !all[i-1].IsStloc() ||
                   !(all[i-2].operand is MethodInfo before) || before.Name!="get_Count" ||
                   (all[i+1].opcode!=OpCodes.Brtrue && all[i+1].opcode!=OpCodes.Brtrue_S) ||
                   !all[i+2].IsLdloc() || all[i+3].opcode!=OpCodes.Ldc_I4_1 ||
                   all[i+4].opcode!=OpCodes.Sub || !all[i+5].IsStloc())continue;
                all[i].operand=AccessTools.DeclaredMethod(typeof(SelectionNavigation),nameof(IncludeTail));
                ++_counts;
            }
            return all;
        }

        // No references to retired sequences. The original Update still
        // decides whether to scroll and performs sound and rate changes.
        private static CategoryPress Press(int player,object owner=null)
        {
            if (!_shortcuts || (uint)player>=2u)return null;
            var page=AmePluginHost.Lifecycle.Pages.Current;
            if(page?.Kind!=SinMod.Api.GamePhase.MusicSelect || (owner!=null && !ReferenceEquals(page.Owner,owner)))return null;
            return page.Resource<Players>().Keys[player];
        }
        private static void Reset(int ___PlayerIndex,IMusicSelectProcessProcessing ___ProcessProcessing) =>
            Press(___PlayerIndex,___ProcessProcessing)?.Reset();

        private static void Begin(MusicSelectSequence __instance,int ___PlayerIndex,
            IMusicSelectProcessProcessing ___ProcessProcessing,out CategoryPress __state)
        {
            int p=___PlayerIndex;
            __state=Press(p,___ProcessProcessing);
            if(__state==null)return;
            try
            {
                if(!(___ProcessProcessing is MusicSelectProcess menu) || !__instance.IsValidity ||
                    menu.SharedIsInputLock || menu.IsInputLocking(p))
                { __state.Reset(); return; }
                __state.Begin(UnityEngine.Time.realtimeSinceStartup*1000.0,true,
                    InputManager.GetButtonDown(p,Button.Button02),InputManager.GetButtonDown(p,Button.Button07),
                    InputManager.GetButtonPush(p,Button.Button02),InputManager.GetButtonPush(p,Button.Button07),
                    InputManager.GetTouchPanelAreaDown(p,Area.A2),InputManager.GetTouchPanelAreaDown(p,Area.A7));
            }
            catch(Exception e)
            {
                __state.Reset();
                _shortcuts=false;
                AmeLog.Warn("[Selection] original category controls retained",e);
            }
        }
        private static void End(CategoryPress __state) => __state?.End();

        private static bool Read(int player,Area area)
        {
            bool stock=InputManager.GetTouchPanelAreaDown(player,area);
            return Press(player)?.Resolve(stock,area==Area.E2 ? 1 : -1) ?? stock;
        }

        private static IEnumerable<CodeInstruction> AtCategoryBranches(IEnumerable<CodeInstruction> source)
        {
            var code=new List<CodeInstruction>(source);
            var read=AccessTools.DeclaredMethod(typeof(InputManager),"GetTouchPanelAreaDown",new[]{typeof(int),typeof(Area)});
            int right=-1,left=-1;
            for(int i=1;i<code.Count;++i)
            {
                if(!code[i].Calls(read))continue;
                if(code[i-1].LoadsConstant((int)Area.E2)) { if(right>=0)return code; right=i; }
                if(code[i-1].LoadsConstant((int)Area.E8)) { if(left>=0)return code; left=i; }
            }
            if(right<0 || left<0)return code;
            code[right].operand=code[left].operand=AccessTools.DeclaredMethod(typeof(SelectionNavigation),nameof(Read));
            _shortcuts=true;
            return code;
        }
    }
}
