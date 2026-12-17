using System;
using Ame.Api;
using Ame.Api.Unity;

namespace AmeHud
{
    internal struct HudVisualSnapshot
    {
        public bool TimingBar;
        public bool CenterReticle;
        public bool DisableMask;
        public int CenterDisplayMode;
        public bool PixelFastLate;
    }

    internal static class HudConfig
    {
        internal static HudVisualSnapshot Read(IPluginContext host, IKernelStatus kernel)
        {
            var snap = new HudVisualSnapshot
            {
                TimingBar = true,
                CenterReticle = true,
                DisableMask = false,
                CenterDisplayMode = 1,
                PixelFastLate = false
            };

            string json = kernel != null ? kernel.ReadConfigJson() : null;
            if (!string.IsNullOrEmpty(json))
            {
                int secIdx = FindSectionObject(json, "visuals", out int secEnd);
                if (secIdx >= 0)
                {
                    if (TryReadBool(json, secIdx, secEnd, "timingBar", out bool tb)) snap.TimingBar = tb;
                    if (TryReadBool(json, secIdx, secEnd, "centerReticle", out bool cr)) snap.CenterReticle = cr;
                    if (TryReadBool(json, secIdx, secEnd, "disableMask", out bool dm)) snap.DisableMask = dm;
                }
            }

            if (host != null)
            {
                string rawMode = host.Get("centerDisplayMode", "1");
                if (int.TryParse(rawMode, out int mode))
                    snap.CenterDisplayMode = mode < 0 ? 0 : (mode > 2 ? 2 : mode);

                string rawFl = host.Get("pixelFastLate", "0");
                snap.PixelFastLate = ParseBool(rawFl, false);

                var explicitSettings = host as IPluginSettings;
                if (explicitSettings != null)
                {
                    if (explicitSettings.HasExplicitValue("timingBar"))
                        snap.TimingBar = ParseBool(host.Get("timingBar", null), snap.TimingBar);
                    if (explicitSettings.HasExplicitValue("centerReticle"))
                        snap.CenterReticle = ParseBool(host.Get("centerReticle", null), snap.CenterReticle);
                    if (explicitSettings.HasExplicitValue("disableMask"))
                        snap.DisableMask = ParseBool(host.Get("disableMask", null), snap.DisableMask);
                }
            }

            return snap;
        }

        private static bool ParseBool(string s, bool fallback)
        {
            if (string.IsNullOrWhiteSpace(s)) return fallback;
            s = s.Trim();
            if (s == "1" || string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (s == "0" || string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return fallback;
        }

        internal static int FindSectionObject(string json, string sectionName, out int endIndex)
        {
            endIndex = -1;
            int pos = 0;
            int len = json.Length;
            while (pos < len)
            {
                int q1 = FindKeyAtDepth(json, pos, len, 1, sectionName);
                if (q1 < 0) return -1;
                int colon = SkipWhitespace(json, q1, len);
                if (colon >= len || json[colon] != ':') { pos = q1 + 1; continue; }
                int brace = SkipWhitespace(json, colon + 1, len);
                if (brace >= len || json[brace] != '{') { pos = colon + 1; continue; }
                int close = FindMatchingBrace(json, brace, len);
                if (close < 0) return -1;
                endIndex = close;
                return brace;
            }
            return -1;
        }

        internal static bool TryReadBool(string json, int objStart, int objEnd, string key, out bool value)
        {
            value = false;
            if (!TryReadScalarToken(json, objStart, objEnd, key, out string token)) return false;
            if (string.Equals(token, "true", StringComparison.OrdinalIgnoreCase) || token == "1") { value = true; return true; }
            if (string.Equals(token, "false", StringComparison.OrdinalIgnoreCase) || token == "0") { value = false; return true; }
            return false;
        }

        private static bool TryReadScalarToken(string json, int objStart, int objEnd, string key, out string token)
        {
            token = null;
            int kEnd = FindKeyInObject(json, objStart, objEnd, key);
            if (kEnd < 0) return false;
            int colon = SkipWhitespace(json, kEnd, objEnd);
            if (colon >= objEnd || json[colon] != ':') return false;
            int vStart = SkipWhitespace(json, colon + 1, objEnd);
            if (vStart >= objEnd) return false;
            if (json[vStart] == '"')
            {
                int i = vStart + 1;
                while (i < objEnd)
                {
                    if (json[i] == '\\') { i += 2; continue; }
                    if (json[i] == '"') { token = json.Substring(vStart + 1, i - vStart - 1); return true; }
                    i++;
                }
                return false;
            }
            int vEnd = vStart;
            while (vEnd < objEnd && json[vEnd] != ',' && json[vEnd] != '}' && !char.IsWhiteSpace(json[vEnd]))
                vEnd++;
            token = json.Substring(vStart, vEnd - vStart);
            return token.Length > 0;
        }

        private static int FindKeyAtDepth(string json, int start, int len, int targetDepth, string key)
        {
            int depth = 0;
            bool inStr = false;
            for (int i = start; i < len; i++)
            {
                char c = json[i];
                if (inStr)
                {
                    if (c == '\\') i++;
                    else if (c == '"') inStr = false;
                    continue;
                }
                if (c == '"')
                {
                    int strEnd = ReadStringEnd(json, i + 1, len);
                    if (strEnd < 0) return -1;
                    if (depth == targetDepth && KeyEquals(json, i + 1, strEnd - (i + 1), key))
                    {
                        int after = SkipWhitespace(json, strEnd + 1, len);
                        if (after < len && json[after] == ':') return strEnd + 1;
                    }
                    i = strEnd;
                }
                else if (c == '{') depth++;
                else if (c == '}') depth--;
            }
            return -1;
        }

        private static int FindKeyInObject(string json, int objStart, int objEnd, string key)
        {
            int depth = 0;
            bool inStr = false;
            for (int i = objStart; i <= objEnd; i++)
            {
                char c = json[i];
                if (inStr)
                {
                    if (c == '\\') i++;
                    else if (c == '"') inStr = false;
                    continue;
                }
                if (c == '"')
                {
                    int strEnd = ReadStringEnd(json, i + 1, objEnd + 1);
                    if (strEnd < 0) return -1;
                    if (depth == 1 && KeyEquals(json, i + 1, strEnd - (i + 1), key))
                    {
                        int after = SkipWhitespace(json, strEnd + 1, objEnd + 1);
                        if (after <= objEnd && json[after] == ':') return strEnd + 1;
                    }
                    i = strEnd;
                }
                else if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') depth--;
            }
            return -1;
        }

        private static int FindMatchingBrace(string json, int openBrace, int len)
        {
            int depth = 0;
            bool inStr = false;
            for (int i = openBrace; i < len; i++)
            {
                char c = json[i];
                if (inStr)
                {
                    if (c == '\\') i++;
                    else if (c == '"') inStr = false;
                    continue;
                }
                if (c == '"') inStr = true;
                else if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return i;
                }
            }
            return -1;
        }

        private static int ReadStringEnd(string s, int contentStart, int len)
        {
            for (int i = contentStart; i < len; i++)
            {
                char c = s[i];
                if (c == '\\') { i++; continue; }
                if (c == '"') return i;
            }
            return -1;
        }

        private static bool KeyEquals(string s, int start, int length, string key) =>
            length == key.Length && string.Compare(s, start, key, 0, length, StringComparison.OrdinalIgnoreCase) == 0;

        private static int SkipWhitespace(string s, int index, int len)
        {
            while (index < len && char.IsWhiteSpace(s[index])) index++;
            return index;
        }
    }
}
