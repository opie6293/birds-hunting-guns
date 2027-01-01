using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace HuntGuns
{
    // Reads JSON into plain classes. Unity's own reader skips lists of classes that live in a plugin.
    static class Json
    {
        public static T Read<T>(string path) where T : new()
        {
            string s = File.ReadAllText(path);
            int at = 0;
            object v = Value(s, ref at);
            Space(s, ref at);
            if (at != s.Length) throw Bad(s, at);
            return (T)Fill(typeof(T), v, path);
        }

        // Only the numbers the file names, over what is there already.
        public static void Over(string path, object onto)
        {
            int at = 0;
            Dictionary<string, object> map = Value(File.ReadAllText(path), ref at) as Dictionary<string, object>;
            if (map == null) throw new InvalidDataException("object expected for " + path);
            foreach (KeyValuePair<string, object> k in map)
            {
                FieldInfo f = onto.GetType().GetField(k.Key, BindingFlags.Public | BindingFlags.Instance);
                if (f != null && k.Value != null) f.SetValue(onto, Fill(f.FieldType, k.Value, k.Key));
            }
        }

        static object Fill(Type t, object v, string where)
        {
            if (v == null) return null;
            if (t == typeof(string)) return v as string;
            if (t == typeof(bool)) return v is bool && (bool)v;
            if (t == typeof(float) || t == typeof(int))
            {
                if (!(v is double)) throw new InvalidDataException("number expected for " + where);
                return t == typeof(int) ? (object)(int)Math.Round((double)v) : (float)(double)v;
            }
            if (t.IsArray)
            {
                List<object> list = v as List<object>;
                if (list == null) throw new InvalidDataException("list expected for " + where);
                Array a = Array.CreateInstance(t.GetElementType(), list.Count);
                for (int i = 0; i < list.Count; i++) a.SetValue(Fill(t.GetElementType(), list[i], where), i);
                return a;
            }
            Dictionary<string, object> map = v as Dictionary<string, object>;
            if (map == null) throw new InvalidDataException("object expected for " + where);
            object o = Activator.CreateInstance(t);
            foreach (KeyValuePair<string, object> k in map)
            {
                FieldInfo f = t.GetField(k.Key, BindingFlags.Public | BindingFlags.Instance);
                if (f != null && k.Value != null) f.SetValue(o, Fill(f.FieldType, k.Value, k.Key));
            }
            return o;
        }

        static Exception Bad(string s, int at) { return new InvalidDataException("bad JSON at character " + at); }
        static void Space(string s, ref int at) { while (at < s.Length && (char.IsWhiteSpace(s[at]) || s[at] == '\uFEFF')) at++; }

        static object Value(string s, ref int at)
        {
            Space(s, ref at);
            if (at >= s.Length) throw Bad(s, at);
            char c = s[at];
            if (c == '{')
            {
                Dictionary<string, object> map = new Dictionary<string, object>();
                at++; Space(s, ref at);
                if (at < s.Length && s[at] == '}') { at++; return map; }
                while (true)
                {
                    Space(s, ref at);
                    string key = Text(s, ref at);
                    Space(s, ref at);
                    if (at >= s.Length || s[at++] != ':') throw Bad(s, at);
                    map[key] = Value(s, ref at);
                    Space(s, ref at);
                    if (at >= s.Length) throw Bad(s, at);
                    char n = s[at++];
                    if (n == '}') return map;
                    if (n != ',') throw Bad(s, at);
                }
            }
            if (c == '[')
            {
                List<object> list = new List<object>();
                at++; Space(s, ref at);
                if (at < s.Length && s[at] == ']') { at++; return list; }
                while (true)
                {
                    list.Add(Value(s, ref at));
                    Space(s, ref at);
                    if (at >= s.Length) throw Bad(s, at);
                    char n = s[at++];
                    if (n == ']') return list;
                    if (n != ',') throw Bad(s, at);
                }
            }
            if (c == '"') return Text(s, ref at);
            int start = at;
            while (at < s.Length && ",]}".IndexOf(s[at]) < 0 && !char.IsWhiteSpace(s[at])) at++;
            string word = s.Substring(start, at - start);
            if (word == "true") return true;
            if (word == "false") return false;
            if (word == "null") return null;
            double d;
            if (!double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) throw Bad(s, start);
            return d;
        }

        static string Text(string s, ref int at)
        {
            if (at >= s.Length || s[at] != '"') throw Bad(s, at);
            StringBuilder b = new StringBuilder();
            for (at++; at < s.Length; at++)
            {
                char c = s[at];
                if (c == '"') { at++; return b.ToString(); }
                if (c != '\\') { b.Append(c); continue; }
                if (++at >= s.Length) break;
                c = s[at];
                if (c == 'u' && at + 4 < s.Length) { b.Append((char)int.Parse(s.Substring(at + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); at += 4; }
                else b.Append(c == 'n' ? '\n' : c == 't' ? '\t' : c == 'r' ? '\r' : c == 'b' ? '\b' : c == 'f' ? '\f' : c);
            }
            throw Bad(s, at);
        }
    }
}
