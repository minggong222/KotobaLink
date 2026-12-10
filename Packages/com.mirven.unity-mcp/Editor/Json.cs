using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Mirven.UnityMcp
{
    /// <summary>
    /// Small JSON reader/writer. MCP messages are free-form, which JsonUtility cannot read.
    /// Object → Dictionary&lt;string, object&gt;, array → List&lt;object&gt;, number → double.
    /// </summary>
    public static class Json
    {
        public static object Parse(string text)
        {
            if (string.IsNullOrEmpty(text)) throw new FormatException("Empty body.");
            var r = new Reader(text);
            var value = r.Value();
            r.Space();
            if (r.i != text.Length) throw new FormatException("Unexpected characters after JSON value.");
            return value;
        }

        public static string Write(object value)
        {
            var sb = new StringBuilder();
            Write(sb, value);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object d)
        {
            switch (d)
            {
                case null: sb.Append("null"); break;
                case string s: Str(sb, s); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case int n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                case long n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                case float n: Num(sb, n); break;
                case double n: Num(sb, n); break;
                case IDictionary<string, object> obj:
                    sb.Append('{');
                    var first = true;
                    foreach (var kv in obj)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        Str(sb, kv.Key);
                        sb.Append(':');
                        Write(sb, kv.Value);
                    }
                    sb.Append('}');
                    break;
                case IEnumerable list:
                    sb.Append('[');
                    var head = true;
                    foreach (var x in list)
                    {
                        if (!head) sb.Append(',');
                        head = false;
                        Write(sb, x);
                    }
                    sb.Append(']');
                    break;
                default: Str(sb, d.ToString()); break;
            }
        }

        static void Num(StringBuilder sb, double n)
        {
            if (double.IsNaN(n) || double.IsInfinity(n)) { sb.Append("null"); return; }
            sb.Append(n.ToString("R", CultureInfo.InvariantCulture));
        }

        static void Str(StringBuilder sb, string s)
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
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        sealed class Reader
        {
            readonly string m;
            public int i;

            public Reader(string text) { m = text; }

            public void Space()
            {
                while (i < m.Length && char.IsWhiteSpace(m[i])) i++;
            }

            public object Value()
            {
                Space();
                if (i >= m.Length) throw new FormatException("JSON ended early.");
                var c = m[i];
                if (c == '{') return Obj();
                if (c == '[') return Arr();
                if (c == '"') return Str();
                if (Expect("true")) return true;
                if (Expect("false")) return false;
                if (Expect("null")) return null;
                return Number();
            }

            bool Expect(string s)
            {
                if (string.CompareOrdinal(m, i, s, 0, s.Length) != 0) return false;
                i += s.Length;
                return true;
            }

            Dictionary<string, object> Obj()
            {
                var d = new Dictionary<string, object>();
                i++;
                Space();
                if (i < m.Length && m[i] == '}') { i++; return d; }
                while (true)
                {
                    Space();
                    var key = Str();
                    Space();
                    if (i >= m.Length || m[i] != ':') throw new FormatException("JSON: expected ':'.");
                    i++;
                    d[key] = Value();
                    Space();
                    if (i < m.Length && m[i] == ',') { i++; continue; }
                    if (i < m.Length && m[i] == '}') { i++; return d; }
                    throw new FormatException("JSON: expected ',' or '}'.");
                }
            }

            List<object> Arr()
            {
                var l = new List<object>();
                i++;
                Space();
                if (i < m.Length && m[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Value());
                    Space();
                    if (i < m.Length && m[i] == ',') { i++; continue; }
                    if (i < m.Length && m[i] == ']') { i++; return l; }
                    throw new FormatException("JSON: expected ',' or ']'.");
                }
            }

            string Str()
            {
                if (i >= m.Length || m[i] != '"') throw new FormatException("JSON: expected a string.");
                i++;
                var sb = new StringBuilder();
                while (i < m.Length)
                {
                    var c = m[i++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    var e = m[i++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            sb.Append((char)int.Parse(m.Substring(i, 4), NumberStyles.HexNumber));
                            i += 4;
                            break;
                        default: sb.Append(e); break;
                    }
                }
                throw new FormatException("JSON: unterminated string.");
            }

            double Number()
            {
                var start = i;
                while (i < m.Length && "+-0123456789.eE".IndexOf(m[i]) >= 0) i++;
                if (start == i) throw new FormatException("JSON: unexpected character '" + m[i] + "'.");
                return double.Parse(m.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }
    }
}
