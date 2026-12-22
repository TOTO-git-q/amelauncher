using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

#if AME_DESKTOP
namespace Ame.Packages
#else
namespace AmeRuntime
#endif
{
    /// <summary>
    /// Binds a property to a JSON key. AmeRuntime's stand-in for DataContract/DataMember:
    /// the Unity Mono that ships with SDEZ has no System.Runtime.Serialization.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property)]
    public sealed class JsonKeyAttribute : Attribute
    {
        public JsonKeyAttribute(string name) { Name = name; }
        public string Name { get; }
    }

    /// <summary>A JSON object that keeps its keys in document order.</summary>
    public sealed class JsonObject
    {
        private readonly List<KeyValuePair<string, object>> _items = new List<KeyValuePair<string, object>>();

        public int Count => _items.Count;
        public IEnumerable<KeyValuePair<string, object>> Items => _items;

        public bool TryGet(string key, out object value)
        {
            int i = IndexOf(key, false);
            value = i >= 0 ? _items[i].Value : null;
            return i >= 0;
        }

        public void Set(string key, object value, bool ignoreCase = false)
        {
            int i = IndexOf(key, ignoreCase);
            if (i >= 0) _items[i] = new KeyValuePair<string, object>(_items[i].Key, value);
            else _items.Add(new KeyValuePair<string, object>(key, value));
        }

        public void Remove(string key, bool ignoreCase = false)
        {
            int i = IndexOf(key, ignoreCase);
            if (i >= 0) _items.RemoveAt(i);
        }

        /// <summary>Returns the object stored under <paramref name="key"/>, creating it when absent or not an object.</summary>
        public JsonObject GetOrAddObject(string key, bool ignoreCase = false)
        {
            int i = IndexOf(key, ignoreCase);
            if (i >= 0 && _items[i].Value is JsonObject existing) return existing;
            var created = new JsonObject();
            Set(key, created, ignoreCase);
            return created;
        }

        private int IndexOf(string key, bool ignoreCase)
        {
            var cmp = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            for (int i = 0; i < _items.Count; i++)
                if (string.Equals(_items[i].Key, key, cmp)) return i;
            return -1;
        }
    }

    /// <summary>A JSON number kept as its source text, so values nobody touches are written back unchanged.</summary>
    public sealed class JsonNumber
    {
        public JsonNumber(string raw) { Raw = raw; }
        public string Raw { get; }
    }

    /// <summary>
    /// Minimal JSON for ame.json and plugin.json. Nodes are <see cref="JsonObject"/>, <c>List&lt;object&gt;</c>,
    /// <c>string</c>, <see cref="JsonNumber"/>, <c>bool</c> and <c>null</c>.
    /// </summary>
    public static class AmeJson
    {
        public static object Parse(string text) => new Reader(text).ReadDocument();

        public static string Write(object node)
        {
            var sb = new StringBuilder();
            WriteNode(sb, node, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        /// <summary>The same document on one line, for files that hold one record per line.</summary>
        public static string WriteLine(object node)
        {
            var sb = new StringBuilder();
            WriteNode(sb, node, -1);
            return sb.ToString();
        }

        /// <summary>
        /// Fills a new <typeparamref name="T"/> from a parsed node. Properties marked <see cref="JsonKeyAttribute"/>
        /// take the matching key; absent keys keep the property's initializer. A value of the wrong JSON type
        /// throws <see cref="FormatException"/> naming the key path.
        /// </summary>
        public static T Bind<T>(object node) where T : new() => (T)(BindValue(node, typeof(T), "") ?? new T());

        private static object BindValue(object node, Type t, string path)
        {
            if (node == null) return null;

            if (t == typeof(string))
            {
                if (node is string s) return s;
                if (node is JsonNumber n) return n.Raw;
                if (node is bool b) return b ? "true" : "false";
                throw Mismatch(path, "a string", node);
            }
            if (t == typeof(bool))
            {
                if (node is bool b) return b;
                throw Mismatch(path, "true or false", node);
            }
            if (t == typeof(int) || t == typeof(long) || t == typeof(float) || t == typeof(double))
            {
                if (!(node is JsonNumber n)) throw Mismatch(path, "a number", node);
                if (t == typeof(double)) return double.Parse(n.Raw, NumberStyles.Float, CultureInfo.InvariantCulture);
                if (t == typeof(float)) return float.Parse(n.Raw, NumberStyles.Float, CultureInfo.InvariantCulture);
                if (t == typeof(long) && long.TryParse(n.Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l)) return l;
                if (t == typeof(int) && int.TryParse(n.Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i)) return i;
                throw Mismatch(path, "a whole number", node);
            }
            if (t.IsArray)
            {
                if (!(node is List<object> items)) throw Mismatch(path, "an array", node);
                Type et = t.GetElementType();
                Array arr = Array.CreateInstance(et, items.Count);
                for (int i = 0; i < items.Count; i++) arr.SetValue(BindValue(items[i], et, path + "[" + i + "]"), i);
                return arr;
            }
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
            {
                if (!(node is List<object> items)) throw Mismatch(path, "an array", node);
                Type et = t.GetGenericArguments()[0];
                var list = (IList)Activator.CreateInstance(t);
                for (int i = 0; i < items.Count; i++) list.Add(BindValue(items[i], et, path + "[" + i + "]"));
                return list;
            }
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>) && t.GetGenericArguments()[0] == typeof(string))
            {
                if (!(node is JsonObject obj)) throw Mismatch(path, "an object", node);
                Type vt = t.GetGenericArguments()[1];
                var dict = (IDictionary)Activator.CreateInstance(t, StringComparer.OrdinalIgnoreCase);
                foreach (var kv in obj.Items) dict[kv.Key] = BindValue(kv.Value, vt, Join(path, kv.Key));
                return dict;
            }
            if (t.IsClass)
            {
                if (!(node is JsonObject obj)) throw Mismatch(path, "an object", node);
                object target = Activator.CreateInstance(t);
                foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    var key = (JsonKeyAttribute)Attribute.GetCustomAttribute(p, typeof(JsonKeyAttribute));
                    if (key == null || !p.CanWrite || !obj.TryGet(key.Name, out object raw)) continue;
                    object value = BindValue(raw, p.PropertyType, Join(path, key.Name));
                    if (value == null && p.PropertyType.IsValueType) continue;
                    p.SetValue(target, value, null);
                }
                return target;
            }
            throw new NotSupportedException((path.Length > 0 ? path : "document") + ": cannot bind " + t.Name);
        }

        private static string Join(string path, string key) => path.Length == 0 ? key : path + "." + key;

        private static FormatException Mismatch(string path, string expected, object found)
        {
            string what = found is JsonObject ? "an object" : found is List<object> ? "an array" : found is string ? "a string"
                        : found is JsonNumber ? "a number" : found is bool ? "true/false" : found.GetType().Name;
            return new FormatException((path.Length > 0 ? path : "document") + ": expected " + expected + ", found " + what);
        }

        // A negative depth writes everything on one line.
        private static void WriteNode(StringBuilder sb, object node, int depth)
        {
            bool line = depth < 0;
            switch (node)
            {
                case null: sb.Append("null"); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case string s: WriteString(sb, s); return;
                case JsonNumber n: sb.Append(n.Raw); return;
                case JsonObject o:
                {
                    if (o.Count == 0) { sb.Append("{}"); return; }
                    sb.Append('{');
                    bool first = true;
                    foreach (var kv in o.Items)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        if (!line) sb.Append('\n').Append(' ', (depth + 1) * 2);
                        WriteString(sb, kv.Key);
                        sb.Append(line ? ":" : ": ");
                        WriteNode(sb, kv.Value, line ? depth : depth + 1);
                    }
                    if (!line) sb.Append('\n').Append(' ', depth * 2);
                    sb.Append('}');
                    return;
                }
                case List<object> a:
                {
                    if (a.Count == 0) { sb.Append("[]"); return; }
                    sb.Append('[');
                    for (int i = 0; i < a.Count; i++)
                    {
                        if (i != 0) sb.Append(',');
                        if (!line) sb.Append('\n').Append(' ', (depth + 1) * 2);
                        WriteNode(sb, a[i], line ? depth : depth + 1);
                    }
                    if (!line) sb.Append('\n').Append(' ', depth * 2);
                    sb.Append(']');
                    return;
                }
                default:
                    throw new ArgumentException("Not a JSON node: " + node.GetType().Name);
            }
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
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
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        private sealed class Reader
        {
            private readonly string _s;
            private int _i;
            private int _depth;

            public Reader(string s) { _s = s ?? ""; }

            public object ReadDocument()
            {
                if (_s.Length > 0 && _s[0] == '\uFEFF') _i = 1;
                object value = ReadValue();
                SkipWhitespace();
                if (_i != _s.Length) throw Error("unexpected text after the document");
                return value;
            }

            private object ReadValue()
            {
                if (++_depth>64) throw Error("JSON nesting too deep");
                try { return ReadNode(); }
                finally { _depth--; }
            }

            private object ReadNode()
            {
                SkipWhitespace();
                if (_i >= _s.Length) throw Error("unexpected end of document");
                char c = _s[_i];
                switch (c)
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't': ReadLiteral("true"); return true;
                    case 'f': ReadLiteral("false"); return false;
                    case 'n': ReadLiteral("null"); return null;
                }
                if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                throw Error("unexpected character '" + c + "'");
            }

            private JsonObject ReadObject()
            {
                var obj = new JsonObject();
                _i++;
                SkipWhitespace();
                if (Peek() == '}') { _i++; return obj; }
                for (;;)
                {
                    SkipWhitespace();
                    if (Peek() != '"') throw Error("expected a property name");
                    string key = ReadString();
                    SkipWhitespace();
                    if (Peek() != ':') throw Error("expected ':' after \"" + key + "\"");
                    _i++;
                    if (obj.TryGet(key, out _)) throw Error("duplicate property " + key);
                    obj.Set(key, ReadValue());
                    SkipWhitespace();
                    char c = Peek();
                    _i++;
                    if (c == '}') return obj;
                    if (c != ',') throw Error("expected ',' or '}'");
                }
            }

            private List<object> ReadArray()
            {
                var list = new List<object>();
                _i++;
                SkipWhitespace();
                if (Peek() == ']') { _i++; return list; }
                for (;;)
                {
                    list.Add(ReadValue());
                    SkipWhitespace();
                    char c = Peek();
                    _i++;
                    if (c == ']') return list;
                    if (c != ',') throw Error("expected ',' or ']'");
                }
            }

            private string ReadString()
            {
                _i++;
                var sb = new StringBuilder();
                for (;;)
                {
                    if (_i >= _s.Length) throw Error("unterminated string");
                    char c = _s[_i++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\')
                    {
                        if (c < 0x20) throw Error("control character inside a string");
                        sb.Append(c);
                        continue;
                    }
                    if (_i >= _s.Length) throw Error("unterminated escape");
                    char e = _s[_i++];
                    switch (e)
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
                            if (_i + 4 > _s.Length ||
                                !int.TryParse(_s.Substring(_i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int code))
                                throw Error("bad \\u escape");
                            sb.Append((char)code);
                            _i += 4;
                            break;
                        default: throw Error("bad escape '\\" + e + "'");
                    }
                }
            }

            private JsonNumber ReadNumber()
            {
                int start = _i;
                while (_i < _s.Length && "+-0123456789.eE".IndexOf(_s[_i]) >= 0) _i++;
                string raw = _s.Substring(start, _i - start);
                if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                    throw Error("bad number '" + raw + "'");
                return new JsonNumber(raw);
            }

            private void ReadLiteral(string word)
            {
                if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0) throw Error("unexpected text");
                _i += word.Length;
            }

            private char Peek() => _i < _s.Length ? _s[_i] : '\0';

            private void SkipWhitespace()
            {
                while (_i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\t' || _s[_i] == '\r' || _s[_i] == '\n')) _i++;
            }

            private FormatException Error(string what)
            {
                int line = 1, col = 1;
                for (int k = 0; k < _i && k < _s.Length; k++)
                {
                    if (_s[k] == '\n') { line++; col = 1; }
                    else col++;
                }
                return new FormatException("JSON " + what + " at line " + line + ", column " + col);
            }
        }
    }
}
