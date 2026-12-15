using System;
using System.IO;
using Ame.Packages;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;

namespace AmeRuntime.ModHost
{
    // A package offers a palette or a data-only theme. The renderer has no
    // dependency on a mod assembly or on user script types.
    internal static class ThemeService
    {
        private static Owner _active;
        private static string _wanted;
        private static readonly List<SelectionLayers> Layers=new List<SelectionLayers>();
        private static SelectionLayers _page;
        private static bool _inspect;
        private static long _painted;

        private sealed class Owner : IDisposable
        {
            internal readonly ThemeSpec Theme;
            internal readonly int Source;
            internal Owner(ThemeSpec theme,int source) { Theme=theme; Source=source; }
            public void Dispose()
            {
                if (!ReferenceEquals(_active,this)) return;
                _active=null;
                Clear();
                Array.Clear(Cache,0,Cache.Length);
            }
        }

        internal static void Begin()
        {
            _inspect=Patches.PlayProbe.Enabled || Environment.GetEnvironmentVariable("AME_THEME_INSPECT")=="1";
            _wanted="auto";
            try
            {
                _wanted=Environment.GetEnvironmentVariable("AME_THEME_PREVIEW") ?? ThemeSpec.Preference(Boot.RootDir);
                if (_wanted=="auto" || _wanted=="off") return;
                _active=new Owner(ThemeSpec.Installed(Boot.RootDir,_wanted),1);
            }
            catch (Exception ex)
            {
                _wanted="auto";
                AmeLog.Warn("[Theme] 选中的主题不可用，恢复默认配色。"+ex.GetType().Name);
            }
        }

        internal static void Offer(PluginScope scope)
        {
            string file=scope.Unit.Spec.ThemeFile;
            if (_wanted!="auto" || _active!=null || string.IsNullOrEmpty(file)) return;
            try
            {
                var spec=ThemeSpec.Read(PackagePaths.Under(scope.Unit.Folder,file),scope.PackageRoot);
                if (!PackagePaths.Names.Equals(scope.Id,spec.Id)) throw new InvalidDataException();
                var owner=new Owner(spec,2);
                _active=owner;
                scope.Track(owner);
            }
            catch (Exception ex) { AmeLog.Warn("[Theme] 插件主题不可用，保留插件其它功能。"+ex.GetType().Name); }
        }

        internal static void Bind(Harmony harmony)
        {
            try
            {
                var spec=_active?.Theme;
                if (spec?.Surfaces.Count>0)
                    harmony.Patch(AccessTools.DeclaredMethod(typeof(Image),"OnPopulateMesh",new[]{typeof(VertexHelper)}),
                        postfix:new HarmonyMethod(typeof(ThemeService),nameof(Paint)));
                AmeLog.Info($"[Theme] source={_active?.Source??0} roles={spec?.Roles.Count??0} surfaces={spec?.Surfaces.Count??0} inspect={(_inspect?1:0)}");
            }
            catch (Exception ex) { AmeLog.Warn("[Theme] 保留原有界面颜色。"+ex.GetType().Name); }
        }

        internal static void Show(PageFlow.Page page,Process.MusicSelectProcess process)
        {
            if (_active==null && !_inspect) return;
            _page=null;
            try
            {
                if (_active?.Theme.Surfaces.Count>0) AmeLog.Info($"[Theme] visit={page.Id} painted={_painted}");
                if (!_inspect && !(_active?.Theme.Roles.Count>0)) return;
                // Retiring an older visit only affects its own objects.
                var layers=page.Own(new SelectionLayers(page.Id,_active?.Theme,_active?.Source??0,_inspect,Remove));
                if (layers==null) return;
                Layers.Add(layers);
                _page=layers;
                layers.Attach(process);
            }
            catch (Exception ex) { FailPage(ex); }
        }

        private static void Remove(SelectionLayers page)
        {
            Layers.Remove(page);
            if (_page==page) _page=null;
        }

        private static void Clear()
        {
            while (Layers.Count>0) Layers[Layers.Count-1].Dispose();
        }

        internal static void Tick()
        {
            if (_page==null) return;
            try { _page.Tick(); }
            catch (Exception ex) { FailPage(ex); }
        }

        private static void FailPage(Exception ex)
        {
            _page?.Dispose();
            AmeLog.Warn("[Theme] 已停用本页装饰。"+ex.GetType().Name);
        }

        internal static void Stop()
        {
            _active?.Dispose();
            Clear();
            _painted=0;
        }

        // Fixed-size, direct-mapped cache. A recycled Unity id never inherits
        // a previous texture's eligibility. No texture is kept alive here.
        private struct Slot { internal WeakReference Texture; internal bool Eligible; }
        private static readonly Slot[] Cache=new Slot[512];

        private static bool Eligible(ThemeSpec theme,Texture texture)
        {
            ref var slot=ref Cache[(texture.GetInstanceID()>>1)&511];
            if (!ReferenceEquals(slot.Texture?.Target,texture))
            {
                slot.Eligible=theme.Surfaces.Contains(texture.name);
                if (slot.Texture==null) slot.Texture=new WeakReference(texture);
                else slot.Texture.Target=texture;
            }
            return slot.Eligible;
        }

        private static void Paint(Image __instance,VertexHelper __0)
        {
            var spec=_active?.Theme;
            if (spec==null) return;
            try
            {
                var sprite=__instance.sprite;
                if (!sprite) return;
                var texture=sprite.texture;
                if (!texture || !Eligible(spec,texture)) return;
                var v=default(UIVertex);
                Color32 last=default,output=default;
                for (int i=0;i<__0.currentVertCount;i++)
                {
                    __0.PopulateUIVertex(ref v,i);
                    Color32 c=v.color;
                    if (i==0 || c.r!=last.r || c.g!=last.g || c.b!=last.b)
                    {
                        last=c;
                        output=Map(spec,c);
                    }
                    output.a=c.a;
                    v.color=output;
                    __0.SetUIVertex(v,i);
                }
                _painted++;
            }
            catch (Exception ex)
            {
                _active?.Dispose();
                AmeLog.Warn("[Theme] 调色已停止。"+ex.GetType().Name);
            }
        }

        private static Color32 Map(ThemeSpec spec,Color32 c)
        {
            Color.RGBToHSV(c,out float h,out float s,out float value);
            if (s<0.15f) return c;
            float degrees=h*360;
            foreach (var band in spec.Palette)
            {
                if (degrees<band.From || degrees>=band.Until) continue;
                float hue=(band.To+(degrees-band.From)*band.Spread)/360f;
                var x=Color.HSVToRGB(hue-Mathf.Floor(hue),Mathf.Min(1,s*band.Saturation),value);
                return new Color32((byte)(x.r*255),(byte)(x.g*255),(byte)(x.b*255),c.a);
            }
            return c;
        }
    }
}
