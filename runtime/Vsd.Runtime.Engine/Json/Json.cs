using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Vsd.Runtime.Engine.Json
{
    /// <summary>
    /// Minimal dependency-free JSON reader/writer. The Dataverse sandbox only allows the plug-in assembly
    /// itself, so we avoid Newtonsoft / System.Text.Json. Values map to:
    /// object → Dictionary&lt;string, object&gt; (ordinal), array → List&lt;object&gt;, number → double,
    /// string → string, bool → bool, null → null.
    /// </summary>
    public static class JsonValue
    {
        public static object Parse(string json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            var p = new Parser(json);
            p.SkipWs();
            var v = p.ReadValue();
            p.SkipWs();
            if (!p.AtEnd) throw new FormatException("Unexpected trailing characters in JSON at " + p.Pos);
            return v;
        }

        public static string Write(object value)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value);
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object value)
        {
            switch (value)
            {
                case null: sb.Append("null"); return;
                case string s: WriteString(sb, s); return;
                case bool b: sb.Append(b ? "true" : "false"); return;
                case DateTime dt: WriteString(sb, dt.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)); return;
                case Guid g: WriteString(sb, g.ToString()); return;
                case double d: sb.Append(FormatNumber(d)); return;
                case float f: sb.Append(FormatNumber(f)); return;
                case decimal m: sb.Append(m.ToString(CultureInfo.InvariantCulture)); return;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); return;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); return;
                case IDictionary<string, object> map:
                    sb.Append('{');
                    var first = true;
                    foreach (var kv in map)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        WriteString(sb, kv.Key);
                        sb.Append(':');
                        WriteValue(sb, kv.Value);
                    }
                    sb.Append('}');
                    return;
                case System.Collections.IEnumerable list:
                    sb.Append('[');
                    var firstItem = true;
                    foreach (var item in list)
                    {
                        if (!firstItem) sb.Append(',');
                        firstItem = false;
                        WriteValue(sb, item);
                    }
                    sb.Append(']');
                    return;
                default:
                    WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
                    return;
            }
        }

        private static string FormatNumber(double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) return "null";
            return d.ToString("R", CultureInfo.InvariantCulture);
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        private sealed class Parser
        {
            private readonly string _s;
            public int Pos;

            public Parser(string s) { _s = s; }

            public bool AtEnd => Pos >= _s.Length;

            public void SkipWs()
            {
                while (Pos < _s.Length && char.IsWhiteSpace(_s[Pos])) Pos++;
            }

            public object ReadValue()
            {
                if (AtEnd) throw Error("Unexpected end of JSON");
                var c = _s[Pos];
                switch (c)
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                        throw Error("Unexpected character '" + c + "'");
                }
            }

            private Dictionary<string, object> ReadObject()
            {
                var map = new Dictionary<string, object>(StringComparer.Ordinal);
                Pos++;
                SkipWs();
                if (Peek() == '}') { Pos++; return map; }
                while (true)
                {
                    SkipWs();
                    if (Peek() != '"') throw Error("Expected property name");
                    var key = ReadString();
                    SkipWs();
                    if (Peek() != ':') throw Error("Expected ':'");
                    Pos++;
                    SkipWs();
                    map[key] = ReadValue();
                    SkipWs();
                    var c = Peek();
                    Pos++;
                    if (c == ',') continue;
                    if (c == '}') return map;
                    throw Error("Expected ',' or '}'");
                }
            }

            private List<object> ReadArray()
            {
                var list = new List<object>();
                Pos++;
                SkipWs();
                if (Peek() == ']') { Pos++; return list; }
                while (true)
                {
                    SkipWs();
                    list.Add(ReadValue());
                    SkipWs();
                    var c = Peek();
                    Pos++;
                    if (c == ',') continue;
                    if (c == ']') return list;
                    throw Error("Expected ',' or ']'");
                }
            }

            private string ReadString()
            {
                Pos++; // opening quote
                var sb = new StringBuilder();
                while (true)
                {
                    if (AtEnd) throw Error("Unterminated string");
                    var c = _s[Pos++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (AtEnd) throw Error("Unterminated escape");
                    var e = _s[Pos++];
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
                            if (Pos + 4 > _s.Length) throw Error("Bad unicode escape");
                            sb.Append((char)int.Parse(_s.Substring(Pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            Pos += 4;
                            break;
                        default: throw Error("Bad escape '\\" + e + "'");
                    }
                }
            }

            private object ReadNumber()
            {
                var start = Pos;
                if (Peek() == '-') Pos++;
                while (!AtEnd && "0123456789.eE+-".IndexOf(_s[Pos]) >= 0) Pos++;
                var text = _s.Substring(start, Pos - start);
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    throw Error("Bad number '" + text + "'");
                return d;
            }

            private void Expect(string word)
            {
                if (string.CompareOrdinal(_s, Pos, word, 0, word.Length) != 0) throw Error("Expected '" + word + "'");
                Pos += word.Length;
            }

            private char Peek() => AtEnd ? '\0' : _s[Pos];

            private FormatException Error(string message) => new FormatException(message + " at position " + Pos);
        }
    }

    /// <summary>Convenience accessors over the parsed JSON tree.</summary>
    public static class J
    {
        public static Dictionary<string, object> Obj(object node, string key)
        {
            return Get(node, key) as Dictionary<string, object>;
        }

        public static List<object> Arr(object node, string key)
        {
            return Get(node, key) as List<object> ?? new List<object>();
        }

        public static IEnumerable<Dictionary<string, object>> Objs(object node, string key)
        {
            foreach (var item in Arr(node, key))
                if (item is Dictionary<string, object> d) yield return d;
        }

        public static object Get(object node, string key)
        {
            if (node is Dictionary<string, object> d && d.TryGetValue(key, out var v)) return v;
            return null;
        }

        public static string Str(object node, string key)
        {
            var v = Get(node, key);
            return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static bool Bool(object node, string key, bool fallback = false)
        {
            return Get(node, key) is bool b ? b : fallback;
        }

        public static int? Int(object node, string key)
        {
            var v = Get(node, key);
            if (v is double d) return (int)d;
            return null;
        }

        public static double? Num(object node, string key)
        {
            return Get(node, key) is double d ? d : (double?)null;
        }

        public static List<string> Strs(object node, string key)
        {
            var result = new List<string>();
            foreach (var item in Arr(node, key))
                if (item != null) result.Add(Convert.ToString(item, CultureInfo.InvariantCulture));
            return result;
        }
    }
}
