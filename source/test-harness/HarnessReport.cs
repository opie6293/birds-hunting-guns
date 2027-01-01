using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Profiling;

namespace BHTest
{
    // Collects what happened and writes report.json (everything) and summary.txt (what the runner shows).
    public class Report : ILogListener
    {
        class Entry { public string Level, Source, Text, Stack; public int Count; public double At; public int Step; }
        class Done { public string Line, Note; public bool Ok; public double Seconds; }
        public class Frames { public string Name; public List<float> Ms = new List<float>(); public double Mono, Native, Graphics; }

        readonly string dir;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        readonly List<Entry> order = new List<Entry>();
        readonly List<Done> steps = new List<Done>();
        readonly List<string> pictures = new List<string>();
        readonly List<KeyValuePair<string, string>> values = new List<KeyValuePair<string, string>>();
        public readonly List<Frames> Perf = new List<Frames>();
        public readonly List<string> Allowed = new List<string>();     // parts of messages that are known and harmless
        string fatal;

        public Report(string folder)
        {
            dir = folder;
            BepInEx.Logging.Logger.Listeners.Add(this);
            Application.logMessageReceivedThreaded += Unity;
        }

        public double Now { get { return clock.Elapsed.TotalSeconds; } }
        public void Dispose() { }

        public void LogEvent(object sender, LogEventArgs e)
        {
            if (e.Source.SourceName == "Unity Log") return;            // comes with its stack through Unity() below
            if ((e.Level & (LogLevel.Fatal | LogLevel.Error)) != 0) Add("error", e.Source.SourceName, Convert.ToString(e.Data), null);
            else if ((e.Level & LogLevel.Warning) != 0) Add("warning", e.Source.SourceName, Convert.ToString(e.Data), null);
        }

        bool viewTold;
        void Unity(string text, string stack, LogType type)
        {
            if (type == LogType.Log) return;
            // says nothing about which camera or why: note how things stand, once
            if (!viewTold && text.StartsWith("Screen position out of view", StringComparison.Ordinal)) { viewTold = true; stack = Steps.View() + "\n" + Environment.StackTrace; }
            Add(type == LogType.Warning ? "warning" : type == LogType.Exception ? "exception" : "error", "game", text, stack);
        }

        void Add(string level, string source, string text, string stack)
        {
            lock (entries)
            {
                string key = level + "|" + source + "|" + text;
                Entry e;
                if (!entries.TryGetValue(key, out e))
                {
                    e = new Entry(); e.Level = level; e.Source = source; e.Text = text; e.Stack = stack; e.At = Now; e.Step = steps.Count;
                    entries[key] = e; order.Add(e);
                }
                e.Count++;
            }
        }

        public void Step(string line, bool ok, double seconds, string note) { Done d = new Done(); d.Line = line; d.Ok = ok; d.Seconds = seconds; d.Note = note; steps.Add(d); }
        public void Picture(string file) { pictures.Add(file); }
        public void Value(string name, object v) { values.Add(new KeyValuePair<string, string>(name, Show(v))); }
        public void Fatal(string why) { fatal = why; }

