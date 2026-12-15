using System;
using System.Collections.Generic;
using System.IO;
using Ame.Packages;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace AmeRuntime.ModHost
{
    // Only the adapter knows scene paths. A theme receives no access to
    // transforms, input, click handlers, song names or account data.
    internal sealed class SelectionLayers : IDisposable
    {
        private static readonly string[] Paths={
            null,
            "Null_GenreControll",
            "Null_SelectorBackgroundTarget/UI_MSS_GenreSelect(Clone)/Null_UI_MSS_GenreSelect/UI_SelectorBG/Null_CanvasGroup/Null_Indicator",
            "UI_CMN_TitleBase",
            "UI_CMN_TitleBase/Null_UI_CMN_TitleBase",
            "Null_SelectorBackgroundTarget",
            ""
        };

        private sealed class Anchor
        {
            internal int Side,Role;
            internal Transform Slot;
            internal CanvasGroup[] Groups;
            internal int Previous=-1;
            internal RectTransform Surface;
            internal MaskableGraphic View;
            internal Decoration Spec;
            internal Color Tint;
            internal float PreviousAlpha=-1;
        }

        private readonly List<Anchor> _anchors=new List<Anchor>(12);
        private readonly List<Object> _owned=new List<Object>();
        private readonly Dictionary<string,Texture2D> _images=new Dictionary<string,Texture2D>();
        private readonly Dictionary<string,Font> _fonts=new Dictionary<string,Font>();
        private readonly long _visit;
        private readonly int _source;
        private readonly ThemeSpec _theme;
        private readonly bool _inspect;
        private Action<SelectionLayers> _closed;
        private float _start,_next;

        internal SelectionLayers(long visit,ThemeSpec theme,int source,bool inspect,Action<SelectionLayers> closed)
        {
            _visit=visit; _theme=theme; _source=source; _inspect=inspect; _closed=closed;
        }

        internal void Attach(Process.MusicSelectProcess process)
        {
            var monitors=process.MonitorArray;
            int mounted=0;
            if (monitors==null) return;
            for(int side=0;side<monitors.Length && side<2;side++)
            {
                if (!monitors[side] || !process.IsEntry(side)) continue;
                Transform root=monitors[side].transform.Find("Canvas/Main");
                for (int k=1;k<Paths.Length;k++)
                {
                    Decoration spec=null;
                    _theme?.Roles.TryGetValue(((ThemeRole)k).ToString(),out spec);
                    if (spec==null && !_inspect) continue;
                    var slot=!root || Paths[k].Length==0 ? root : root.Find(Paths[k]);
                    var a=new Anchor{Side=side,Role=k,Slot=slot,Spec=spec};
                    _anchors.Add(a);
                    if (slot && _inspect) a.Groups=slot.GetComponentsInParent<CanvasGroup>(true);
                    if (!slot || spec==null) continue;
                    try { Add(a); mounted++; }
                    catch (Exception ex)
                    {
                        if (a.Surface) a.Surface.gameObject.SetActive(false);
                        a.View=null;
                        AmeLog.Warn($"[Theme] 已保留原组件 role={k} "+ex.GetType().Name);
                    }
                }
            }
            _start=Time.unscaledTime;
            AmeLog.Info($"[Theme] attached={_visit} source={_source} mounted={mounted} images={_images.Count} fonts={_fonts.Count}");
            Tick();
        }

        private Font ResolveFont(string key)
        {
            if (string.IsNullOrEmpty(key)) return Resources.GetBuiltinResource<Font>("Arial.ttf");
            if (_fonts.TryGetValue(key,out var found)) return found;
            var font=Font.CreateDynamicFontFromOSFont(new[]{key,"Segoe UI","Arial"},32);
            if (font) _owned.Add(font);
            else font=Resources.GetBuiltinResource<Font>("Arial.ttf");
            return _fonts[key]=font;
        }

        private Texture2D ResolveImage(string key)
        {
            if (_images.TryGetValue(key,out var image)) return image;
            string file=PackagePaths.Under(_theme.Root,key);
            ThemeSpec.ImagePixels(file);
            image=new Texture2D(2,2,TextureFormat.RGBA32,false);
            _owned.Add(image);
            if (!image.LoadImage(File.ReadAllBytes(file),true)) throw new InvalidDataException("PNG");
            image.wrapMode=TextureWrapMode.Clamp;
            return _images[key]=image;
        }

        private void Add(Anchor a)
        {
            var d=a.Spec;
            var go=new GameObject("Ame.Theme."+(ThemeRole)a.Role,typeof(RectTransform));
            go.SetActive(false);
            var r=a.Surface=(RectTransform)go.transform;
            r.SetParent(a.Slot,false);
            if (d.Role==ThemeRole.Backdrop) r.SetAsFirstSibling();
            r.anchorMin=r.anchorMax=r.pivot=new Vector2(0.5f,0.5f);
            r.sizeDelta=new Vector2(d.Width,d.Height);
            r.anchoredPosition=new Vector2(d.X,d.Y);
            r.localScale=new Vector3(d.Scale,d.Scale,1);
            a.Tint=new Color32((byte)(d.Rgb>>16),(byte)(d.Rgb>>8),(byte)d.Rgb,255);
            if (d.Label!=null)
            {
                Text label=go.AddComponent<Text>();
                label.supportRichText=false;
                label.font=ResolveFont(d.Font);
                label.fontSize=d.FontSize;
                label.alignment=TextAnchor.MiddleCenter;
                label.text=d.Label;
                a.View=label;
            }
            else if (d.Image!=null)
            {
                RawImage image=go.AddComponent<RawImage>();
                image.texture=ResolveImage(d.Image);
                a.View=image;
            }
            else a.View=go.AddComponent<Image>();
            a.View.raycastTarget=false;
            go.SetActive(true);
        }

        private static uint Id(Object o) => o ? unchecked((uint)o.GetInstanceID()) : 0;

        private void Inspect(Anchor a)
        {
            bool active=a.Slot && a.Slot.gameObject.activeInHierarchy;
            float alpha=active?1:0;
            if (active)
                foreach (var g in a.Groups)
                {
                    if (!g || !g.enabled) continue;
                    alpha*=g.alpha;
                    if (g.ignoreParentGroups) break;
                }
            int opacity=Mathf.Clamp(Mathf.RoundToInt(alpha*1000),0,1000);
            int stamp=(active?2048:0)+opacity;
            if (a.Previous==stamp) return;
            a.Previous=stamp;
            Vector2 size=(a.Slot as RectTransform)?.rect.size??Vector2.zero;
            var parent=a.Slot?a.Slot.parent:null;
            AmeLog.Info($"[Theme] node={Id(a.Slot)} visit={_visit} side={a.Side} role={a.Role} parent={Id(parent)} active={(active?1:0)} alpha={opacity} width={Mathf.RoundToInt(Mathf.Abs(size.x))} height={Mathf.RoundToInt(Mathf.Abs(size.y))} layer={Id(a.View)} owner={(a.View?_source:0)}");
        }

        internal void Tick()
        {
            float now=Time.unscaledTime,elapsed=(now-_start)*1000;
            bool inspect=_inspect && now>=_next;
            if (inspect) _next=now+0.25f;
            foreach (var a in _anchors)
            {
                if (inspect) Inspect(a);
                if (!a.View) continue;
                var d=a.Spec;
                float t=d.FadeMs==0 ? 1 : Mathf.Clamp01(elapsed/d.FadeMs);
                float wave=d.CycleMs==0 ? 0 : Mathf.Sin(elapsed*2*Mathf.PI/d.CycleMs);
                float alpha=d.Alpha*t;
                if (d.Role==ThemeRole.Transition && d.FadeMs>0)
                    alpha*=1-Mathf.Clamp01((elapsed-d.FadeMs)/d.FadeMs);
                if (a.PreviousAlpha!=alpha)
                {
                    a.PreviousAlpha=alpha;
                    var tint=a.Tint;
                    tint.a=alpha;
                    a.View.color=tint;
                }
                if (d.Rise!=0 && (d.CycleMs!=0 || t<1 || a.Surface.anchoredPosition.y!=d.Y))
                    a.Surface.anchoredPosition=new Vector2(d.X,d.Y+d.Rise*(t-1+wave));
            }
        }

        public void Dispose()
        {
            var closed=_closed;
            if (closed==null) return;
            _closed=null;
            closed(this);
            foreach (var a in _anchors)
                if (a.Surface) Object.Destroy(a.Surface.gameObject);
            foreach (var item in _owned) if (item) Object.Destroy(item);
            _anchors.Clear(); _images.Clear(); _fonts.Clear(); _owned.Clear();
            if (_inspect) AmeLog.Info($"[Theme] detached={_visit}");
        }
    }
}
