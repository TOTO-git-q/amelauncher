using System;
using System.Collections;
using HarmonyLib;
using Manager;
using Monitor;
using Monitor.ModeSelect;
using UnityEngine;
using UnityEngine.UI;

namespace AmeRuntime.Patches
{
    // Opt-in QA only. Read the existing selector and the actual textures assigned
    // to the player's controls. No screen capture, pixels, input or game settings.
    internal static class PlayProbe
    {
        internal static bool Enabled { get; private set; }
        private static readonly string[] LastMenu=new string[2];
        private static string _lastSelection;
        private static float _nextSample;
        private static System.Reflection.FieldInfo _sub, _main;

        internal static void Install(Harmony h)
        {
            if (Environment.GetEnvironmentVariable("AME_PLAY_PROBE")!="1" || !StartupLoad.Supported) return;
            h.Patch(AccessTools.DeclaredMethod(typeof(ModeSelectMonitor),"SetBigSelector"),
                postfix:new HarmonyMethod(typeof(PlayProbe),nameof(Menu)));
            _sub = AccessTools.Field(typeof(Process.MusicSelectProcess),"_currentPlayerSubSequence");
            _main = AccessTools.Field(typeof(Process.MusicSelectProcess),"_mainSequence");
            h.Patch(AccessTools.DeclaredMethod(typeof(Process.MusicSelectProcess),"OnStart"),
                postfix:new HarmonyMethod(typeof(PlayProbe),nameof(NewSelection)));
            h.Patch(AccessTools.DeclaredMethod(typeof(Process.MusicSelectProcess),"OnUpdate"),
                postfix:new HarmonyMethod(typeof(PlayProbe),nameof(Selection)));
            h.Patch(AccessTools.DeclaredMethod(typeof(TrackStartMonitor),"SetTrackStart"),
                postfix:new HarmonyMethod(typeof(PlayProbe),nameof(Intro)));
            h.Patch(AccessTools.DeclaredMethod(typeof(ResultMonitor),"SetMusicData"),
                postfix:new HarmonyMethod(typeof(PlayProbe),nameof(Result)));
            Enabled=true;
            AmeLog.Info("[Probe] monitor bindings enabled");
        }

        private static void Menu(ModeSelectMonitor __instance)
        {
            try
            {
                var monitor=Traverse.Create(__instance);
                var choices=monitor.Field("_modeSelectBaseType").GetValue() as IList;
                var allowed=monitor.Field("_modeSelectTypeEnable").GetValue() as IList;
                var cards=monitor.Field("_objModeSelectTypeListCard").GetValue() as IList;
                int center=monitor.Field("_dispCardMax").GetValue<int>()/2;
                if (choices==null || allowed==null || choices.Count==0 || allowed.Count!=choices.Count ||
                    cards==null || center<0 || center>=cards.Count) return;
                int offered=0,enabled=0;
                for(int i=0;i<choices.Count;i++)
                {
                    int value=Convert.ToInt32(choices[i]);
                    if (value<0 || value>3) continue;
                    offered|=1<<value;
                    if (allowed[i] is bool available && available) enabled|=1<<value;
                }
                string message=$"[Probe] modes offered={offered} enabled={enabled} selected={Convert.ToInt32(cards[center])}";
                int side=__instance.MonitorIndex;
                if (side<0 || side>=2) return;
                message += $" player={side} entered={(__instance._isEntry?1:0)}";
                if (LastMenu[side]==message) return;
                LastMenu[side]=message;
                AmeLog.Info(message);
            }
            catch(Exception ex) { AmeLog.Warn("[Probe] mode selector unavailable",ex); }
        }

        private static void NewSelection() { _lastSelection=null; _nextSample=0; }

        private static void Selection(Process.MusicSelectProcess __instance)
        {
            var now=Time.realtimeSinceStartup;
            if (now<_nextSample) return;
            _nextSample=now+0.15f;
            try
            {
                var lists=__instance.CombineMusicDataList;
                var menu=__instance.CurrentSelectMenu;
                var difficulty=__instance.DifficultySelectIndex;
                int c=__instance.CurrentCategorySelect, m=__instance.CurrentMusicSelect;
                if (lists==null || c<0 || c>=lists.Count || lists[c]==null || m<0 || m>=lists[c].Count ||
                    menu==null || menu.Length==0 || difficulty==null || difficulty.Length==0) return;
                var item=lists[c][m];
                int id=item?.msDetailData?.musicId ?? 0;
                string sample=$"[Probe] selection song={id} difficulty={Convert.ToInt32(difficulty[0])} category={c} index={m} step={Convert.ToInt32(menu[0])}";
                if (_sub?.GetValue(__instance) is IList sections && sections.Count>0 && _main!=null)
                    sample += $" section={Convert.ToInt32(sections[0])} state={Convert.ToInt32(_main.GetValue(__instance))}";
                if (sample==_lastSelection) return;
                _lastSelection=sample;
                AmeLog.Info(sample);
            }
            catch(Exception ex)
            {
                _nextSample=float.PositiveInfinity;
                AmeLog.Warn("[Probe] music selector unavailable",ex);
            }
        }

        private static void Intro(RawImage ____jacket) => Check("intro",____jacket);
        private static void Result(RawImage ____musicJacketImage) => Check("result",____musicJacketImage);

        private static void Check(string stage,RawImage view)
        {
            try
            {
                var selected=GameManager.SelectMusicID;
                if (view==null || selected==null || selected.Length==0 || selected[0]<=0) return;
                var texture=view.texture as Texture2D;
                var assets=AssetManager.Instance();
                bool matched=!ChartJackets.Missing(assets,texture) &&
                    (texture==assets.GetJacketTexture2D(selected[0]) || texture==assets.GetJacketThumbTexture2D(selected[0]));
                AmeLog.Info($"[Probe] {stage} song={selected[0]} matched={(matched?1:0)} size={(texture==null?0:texture.width)}");
            }
            catch (Exception ex) { AmeLog.Warn("[Probe] jacket binding unavailable",ex); }
        }
    }
}
