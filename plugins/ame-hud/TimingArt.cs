using System;
using System.IO;
using Ame.Api;
using HarmonyLib;
using Monitor;
using Monitor.Game;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AmeHud
{
    internal static class TimingArt
    {
        internal static readonly Color RingColor = new Color(0xea / 255f, 0xa0 / 255f, 0xe8 / 255f, 0.92f);
        internal static readonly Color FastColor = new Color(0x52 / 255f, 0x7c / 255f, 0xe7 / 255f, 1f);
        internal static readonly Color LateColor = new Color(0xe7 / 255f, 0x52 / 255f, 0x52 / 255f, 1f);

        internal static Sprite Ring, HaloLeft, HaloRight, FastNative, LateNative;
        internal static Texture2D RingTexture, HaloLeftTexture, HaloRightTexture, FastNativeTex, LateNativeTex;
        internal static Texture2D HeartTex, MarkerTex, GlyphStrip, FastWord, LateWord;
        private static Sprite _heart, _marker;

        internal static bool EnsureLoaded(IPluginContext host)
        {
            if (Ring != null) return true;
            try
            {
                RingTexture = LoadTex("reticle.png");
                HeartTex = LoadTex("heart.png");
                _heart = MakeSprite(HeartTex);
                HaloLeftTexture = LoadTex("halo_left.png");
                HaloLeft = MakeSprite(HaloLeftTexture);
                HaloRightTexture = LoadTex("halo_right.png");
                HaloRight = MakeSprite(HaloRightTexture);
                MarkerTex = LoadTex("marker.png");
                _marker = MakeSprite(MarkerTex);
                FastNativeTex = LoadTex("fast_native.png");
                FastNative = MakeSprite(FastNativeTex);
                LateNativeTex = LoadTex("late_native.png");
                LateNative = MakeSprite(LateNativeTex);
                GlyphStrip = LoadTex("digits.png");
                FastWord = LoadTex("fast.png");
                LateWord = LoadTex("late.png");
                Ring = MakeSprite(RingTexture);
            }
            catch (Exception e)
            {
                host?.Log("TimingArt load failed: " + e.Message);
                Ring = null;
            }
            return Ring != null;
        }

        private static Texture2D LoadTex(string name)
        {
            byte[] bytes;
            using (var stream = typeof(TimingArt).Assembly.GetManifestResourceStream("AmeHud.TimingDisplay." + name))
            using (var buffer = new MemoryStream())
            {
                if (stream == null) throw new FileNotFoundException(name);
                stream.CopyTo(buffer);
                bytes = buffer.ToArray();
            }
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            ImageConversion.LoadImage(tex, bytes, false);
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.name = "AmeHud_" + name;
            Object.DontDestroyOnLoad(tex);
            return tex;
        }

        private static Sprite MakeSprite(Texture2D tex)
        {
            var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 1f);
            sprite.name = tex.name;
            Object.DontDestroyOnLoad(sprite);
            return sprite;
        }

        internal static void DisposeAll()
        {
            TimingPixelCanvas.ClearPixelCache();
            SafeDestroy(ref Ring);
            SafeDestroy(ref HaloLeft);
            SafeDestroy(ref HaloRight);
            SafeDestroy(ref FastNative);
            SafeDestroy(ref LateNative);
            SafeDestroy(ref _heart);
            SafeDestroy(ref _marker);

            SafeDestroy(ref RingTexture);
            SafeDestroy(ref HaloLeftTexture);
            SafeDestroy(ref HaloRightTexture);
            SafeDestroy(ref FastNativeTex);
            SafeDestroy(ref LateNativeTex);
            SafeDestroy(ref HeartTex);
            SafeDestroy(ref MarkerTex);
            SafeDestroy(ref GlyphStrip);
            SafeDestroy(ref FastWord);
            SafeDestroy(ref LateWord);
        }

        private static void SafeDestroy<T>(ref T obj) where T : Object
        {
            if (obj != null)
            {
                Object.Destroy(obj);
                obj = null;
            }
        }
    }

    internal static class JudgeField
    {
        private static readonly AccessTools.FieldRef<GameCtrl, bool> IsActive =
            AccessTools.FieldRefAccess<GameCtrl, bool>("isActive");
        private static readonly AccessTools.FieldRef<GameCtrl, GameObject> CentreLayer =
            AccessTools.FieldRefAccess<GameCtrl, GameObject>("_touchCLauncherLayer");
        private static readonly AccessTools.FieldRef<GameCtrl, GameObject> Outline =
            AccessTools.FieldRefAccess<GameCtrl, GameObject>("_guideEndPointObj");

        internal static bool TryGetCentre(GameCtrl field, GameMonitor.GameModeEnum mode, out Transform centre,
            out SpriteRenderer outline)
        {
            centre = null;
            outline = null;
            if (field == null || mode == GameMonitor.GameModeEnum.Advertise || !IsActive(field)) return false;
            var layer = CentreLayer(field);
            if (layer == null) return false;
            centre = layer.transform;
            var outlineObject = Outline(field);
            if (outlineObject != null) outline = outlineObject.GetComponent<SpriteRenderer>();
            return true;
        }

        internal static GameObject CreateView(string name, Transform centre)
        {
            var view = new GameObject(name);
            view.layer = centre.gameObject.layer;
            view.transform.SetParent(centre, false);
            view.transform.localPosition = new Vector3(0f, 0f, -1f);
            return view;
        }

        internal static SpriteRenderer AddSprite(Transform parent, string name, Sprite sprite, SpriteRenderer outline,
            int above, Vector3 scale)
        {
            var part = new GameObject(name);
            part.layer = parent.gameObject.layer;
            part.transform.SetParent(parent, false);
            part.transform.localScale = scale;
            var renderer = part.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            if (outline != null)
            {
                renderer.sortingLayerID = outline.sortingLayerID;
                renderer.sortingOrder = outline.sortingOrder + above;
            }
            return renderer;
        }
    }
}