        public static string Show(object v)
        {
            if (v == null) return "null";
            if (v is float) return ((float)v).ToString("0.####", CultureInfo.InvariantCulture);
            if (v is double) return ((double)v).ToString("0.####", CultureInfo.InvariantCulture);
            if (v is Vector3) { Vector3 p = (Vector3)v; return Show(p.x) + "," + Show(p.y) + "," + Show(p.z); }
            if (v is System.Collections.IEnumerable && !(v is string)) { List<string> l = new List<string>(); foreach (object o in (System.Collections.IEnumerable)v) { l.Add(Show(o)); if (l.Count > 60) { l.Add("..."); break; } } return "[" + string.Join("; ", l.ToArray()) + "]"; }
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        bool Known(Entry e) { foreach (string a in Allowed) if (e.Text.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0) return true; return false; }

        public void Write(bool finished)
        {
            lock (entries)
            {
                int wrong = 0, errors = 0, warnings = 0;
                foreach (Done d in steps) if (!d.Ok) wrong++;
                foreach (Entry e in order) if (e.Level == "warning") warnings++; else if (!Known(e)) errors++;
                bool ok = finished && fatal == null && wrong == 0 && errors == 0;
                StringBuilder b = new StringBuilder(), s = new StringBuilder();
                b.Append("{\n  \"ok\": ").Append(ok ? "true" : "false").Append(", \"finished\": ").Append(finished ? "true" : "false").Append(", \"failedSteps\": ").Append(wrong).Append(", \"errors\": ").Append(errors).Append(", \"warnings\": ").Append(warnings).Append(", \"seconds\": ").Append(N(Now)).Append(",\n");
                b.Append("  \"fatal\": ").Append(Q(fatal)).Append(",\n  \"steps\": [");
                string c = "\n";
                foreach (Done d in steps) { b.Append(c).Append("    { \"step\": ").Append(Q(d.Line)).Append(", \"ok\": ").Append(d.Ok ? "true" : "false").Append(", \"seconds\": ").Append(N(d.Seconds)).Append(", \"note\": ").Append(Q(d.Note)).Append(" }"); c = ",\n"; if (!d.Ok) s.Append("  failed: ").Append(d.Line).Append(" -> ").AppendLine(d.Note); }
                b.Append("\n  ],\n  \"log\": ["); c = "\n";
                foreach (Entry e in order)
                {
                    b.Append(c).Append("    { \"level\": ").Append(Q(e.Level)).Append(", \"source\": ").Append(Q(e.Source)).Append(", \"times\": ").Append(e.Count).Append(", \"at\": ").Append(N(e.At)).Append(", \"step\": ").Append(Q(e.Step < steps.Count ? steps[e.Step].Line : "")).Append(", \"known\": ").Append(Known(e) ? "true" : "false").Append(", \"text\": ").Append(Q(e.Text)).Append(", \"stack\": ").Append(Q(e.Stack)).Append(" }"); c = ",\n";
                    if (e.Level != "warning" && !Known(e)) s.Append("  ").Append(e.Level).Append(" (").Append(e.Source).Append(", ").Append(e.Count).Append("x): ").AppendLine(e.Text.Length > 300 ? e.Text.Substring(0, 300) + "..." : e.Text);
                }
                b.Append("\n  ],\n  \"values\": ["); c = "\n";
                foreach (KeyValuePair<string, string> v in values) { b.Append(c).Append("    { \"name\": ").Append(Q(v.Key)).Append(", \"value\": ").Append(Q(v.Value)).Append(" }"); c = ",\n"; }
                b.Append("\n  ],\n  \"frames\": ["); c = "\n";
                foreach (Frames f in Perf)
                {
                    if (f.Ms.Count == 0) continue;
                    List<float> m = new List<float>(f.Ms); m.Sort();
                    double sum = 0; foreach (float x in m) sum += x;
                    string line = "\"name\": " + Q(f.Name) + ", \"frames\": " + m.Count + ", \"averageMs\": " + N(sum / m.Count) + ", \"p95Ms\": " + N(m[(int)(m.Count * 0.95f)]) + ", \"longestMs\": " + N(m[m.Count - 1]) + ", \"monoMB\": " + N(f.Mono) + ", \"nativeMB\": " + N(f.Native) + ", \"graphicsMB\": " + N(f.Graphics);
                    b.Append(c).Append("    { ").Append(line).Append(" }"); c = ",\n";
                    s.Append("  ").AppendLine(line.Replace("\"", ""));
                }
                b.Append("\n  ],\n  \"blockedNetworkCalls\": ").Append(Q(string.Join(", ", Redirect.Blocked.ToArray()))).Append(",\n  \"pictures\": ["); c = "";
                foreach (string p in pictures) { b.Append(c).Append(Q(p)); c = ", "; }
                b.Append("]\n}\n");
                if (fatal != null) s.Insert(0, "  fatal: " + fatal + "\n");
                File.WriteAllText(Path.Combine(dir, "report.json"), b.ToString());
                File.WriteAllText(Path.Combine(dir, "summary.txt"), s.ToString());
            }
        }

        public static void Memory(Frames f)
        {
            GC.Collect();      // what is really in use, not what has not been cleared away yet
            f.Mono = GC.GetTotalMemory(true) / 1048576.0;
            f.Native = Profiler.GetTotalAllocatedMemoryLong() / 1048576.0;
            f.Graphics = Profiler.GetAllocatedMemoryForGraphicsDriver() / 1048576.0;
        }

        static string N(double d) { return d.ToString("0.##", CultureInfo.InvariantCulture); }

        static string Q(string s)
        {
            if (s == null) return "null";
            StringBuilder b = new StringBuilder("\"");
            foreach (char c in s)
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c == '\n') b.Append("\\n");
                else if (c < ' ') { if (c == '\t') b.Append("\\t"); }
                else b.Append(c);
            return b.Append('"').ToString();
        }
    }
}
