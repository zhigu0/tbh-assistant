using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// 极简 JSON 解析/生成（对象=Dictionary<string,object>，数组=List<object>）
public static class Json
{
    public static object Parse(string s)
    {
        int i = 0;
        object v = ParseValue(s, ref i);
        return v;
    }

    private static void SkipWs(string s, ref int i)
    {
        while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
    }

    private static object ParseValue(string s, ref int i)
    {
        SkipWs(s, ref i);
        if (i >= s.Length) return null;
        char c = s[i];
        if (c == '{')
        {
            i++;
            Dictionary<string, object> d = new Dictionary<string, object>();
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return d; }
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                if (s[i] == '}') { i++; break; }
                string key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (s[i] == ':') i++;
                object val = ParseValue(s, ref i);
                d[key] = val;
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; break; }
                break;
            }
            return d;
        }
        if (c == '[')
        {
            i++;
            List<object> a = new List<object>();
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return a; }
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                if (s[i] == ']') { i++; break; }
                a.Add(ParseValue(s, ref i));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; break; }
                break;
            }
            return a;
        }
        if (c == '"') return ParseString(s, ref i);
        if (c == 't' && i + 4 <= s.Length && s.Substring(i, 4) == "true") { i += 4; return true; }
        if (c == 'f' && i + 5 <= s.Length && s.Substring(i, 5) == "false") { i += 5; return false; }
        if (c == 'n' && i + 4 <= s.Length && s.Substring(i, 4) == "null") { i += 4; return null; }
        // number
        int start = i;
        while (i < s.Length && ("+-0123456789.eE".IndexOf(s[i]) >= 0)) i++;
        string num = s.Substring(start, i - start);
        double dv;
        if (double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out dv)) return dv;
        return null;
    }

    private static string ParseString(string s, ref int i)
    {
        StringBuilder sb = new StringBuilder();
        i++; // skip "
        while (i < s.Length)
        {
            char c = s[i++];
            if (c == '"') break;
            if (c == '\\' && i < s.Length)
            {
                char e = s[i++];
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
                        if (i + 4 <= s.Length)
                        {
                            string hex = s.Substring(i, 4);
                            i += 4;
                            int cp;
                            if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out cp))
                                sb.Append((char)cp);
                        }
                        break;
                    default: sb.Append(e); break;
                }
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    public static string Stringify(object v)
    {
        StringBuilder sb = new StringBuilder();
        Write(sb, v);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, object v)
    {
        if (v == null) { sb.Append("null"); return; }
        if (v is string) { WriteString(sb, (string)v); return; }
        if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
        if (v is int) { sb.Append(((int)v).ToString(CultureInfo.InvariantCulture)); return; }
        if (v is long) { sb.Append(((long)v).ToString(CultureInfo.InvariantCulture)); return; }
        if (v is double) { sb.Append(((double)v).ToString("R", CultureInfo.InvariantCulture)); return; }
        if (v is float) { sb.Append(((float)v).ToString("R", CultureInfo.InvariantCulture)); return; }
        IDictionary<string, object> d = v as IDictionary<string, object>;
        if (d != null)
        {
            sb.Append('{');
            bool first = true;
            foreach (KeyValuePair<string, object> kv in d)
            {
                if (!first) sb.Append(',');
                first = false;
                WriteString(sb, kv.Key);
                sb.Append(':');
                Write(sb, kv.Value);
            }
            sb.Append('}');
            return;
        }
        IEnumerable e = v as IEnumerable;
        if (e != null)
        {
            sb.Append('[');
            bool first = true;
            foreach (object o in e)
            {
                if (!first) sb.Append(',');
                first = false;
                Write(sb, o);
            }
            sb.Append(']');
            return;
        }
        WriteString(sb, v.ToString());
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
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 32) sb.Append("\\u" + ((int)c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    public static string Str(Dictionary<string, object> d, string k, string def)
    {
        object v;
        if (d != null && d.TryGetValue(k, out v) && v is string) return (string)v;
        return def;
    }

    public static int Int(Dictionary<string, object> d, string k, int def)
    {
        object v;
        if (d != null && d.TryGetValue(k, out v))
        {
            if (v is double) return (int)(double)v;
            if (v is int) return (int)v;
            if (v is long) return (int)(long)v;
        }
        return def;
    }

    public static bool Bool(Dictionary<string, object> d, string k, bool def)
    {
        object v;
        if (d != null && d.TryGetValue(k, out v) && v is bool) return (bool)v;
        return def;
    }
}
