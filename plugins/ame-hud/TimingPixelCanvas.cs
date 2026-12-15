using System;
using System.Collections.Generic;
using UnityEngine;

namespace AmeHud
{
    internal sealed class TimingPixelCanvas
    {
        private const string GlyphChars = "0123456789+-ms±";

        // Crisp 12x12 pixel bitmap glyphs for "偏差分布" in the Windose result window header
        private static readonly ushort[][] TitleGlyphs =
        {
            // 偏
            new ushort[] { 0x108, 0x17F, 0x241, 0x27F, 0x640, 0x27F, 0x255, 0x2D5, 0x37F, 0x255, 0x255, 0x243 },
            // 差
            new ushort[] { 0x104, 0x088, 0x7FF, 0x020, 0x3FE, 0x040, 0x7FF, 0x080, 0x1FE, 0x210, 0x410, 0x1FF },
            // 分
            new ushort[] { 0x088, 0x088, 0x104, 0x104, 0x202, 0x5FD, 0x044, 0x044, 0x084, 0x084, 0x104, 0x238 },
            // 布
            new ushort[] { 0x040, 0x040, 0x7FF, 0x090, 0x110, 0x1FE, 0x292, 0x292, 0x492, 0x092, 0x096, 0x010 }
        };

        private static readonly Dictionary<Texture2D, Color32[]> Pixels = new Dictionary<Texture2D, Color32[]>();

        public readonly int W, H;
        public readonly Texture2D Texture;
        private readonly Color32[] _px, _up;

        public TimingPixelCanvas(int w, int h)
        {
            W = w;
            H = h;
            _px = new Color32[w * h];
            _up = new Color32[w * h];
            Texture = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
        }

        internal static void ClearPixelCache() => Pixels.Clear();

        public void Clear(Color32 c)
        {
            for (int i = 0; i < _px.Length; i++) _px[i] = c;
        }

        public void Set(int x, int y, Color32 c)
        {
            if ((uint)x >= (uint)W || (uint)y >= (uint)H) return;
            if (c.a == 255) { _px[y * W + x] = c; return; }
            if (c.a == 0) return;
            var d = _px[y * W + x];
            float a = c.a / 255f, da = d.a / 255f, oa = a + da * (1f - a);
            if (oa <= 0f) { _px[y * W + x] = new Color32(0, 0, 0, 0); return; }
            _px[y * W + x] = new Color32(
                (byte)((c.r * a + d.r * da * (1f - a)) / oa),
                (byte)((c.g * a + d.g * da * (1f - a)) / oa),
                (byte)((c.b * a + d.b * da * (1f - a)) / oa),
                (byte)(oa * 255f));
        }

        public void Rect(int x, int y, int w, int h, Color32 c)
        {
            for (int yy = y; yy < y + h; yy++)
                for (int xx = x; xx < x + w; xx++)
                    Set(xx, yy, c);
        }

        public void Blit(Texture2D src, RectInt from, int x, int y, Color32 tint, int scale = 1)
        {
            if (src == null) return;
            if (!Pixels.TryGetValue(src, out var s)) Pixels[src] = s = src.GetPixels32();
            for (int sy = 0; sy < from.height; sy++)
            {
                for (int sx = 0; sx < from.width; sx++)
                {
                    var p = s[(from.y + from.height - 1 - sy) * src.width + from.x + sx];
                    if (p.a == 0) continue;
                    var c = new Color32(
                        (byte)(p.r * tint.r / 255),
                        (byte)(p.g * tint.g / 255),
                        (byte)(p.b * tint.b / 255),
                        (byte)(p.a * tint.a / 255));
                    for (int dy = 0; dy < scale; dy++)
                        for (int dx = 0; dx < scale; dx++)
                            Set(x + sx * scale + dx, y + sy * scale + dy, c);
                }
            }
        }

        public void Blit(Texture2D src, int x, int y, Color32 tint, int scale = 1) =>
            Blit(src, new RectInt(0, 0, src.width, src.height), x, y, tint, scale);

        public void DrawResultWindowTitle(int x, int y, Color32 inkColor)
        {
            for (int g = 0; g < TitleGlyphs.Length; g++)
            {
                ushort[] rows = TitleGlyphs[g];
                int gx = x + g * 13;
                for (int row = 0; row < rows.Length; row++)
                {
                    ushort bits = rows[row];
                    if (bits == 0) continue;
                    for (int col = 0; col < 12; col++)
                    {
                        if ((bits & (1 << (11 - col))) != 0)
                            Set(gx + col, y + row, inkColor);
                    }
                }
            }
        }

        public int Text(string s, int x, int y, Color32 tint)
        {
            var strip = TimingArt.GlyphStrip;
            if (strip == null || string.IsNullOrEmpty(s)) return 0;
            int cw = strip.width / GlyphChars.Length, adv = cw - 2;
            for (int i = 0; i < s.Length; i++)
            {
                int g = GlyphChars.IndexOf(s[i]);
                if (g >= 0) Blit(strip, new RectInt(g * cw, 0, cw, strip.height), x + i * adv, y, tint);
            }
            return s.Length * adv + 2;
        }

        public static int TextWidth(string s)
        {
            var strip = TimingArt.GlyphStrip;
            if (strip == null || string.IsNullOrEmpty(s)) return 0;
            int cw = strip.width / GlyphChars.Length;
            return s.Length * (cw - 2) + 2;
        }

        public void Apply()
        {
            for (int y = 0; y < H; y++) Array.Copy(_px, y * W, _up, (H - 1 - y) * W, W);
            Texture.SetPixels32(_up);
            Texture.Apply(false);
        }

        public Sprite Sprite(float ppu = 1f) =>
            UnityEngine.Sprite.Create(Texture, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), ppu);

        public static Color32 C(int rgb, int a = 255) =>
            new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, (byte)a);
    }
}
