using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace AmeStats
{
    /// <summary>
    /// Pure mscorlib JSON writer, minimal DOM parser (for loading existing summaries.json),
    /// and atomic temp-file + File.Replace disk persistence. Zero System.Web.Extensions / Newtonsoft dependency.
    /// </summary>
    internal sealed class JsonWriter
    {
        private readonly StringBuilder _sb;
        private int _indent;
        private bool _needComma;

        internal JsonWriter(int capacity = 16384)
        {
            _sb = new StringBuilder(capacity);
        }

        public override string ToString() => _sb.ToString();

        internal void BeginObject()
        {
            BeforeValue();
            _sb.Append('{');
            _indent++;
            _needComma = false;
        }

        internal void EndObject()
        {
            _indent--;
            if (_needComma)
            {
                _sb.Append('\n');
                AppendIndent();
            }
            _sb.Append('}');
            _needComma = true;
        }

        internal void BeginArray()
        {
            BeforeValue();
            _sb.Append('[');
            _indent++;
            _needComma = false;
        }

        internal void EndArray()
        {
            _indent--;
            if (_needComma)
            {
                _sb.Append('\n');
                AppendIndent();
            }
            _sb.Append(']');
            _needComma = true;
        }

        internal void Key(string name)
        {
            if (_needComma) _sb.Append(',');
            _sb.Append('\n');
            AppendIndent();
            AppendEscaped(_sb, name);
            _sb.Append(": ");
            _needComma = false;
        }

        internal void BeginKeyObject(string name)
        {
            Key(name);
            _sb.Append('{');
            _indent++;
            _needComma = false;
        }

        internal void BeginKeyArray(string name)
        {
            Key(name);
            _sb.Append('[');
            _indent++;
            _needComma = false;
        }

        internal void Prop(string name, string value)
        {
            Key(name);
            if (value == null) _sb.Append("null");
            else AppendEscaped(_sb, value);
            _needComma = true;
        }

        internal void Prop(string name, int value)
        {
            Key(name);
            _sb.Append(value.ToString(CultureInfo.InvariantCulture));
            _needComma = true;
        }

        internal void Prop(string name, uint value)
        {
            Key(name);
            _sb.Append(value.ToString(CultureInfo.InvariantCulture));
            _needComma = true;
        }

        internal void Prop(string name, ulong value)
        {
            Key(name);
            _sb.Append(value.ToString(CultureInfo.InvariantCulture));
            _needComma = true;
        }

        internal void Prop(string name, bool value)
        {
            Key(name);
            _sb.Append(value ? "true" : "false");
            _needComma = true;
        }

        internal void Prop(string name, double value, int decimals = 3)
        {
            Key(name);
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                _sb.Append("0");
            }
            else
            {
                double rounded = Math.Round(value, decimals);
                if (rounded == 0.0) rounded = 0.0; // clear -0.0
                _sb.Append(rounded.ToString("0." + new string('#', decimals), CultureInfo.InvariantCulture));
            }
            _needComma = true;
        }

        internal void PropNullableDouble(string name, double value, int decimals = 2)
        {
            Key(name);
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                _sb.Append("null");
            }
            else
            {
                double rounded = Math.Round(value, decimals);
                if (rounded == 0.0) rounded = 0.0;
                _sb.Append(rounded.ToString("0." + new string('#', decimals), CultureInfo.InvariantCulture));
            }
            _needComma = true;
        }

        private void BeforeValue()
        {
            if (_needComma) _sb.Append(',');
            if (_indent > 0)
            {
                _sb.Append('\n');
                AppendIndent();
            }
        }

        private void AppendIndent()
        {
            for (int i = 0; i < _indent; i++) _sb.Append("  ");
        }

        internal static void AppendEscaped(StringBuilder sb, string s)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(s))
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < ' ')
                                sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            else
                                sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
        }
    }

    internal static class AtomicFile
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        internal static void WriteText(string targetPath, string content)
        {
            string dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string tmp = $"{targetPath}.{System.Diagnostics.Process.GetCurrentProcess().Id}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192))
                using (var sw = new StreamWriter(fs, Utf8NoBom))
                {
                    sw.Write(content);
                    sw.Flush();
                    fs.Flush(true);
                }

                if (File.Exists(targetPath))
                    File.Replace(tmp, targetPath, null, true);
                else
                    File.Move(tmp, targetPath);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }
    }

    internal static class MinimalJsonReader
    {
        internal static Dictionary<string, object> ParseObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            int idx = 0;
            return ReadValue(json, ref idx) as Dictionary<string, object>;
        }

        private static object ReadValue(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{') return ReadObject(s, ref i);
            if (c == '[') return ReadArray(s, ref i);
            if (c == '"') return ReadString(s, ref i);
            if (c == 't' || c == 'T') { AdvanceToken(s, ref i); return true; }
            if (c == 'f' || c == 'F') { AdvanceToken(s, ref i); return false; }
            if (c == 'n' || c == 'N') { AdvanceToken(s, ref i); return null; }
            return ReadNumber(s, ref i);
        }

        private static Dictionary<string, object> ReadObject(string s, ref int i)
        {
            var dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            i++; // '{'
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                if (i >= s.Length) break;
                if (s[i] == '}') { i++; break; }
                if (s[i] == ',') { i++; continue; }
                if (s[i] != '"') break;
                string key = ReadString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') break;
                i++; // ':'
                object val = ReadValue(s, ref i);
                if (key != null) dict[key] = val;
            }
            return dict;
        }

        private static List<object> ReadArray(string s, ref int i)
        {
            var list = new List<object>();
            i++; // '['
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                if (i >= s.Length) break;
                if (s[i] == ']') { i++; break; }
                if (s[i] == ',') { i++; continue; }
                list.Add(ReadValue(s, ref i));
            }
            return list;
        }

        private static string ReadString(string s, ref int i)
        {
            i++; // '"'
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\' && i < s.Length)
                {
                    char esc = s[i++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 <= s.Length && int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                            {
                                sb.Append((char)code);
                                i += 4;
                            }
                            break;
                        default: sb.Append(esc); break;
                    }
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private static double ReadNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && "0123456789+-.eE".IndexOf(s[i]) >= 0) i++;
            string tok = s.Substring(start, i - start);
            return double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0.0;
        }

        private static void AdvanceToken(string s, ref int i)
        {
            while (i < s.Length && char.IsLetter(s[i])) i++;
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }
    }
}
