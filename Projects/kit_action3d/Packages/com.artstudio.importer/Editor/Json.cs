using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ArtStudio.Importer
{
    /// <summary>Minimal JSON reader and writer. JsonUtility cannot read the dictionaries in import.json, and this avoids a package dependency.</summary>
    internal sealed class Json
    {
        readonly object value;
        Json(object value) { this.value = value; }

        public static Json Parse(string text)
        {
            int i = 0;
            var result = Read(text, ref i);
            Skip(text, ref i);
            if (i != text.Length) throw new FormatException($"unexpected text at {i}");
            return new Json(result);
        }

        public bool Exists => value != null;
        public Json this[string key] => new Json(value is Dictionary<string, object> d && d.TryGetValue(key, out var v) ? v : null);
        public Json this[int index] => new Json(((List<object>)value)[index]);
        public IEnumerable<Json> Items => value is List<object> l ? l.Select(v => new Json(v)) : Enumerable.Empty<Json>();
        public IEnumerable<KeyValuePair<string, Json>> Pairs =>
            value is Dictionary<string, object> d ? d.Select(p => new KeyValuePair<string, Json>(p.Key, new Json(p.Value))) : Enumerable.Empty<KeyValuePair<string, Json>>();
        public string Str(string fallback = null) => value as string ?? fallback;
        public float Num(float fallback = 0) => value is double d ? (float)d : fallback;
        public int Int(int fallback = 0) => value is double d ? (int)Math.Round(d) : fallback;
        public bool Bool(bool fallback = false) => value is bool b ? b : fallback;

        static void Skip(string s, ref int i) { while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == '\uFEFF')) i++; }

        static object Read(string s, ref int i)
        {
            Skip(s, ref i);
            if (i >= s.Length) throw new FormatException("unexpected end of JSON");
            switch (s[i])
            {
                case '{':
                    var map = new Dictionary<string, object>();
                    for (i++; ;)
                    {
                        Skip(s, ref i);
                        if (s[i] == '}') { i++; return map; }
                        if (s[i] == ',') { i++; continue; }
                        var key = ReadString(s, ref i);
                        Skip(s, ref i);
                        if (s[i++] != ':') throw new FormatException($"expected ':' at {i - 1}");
                        map[key] = Read(s, ref i);
                    }
                case '[':
                    var list = new List<object>();
                    for (i++; ;)
                    {
                        Skip(s, ref i);
                        if (s[i] == ']') { i++; return list; }
                        if (s[i] == ',') { i++; continue; }
                        list.Add(Read(s, ref i));
                    }
                case '"': return ReadString(s, ref i);
                case 't': i += 4; return true;
                case 'f': i += 5; return false;
                case 'n': i += 4; return null;
            }
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (i == start) throw new FormatException($"unexpected '{s[i]}' at {i}");
            return double.Parse(s.Substring(start, i - start), CultureInfo.InvariantCulture);
        }

        static string ReadString(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException($"expected a string at {i}");
            var sb = new StringBuilder();
            for (i++; s[i] != '"'; i++)
            {
                if (s[i] != '\\') { sb.Append(s[i]); continue; }
                char c = s[++i];
                if (c == 'u') { sb.Append((char)Convert.ToInt32(s.Substring(i + 1, 4), 16)); i += 4; }
                else sb.Append(c == 'n' ? '\n' : c == 't' ? '\t' : c == 'r' ? '\r' : c == 'b' ? '\b' : c == 'f' ? '\f' : c);
            }
            i++;
            return sb.ToString();
        }

        /// <summary>Writes null, bool, string, numbers, IDictionary and IEnumerable.</summary>
        public static string Write(object v, string indent = "")
        {
            switch (v)
            {
                case null: return "null";
                case bool b: return b ? "true" : "false";
                case string s: return Quote(s);
                case float f: return float.IsNaN(f) || float.IsInfinity(f) ? "null" : Math.Round(f, 5).ToString(CultureInfo.InvariantCulture);
                case double d: return double.IsNaN(d) || double.IsInfinity(d) ? "null" : Math.Round(d, 5).ToString(CultureInfo.InvariantCulture);
                case int n: return n.ToString(CultureInfo.InvariantCulture);
                case IDictionary map:
                    var pairs = map.Keys.Cast<object>().Select(k => $"{indent}  {Quote(k.ToString())}: {Write(map[k], indent + "  ")}").ToList();
                    return pairs.Count == 0 ? "{}" : "{\n" + string.Join(",\n", pairs) + "\n" + indent + "}";
                case IEnumerable seq:
                    var items = seq.Cast<object>().Select(x => $"{indent}  {Write(x, indent + "  ")}").ToList();
                    return items.Count == 0 ? "[]" : "[\n" + string.Join(",\n", items) + "\n" + indent + "]";
                default: return Quote(v.ToString());
            }
        }

        static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
                sb.Append(c == '"' ? "\\\"" : c == '\\' ? "\\\\" : c == '\n' ? "\\n" : c < 32 ? $"\\u{(int)c:x4}" : c.ToString());
            return sb.Append('"').ToString();
        }
    }
}
