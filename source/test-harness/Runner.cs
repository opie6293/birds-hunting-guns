using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

// bhtest.exe : sets up the sandboxed copy of the game, runs a scenario in it on a desktop of its own, and proves that the owner's files stayed as they were.
static class Runner
{
    const string Live = @"C:\Program Files (x86)\Steam\steamapps\common\Birds Hunting";
    const string Exe = "Birds Hunting.exe";
    static readonly string Root = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd('\\');
    static readonly string Game = Root + @"\game";

    // One copy of the game that plays. A run has one, or two that meet in an online hunt on this PC.
    class Side
    {
        public string Root, Scenario, Mod, Dll, Config, Dir, Steam;
        public List<string> Add = new List<string>();
        public Process P;
        public IntPtr Job;
        public bool Looked;
        public long Peak;
        public readonly HashSet<string> Net = new HashSet<string>();
        public string Game { get { return Root + @"\game"; } }
        public string Plugins { get { return Game + @"\BepInEx\plugins"; } }
        public string Name { get { return Path.GetFileNameWithoutExtension(Scenario); } }
    }

    static int Main(string[] a)
    {
        try
        {
            if (Root.ToLowerInvariant().Contains("steamapps")) throw new Exception("the sandbox must not be inside Steam's folders");
            string cmd = a.Length > 0 ? a[0] : "";
            if (cmd == "setup") { Setup(); return 0; }
            if (cmd == "run") return Run(a);
            if (cmd == "compare" && a.Length > 2) return Compare(a[1], a[2]);
            if (cmd == "sheet" && a.Length > 2) { Sheet(a[1], a[2], a.Length > 3 ? a[3] : "*", a.Length > 4 ? int.Parse(a[4]) : 3); return 0; }
            if (cmd == "owner" && a.Length > 1) { File.WriteAllLines(a[1], Owner().ToArray()); return 0; }
            if (cmd == "owner-diff" && a.Length > 1) { List<string> d = Diff(new List<string>(File.ReadAllLines(a[1])), Owner()); foreach (string s in d) Console.WriteLine(s); Console.WriteLine(d.Count == 0 ? "owner's files, registry and live game: unchanged" : "CHANGED"); return d.Count == 0 ? 0 : 2; }
            Console.WriteLine("bhtest setup\nbhtest run <scenario.txt> [--out folder] [--mod plugin folder] [--dll mod.dll] [--add folder]... [--config file.cfg] [--limit seconds] [--size 1280x720] [--mode window|batch|guard] [--friend scenario.txt [--friend-mod folder|none] [--friend-root sandbox]]\nbhtest compare <run folder> <run folder>\nbhtest sheet <run folder> <out.png> [name*] [columns]\nbhtest owner <file> | owner-diff <file>");
            return 3;
        }
        catch (Exception e) { Console.WriteLine("NOT RUN: " + e.Message); return 3; }
    }

    // ---- the sandbox

    static void Setup()
    {
        NoGame();
        if (!File.Exists(Game + "\\" + Exe)) CopyTree(Live, Game, "LogOutput.log");
        string data = Game + @"\Birds Hunting_Data";
        // Unity takes the save folder, the registry key and the crash folder from the company name. A name of the same length keeps the file valid.
        string ggm = data + @"\globalgamemanagers";
        byte[] b = File.ReadAllBytes(ggm), from = Encoding.ASCII.GetBytes("BuggyCode"), to = Encoding.ASCII.GetBytes("BHSandbox");
        int n = 0;
        for (int i = 0; i + from.Length <= b.Length; i++)
        {
            int k = 0;
            while (k < from.Length && b[i + k] == from[k]) k++;
            if (k == from.Length) { Buffer.BlockCopy(to, 0, b, i, to.Length); n++; }
        }
        if (n > 0) File.WriteAllBytes(ggm, b);
        File.WriteAllText(data + @"\app.info", "BHSandbox\nBirds Hunting");
        // without this file the game takes its own "Steam is not available" path
        File.Delete(data + @"\Plugins\x86_64\steam_api64.dll");
        File.Delete(Game + @"\steam_appid.txt");
        File.WriteAllText(Root + @"\sandbox.id", Root);
        Directory.CreateDirectory(Game + @"\BepInEx\patchers");
        // the mod as it came with the live game, kept apart as the base for every run
        if (!Directory.Exists(Root + @"\mod-live")) CopyTree(Live + @"\BepInEx\plugins\BirdsHuntingRifles", Root + @"\mod-live", null);
        Console.WriteLine("sandbox ready: " + Game + " (" + n + " names changed)");
    }

    static void CopyTree(string from, string to, string skip)
    {
        Directory.CreateDirectory(to);
        foreach (string f in Directory.GetFiles(from)) if (Path.GetFileName(f) != skip) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (string d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)), skip);
    }

    // Makes <to> the same as <mod> with the folders in <add> put into it under their own names. Copies only what differs.
    static void Mirror(string mod, List<string> add, string to)
    {
        Dictionary<string, string> want = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string top = mod.TrimEnd('\\');
        foreach (string x in Directory.GetFiles(top, "*", SearchOption.AllDirectories)) want[x.Substring(top.Length + 1)] = x;
        foreach (string f in add)
        {
            top = f.TrimEnd('\\');
            foreach (string x in Directory.GetFiles(top, "*", SearchOption.AllDirectories)) want[Path.GetFileName(top) + x.Substring(top.Length)] = x;
        }
        Directory.CreateDirectory(to);
        foreach (string x in Directory.GetFiles(to, "*", SearchOption.AllDirectories)) if (!want.ContainsKey(x.Substring(to.Length + 1))) File.Delete(x);
        foreach (KeyValuePair<string, string> w in want)
        {
            FileInfo s = new FileInfo(w.Value), d = new FileInfo(Path.Combine(to, w.Key));
            if (d.Exists && d.Length == s.Length && d.LastWriteTimeUtc == s.LastWriteTimeUtc) continue;
            Directory.CreateDirectory(d.DirectoryName);
            File.Copy(w.Value, d.FullName, true);
        }
    }

    // ---- a run

    static int Run(string[] a)
    {
        string scenario = null, dll = null, config = null, mode = "window", size = "1280x720", name;
        string mod = Root + @"\mod-live", dir = null, friendRoot = null;
        List<string> friends = new List<string>(), friendMods = new List<string>();
        List<string> add = new List<string>();
        int limit = 120;
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--out") dir = Path.GetFullPath(a[++i]);
            else if (a[i] == "--mod") mod = a[i + 1] == "none" ? a[++i].Substring(4) : Path.GetFullPath(a[++i]);
            else if (a[i] == "--dll") dll = Path.GetFullPath(a[++i]);
            else if (a[i] == "--add") add.Add(Path.GetFullPath(a[++i]));
            else if (a[i] == "--config") config = Path.GetFullPath(a[++i]);
            else if (a[i] == "--limit") limit = int.Parse(a[++i]);
            else if (a[i] == "--size") size = a[++i];
            else if (a[i] == "--mode") mode = a[++i];
            else if (a[i] == "--friend") { friends.Add(Path.GetFullPath(a[++i])); friendMods.Add(null); }
            else if (a[i] == "--friend-mod" && friends.Count > 0) friendMods[friends.Count - 1] = a[i + 1] == "none" ? a[++i] : Path.GetFullPath(a[++i]);
            else if (a[i] == "--friend-root") friendRoot = Path.GetFullPath(a[++i]).TrimEnd('\\');
            else if (scenario == null) scenario = Path.GetFullPath(a[i]);
            else throw new Exception("what is " + a[i] + "?");
        }
        if (scenario == null || !File.Exists(scenario)) throw new Exception("no such scenario: " + scenario);
        name = Path.GetFileNameWithoutExtension(scenario);
        if (dir == null) dir = Root + @"\runs\" + DateTime.Now.ToString("HHmmss") + "-" + name;
        if (dir.ToLowerInvariant().Contains("steamapps")) throw new Exception("results must not go into Steam's folders");

        if (mod == "") { mod = null; dll = null; config = null; }         // the game as it is
        List<Side> sides = new List<Side>();
        sides.Add(new Side { Root = Root, Scenario = scenario, Mod = mod, Dll = dll, Add = add, Config = config, Dir = dir });
        for (int k = 0; k < friends.Count; k++)
        {
            string friend = friends[k], friendMod = friendMods[k], friendAt = k == 0 && friendRoot != null ? friendRoot : Root + (k + 2);
            if (!File.Exists(friend)) throw new Exception("no such scenario: " + friend);
            if (!File.Exists(friendAt + @"\sandbox.id") || friendAt.ToLowerInvariant().Contains("steamapps")) throw new Exception("no sandbox for a friend in " + friendAt + ": see README.md");
            bool bare = friendMod == "none";
            sides.Add(new Side { Root = friendAt, Scenario = friend, Mod = bare ? null : friendMod ?? mod, Dll = bare || friendMod != null ? null : dll, Add = bare || friendMod != null ? new List<string>() : add, Config = bare ? null : config, Dir = dir + @"\friend" + (k == 0 ? "" : (k + 1).ToString()) });
        }

        using (Mutex one = new Mutex(false, "BirdsHuntingTestRunner"))
        {
            bool mine = false;
            try { mine = one.WaitOne(TimeSpan.FromMinutes(15)); } catch (AbandonedMutexException) { mine = true; }
            if (!mine) throw new Exception("another test run is still going on");
            try { return Play(sides, mode, size, limit); }
            finally { one.ReleaseMutex(); }
        }
    }

    static void Prepare(Side s, string mode)
    {
        // only an earlier run's results are ever cleared away
        if (Directory.Exists(s.Dir) && Directory.GetFileSystemEntries(s.Dir).Length > 0)
        {
            if (!File.Exists(s.Dir + @"\guard.txt")) throw new Exception("the results folder holds other things: " + s.Dir);
            foreach (string f in Directory.GetFiles(s.Dir)) if (Array.IndexOf(new string[] { ".png", ".json", ".txt", ".log", ".said" }, Path.GetExtension(f).ToLowerInvariant()) >= 0) File.Delete(f);
        }
        Directory.CreateDirectory(s.Dir);

        string ours = s.Plugins + @"\BirdsHuntingRifles";
        if (s.Mod != null) Mirror(s.Mod, s.Add, ours);
        else if (Directory.Exists(ours)) Directory.Delete(ours, true);               // this player has the game as it is
        if (s.Dll != null) File.Copy(s.Dll, ours + @"\BirdsHuntingRifles.dll", true);
        Directory.CreateDirectory(s.Plugins + @"\TestHarness");
        if (mode != "guard") File.Copy(Root + @"\BHTestHarness.dll", s.Plugins + @"\TestHarness\BHTestHarness.dll", true);
        File.Copy(Root + @"\BHTestGuard.dll", s.Game + @"\BepInEx\patchers\BHTestGuard.dll", true);
        string cfg = s.Game + @"\BepInEx\config\local.birdshunting.rifles.cfg";
        if (s.Config != null) File.Copy(s.Config, cfg, true); else File.Delete(cfg);     // every run starts with the mod's own defaults
        string data = s.Root + @"\data";
        if (Directory.Exists(data)) Directory.Delete(data, true);
        Directory.CreateDirectory(data); Directory.CreateDirectory(s.Root + @"\temp");
    }

    static void Begin(Side s, string mode, string size, bool pair, string shared)
    {
        string[] wh = size.Split('x');
        string line = "\"" + s.Game + "\\" + Exe + "\" -logFile \"" + s.Dir + "\\player.log\" -screen-fullscreen 0 -screen-width " + wh[0] + " -screen-height " + wh[1] + (mode == "batch" ? " -batchmode" : "");
        Dictionary<string, string> env = new Dictionary<string, string>();
        env["BHTEST_ROOT"] = s.Root; env["BHTEST_OUT"] = s.Dir; env["BHTEST_DATA"] = s.Root + @"\data"; env["BHTEST_SCENARIO"] = s.Scenario; env["BHTEST_MODE"] = mode;
        env["BHTEST_SHARED"] = pair ? shared : null;
        env["TEMP"] = s.Root + @"\temp"; env["TMP"] = s.Root + @"\temp"; env["DOORSTOP_DISABLE"] = null; env["SteamAppId"] = null; env["SteamGameId"] = null;
        bool tight;
        s.P = Start(line, s.Game, env, out s.Job, out tight);
        try { s.P.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
    }

    static int Play(List<Side> sides, string mode, string size, int limit)
    {
        NoGame();
        Stopwatch all = Stopwatch.StartNew();
        bool pair = sides.Count > 1, front = false;
        foreach (Side s in sides) Prepare(s, mode);
        ForgetOwnTraces();

        List<string> before = Owner();
        List<string> bad = new List<string>();
        string end = "ended by itself";
        Stopwatch run = Stopwatch.StartNew();
        IntPtr desk = CreateDesktopW("BHTest", null, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        if (desk == IntPtr.Zero) throw new Exception("no desktop of its own: error " + Marshal.GetLastWin32Error());
        try
        {
            foreach (Side s in sides) Begin(s, mode, size, pair, sides[0].Dir);
            while (sides.Exists(delegate(Side s) { return !s.P.HasExited; }))
            {
                Thread.Sleep(pair ? 100 : 250);
                if (run.Elapsed.TotalSeconds > limit) { end = "stopped after the time limit of " + limit + " s"; bad.Add(end); foreach (Side s in sides) Stop(s.P); break; }
                if (OtherGame() != null) { end = "stopped, because the owner started the real game"; bad.Add(end); foreach (Side s in sides) Stop(s.P); break; }
                uint who; GetWindowThreadProcessId(GetForegroundWindow(), out who);
                foreach (Side s in sides)
                {
                    if (s.P.HasExited) continue;
                    if (who == s.P.Id) front = true;
                    Sockets(s.P.Id, s.Net);
                    try { s.P.Refresh(); s.Peak = Math.Max(s.Peak, s.P.WorkingSet64); } catch (Exception) { }
                    if (s.Looked || run.Elapsed.TotalSeconds < 4) continue;
                    s.Looked = true;
                    try { foreach (ProcessModule m in s.P.Modules) if (m.ModuleName.ToLowerInvariant().Contains("steam") || m.ModuleName.ToLowerInvariant().Contains("gameoverlay")) s.Steam = m.FileName; } catch (Exception) { }
                }
            }
            foreach (Side s in sides) s.P.WaitForExit(5000);
        }
        finally
        {
            foreach (Side s in sides)
            {
                if (s.P != null && !s.P.HasExited) Stop(s.P);
                if (s.Job != IntPtr.Zero) CloseHandle(s.Job);       // takes the crash handler with it
            }
            CloseDesktop(desk);
        }
        double took = run.Elapsed.TotalSeconds;
        List<string> changed = Diff(before, Owner());
        ForgetOwnTraces();

        foreach (Side s in sides)
        {
            string tell = s == sides[0] ? "" : Path.GetFileName(s.Dir) + ": ";
            string log = s.Game + @"\BepInEx\LogOutput.log";
            if (File.Exists(log) && mode != "guard") File.Copy(log, s.Dir + @"\bepinex.log", true);
            string guard = File.Exists(s.Dir + @"\guard.txt") ? File.ReadAllText(s.Dir + @"\guard.txt") : "no answer";
            if (!guard.StartsWith("ok")) bad.Add(tell + "guard: " + guard);
            if (s.Steam != null) bad.Add(tell + "a Steam file was loaded: " + s.Steam);
            // two copies talk to each other on this PC, and to nobody else
            if (pair) s.Net.RemoveWhere(delegate(string n) { return n.StartsWith("udp 127.0.0.1:"); });
            foreach (string n in s.Net) bad.Add(tell + "network: " + n);
            File.WriteAllLines(s.Dir + @"\owner.txt", changed.Count == 0 ? new string[] { "unchanged: " + before.Count + " entries (saves, settings in the registry, live game folder)" } : changed.ToArray());

            string report = s.Dir + @"\report.json", result = "no report was written";
            if (mode == "guard") result = "guard only";
            else if (File.Exists(report))
            {
                string first = File.ReadAllLines(report)[1];
                result = first.Trim().TrimEnd(',');
                if (!first.Contains("\"ok\": true")) bad.Add(tell + "the scenario had problems, see report.json");
            }
            else bad.Add(tell + result);

            Console.WriteLine(s.Name + ": " + result + ", " + end + ", " + took.ToString("0.0") + " s (" + all.Elapsed.TotalSeconds.ToString("0.0") + " s with checks), peak " + s.Peak / 1048576 + " MB");
            Console.WriteLine("guard: " + guard + "; in front: " + (front ? "YES" : "never") + "; Steam: " + (s.Steam ?? "not loaded") + "; network: " + (s.Net.Count == 0 ? pair ? "only between the copies" : "none" : s.Net.Count.ToString()));
            if (File.Exists(s.Dir + @"\summary.txt")) Console.WriteLine(File.ReadAllText(s.Dir + @"\summary.txt").TrimEnd());
        }
        if (front) bad.Add("the game's window came to the front");
        foreach (string s in bad) Console.WriteLine("PROBLEM: " + s);
        Console.WriteLine("owner's files: " + (changed.Count == 0 ? "unchanged" : "CHANGED, see owner.txt"));
        Console.WriteLine("results: " + sides[0].Dir);
        return changed.Count > 0 ? 2 : bad.Count > 0 ? 1 : 0;
    }

    // ---- the owner's things. Only reads.

    static List<string> Owner()
    {
        List<string> l = new List<string>();
        string saves = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow\BuggyCode");
        DirectoryInfo top = new DirectoryInfo(saves);
        if (top.Exists)
        {
            l.Add("save|dir|" + top.FullName + "|" + top.LastWriteTimeUtc.Ticks);
            foreach (DirectoryInfo d in top.GetDirectories("*", SearchOption.AllDirectories)) l.Add("save|dir|" + d.FullName + "|" + d.LastWriteTimeUtc.Ticks);
            using (SHA256 sha = SHA256.Create())
                foreach (FileInfo f in top.GetFiles("*", SearchOption.AllDirectories))
                    using (FileStream s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        l.Add("save|file|" + f.FullName + "|" + f.Length + "|" + f.LastWriteTimeUtc.Ticks + "|" + BitConverter.ToString(sha.ComputeHash(s)).Replace("-", ""));
        }
        DirectoryInfo live = new DirectoryInfo(Live);
        foreach (FileSystemInfo f in live.GetFileSystemInfos("*", SearchOption.AllDirectories))
            l.Add("game|" + f.FullName + "|" + (f is FileInfo ? ((FileInfo)f).Length : 0) + "|" + f.LastWriteTimeUtc.Ticks);
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\BuggyCode", false)) if (k != null) Walk(k, l);
        l.Sort(StringComparer.Ordinal);
        return l;
    }

    static void Walk(RegistryKey k, List<string> l)
    {
        foreach (string v in k.GetValueNames())
        {
            object x = k.GetValue(v, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            l.Add("reg|" + k.Name + "|" + v + "|" + k.GetValueKind(v) + "|" + (x is byte[] ? BitConverter.ToString((byte[])x) : Convert.ToString(x)));
        }
        foreach (string s in k.GetSubKeyNames()) using (RegistryKey c = k.OpenSubKey(s, false)) { l.Add("reg|key|" + c.Name); Walk(c, l); }
    }

    static List<string> Diff(List<string> a, List<string> b)
    {
        HashSet<string> x = new HashSet<string>(a), y = new HashSet<string>(b);
        List<string> d = new List<string>();
        foreach (string s in a) if (!y.Contains(s)) d.Add("- " + s);
        foreach (string s in b) if (!x.Contains(s)) d.Add("+ " + s);
        return d;
    }

    // Unity itself still writes window numbers under the sandbox's own name. Both places exist only because of this tool.
    static void ForgetOwnTraces()
    {
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\BHSandbox", false);
        string low = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow\BHSandbox");
        if (Directory.Exists(low)) Directory.Delete(low, true);
    }

    // ---- processes

    static void NoGame() { string g = OtherGame(); if (g != null) throw new Exception("the game is running: " + g); }

    // A running copy of the game other than those this runner started.
    static readonly HashSet<int> started = new HashSet<int>();
    static string OtherGame()
    {
        foreach (Process p in Process.GetProcessesByName("Birds Hunting"))
            using (p) if (!started.Contains(p.Id)) return "process " + p.Id;
        return null;
    }

    static void Stop(Process p) { try { if (started.Contains(p.Id) && !p.HasExited) { p.Kill(); p.WaitForExit(5000); } } catch (Exception) { } }

    static Process Start(string line, string folder, Dictionary<string, string> env, out IntPtr job, out bool tight)
    {
        SortedDictionary<string, string> e = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry v in Environment.GetEnvironmentVariables()) e[(string)v.Key] = (string)v.Value;
        foreach (KeyValuePair<string, string> v in env) if (v.Value == null) e.Remove(v.Key); else e[v.Key] = v.Value;
        StringBuilder block = new StringBuilder();
        foreach (KeyValuePair<string, string> v in e) block.Append(v.Key).Append('=').Append(v.Value).Append('\0');
        block.Append('\0');
        STARTUPINFO si = new STARTUPINFO();
        si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
        si.lpDesktop = "BHTest";
        PROCESS_INFORMATION pi;
        IntPtr mem = Marshal.StringToHGlobalUni(block.ToString());
        // suspended, own environment, no console
        bool ok = CreateProcessW(null, new StringBuilder(line), IntPtr.Zero, IntPtr.Zero, false, 0x4 | 0x400 | 0x08000000, mem, folder, ref si, out pi);
        int err = Marshal.GetLastWin32Error();
        Marshal.FreeHGlobal(mem);
        if (!ok) throw new Exception("the game could not be started: error " + err);
        started.Add(pi.dwProcessId);
        Process p = Process.GetProcessById(pi.dwProcessId);
        // everything it starts ends together with this runner; where Windows allows it, it may not touch clipboard, screen mode or system settings either
        tight = Box(pi.hProcess, true, out job);
        if (!tight) Box(pi.hProcess, false, out job);
        ResumeThread(pi.hThread);
        CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
        return p;
    }

    static bool Box(IntPtr process, bool tight, out IntPtr job)
    {
        job = CreateJobObjectW(IntPtr.Zero, null);
        byte[] info = new byte[144];
        BitConverter.GetBytes(0x2000).CopyTo(info, 16);                 // LimitFlags: kill on close
        SetInformationJobObject(job, 9, info, info.Length);
        if (tight) SetInformationJobObject(job, 4, BitConverter.GetBytes(0x2 | 0x4 | 0x8 | 0x10 | 0x80), 4);
        if (AssignProcessToJobObject(job, process)) return true;
        CloseHandle(job); job = IntPtr.Zero;
        return false;
    }

    static void Sockets(int pid, HashSet<string> into)
    {
        foreach (int family in new int[] { 2, 23 })
        {
            int size = 0;
            GetExtendedTcpTable(null, ref size, false, family, 5, 0);
            byte[] t = new byte[size + 4096]; size = t.Length;
            if (GetExtendedTcpTable(t, ref size, false, family, 5, 0) != 0) continue;
            int n = BitConverter.ToInt32(t, 0), row = family == 2 ? 24 : 56;
            for (int i = 0; i < n; i++)
            {
                int o = 4 + i * row;
                if (BitConverter.ToInt32(t, o + (family == 2 ? 20 : 52)) != pid) continue;
                if (family == 2) into.Add("tcp " + t[o + 12] + "." + t[o + 13] + "." + t[o + 14] + "." + t[o + 15] + ":" + (t[o + 16] * 256 + t[o + 17]));
                else into.Add("tcp6 port " + (t[o + 44] * 256 + t[o + 45]));
            }
            size = 0;
            GetExtendedUdpTable(null, ref size, false, family, 1, 0);
            t = new byte[size + 4096]; size = t.Length;
            if (GetExtendedUdpTable(t, ref size, false, family, 1, 0) != 0) continue;
            n = BitConverter.ToInt32(t, 0); row = family == 2 ? 12 : 28;
            for (int i = 0; i < n; i++) if (BitConverter.ToInt32(t, 4 + i * row + row - 4) == pid) into.Add((family == 2 ? "udp " + t[4 + i * row] + "." + t[5 + i * row] + "." + t[6 + i * row] + "." + t[7 + i * row] + ":" : "udp6 port ") + (t[4 + i * row + (family == 2 ? 4 : 20)] * 256 + t[4 + i * row + (family == 2 ? 5 : 21)]));
        }
    }

    // ---- two runs side by side

    static int Compare(string a, string b)
    {
        int worst = 0;
        foreach (string f in Directory.GetFiles(a, "*.png"))
        {
            string g = Path.Combine(b, Path.GetFileName(f));
            if (!File.Exists(g)) { Console.WriteLine(Path.GetFileName(f) + ": missing in the second run"); worst = 1; continue; }
            using (Bitmap x = new Bitmap(f)) using (Bitmap y = new Bitmap(g))
            {
                if (x.Size != y.Size) { Console.WriteLine(Path.GetFileName(f) + ": other size"); worst = 1; continue; }
                Rectangle r = new Rectangle(0, 0, x.Width, x.Height);
                BitmapData p = x.LockBits(r, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb), q = y.LockBits(r, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                byte[] m = new byte[p.Stride * x.Height], n = new byte[q.Stride * y.Height];
                Marshal.Copy(p.Scan0, m, 0, m.Length); Marshal.Copy(q.Scan0, n, 0, n.Length);
                x.UnlockBits(p); y.UnlockBits(q);
                long sum = 0; int far = 0;
                for (int i = 0; i < m.Length; i += 4)
                {
                    int d = Math.Abs(m[i] - n[i]) + Math.Abs(m[i + 1] - n[i + 1]) + Math.Abs(m[i + 2] - n[i + 2]);
                    sum += d; if (d > 60) far++;
                }
                Console.WriteLine(Path.GetFileName(f).PadRight(34) + " average difference " + (sum / (m.Length / 4) / 3.0).ToString("0.00") + " of 255, clearly different " + (100.0 * far / (m.Length / 4)).ToString("0.00") + " %");
            }
        }
        foreach (string f in Directory.GetFiles(b, "*.png")) if (!File.Exists(Path.Combine(a, Path.GetFileName(f)))) Console.WriteLine(Path.GetFileName(f) + ": only in the second run");
        return worst;
    }

    // Many pictures on one, with their names.
    static void Sheet(string dir, string to, string filter, int columns)
    {
        string[] f = Directory.GetFiles(dir, filter + ".png");
        Array.Sort(f, StringComparer.OrdinalIgnoreCase);
        if (f.Length == 0) throw new Exception("no pictures " + filter + " in " + dir);
        int w = 1920 / columns, h = w * 9 / 16, rows = (f.Length + columns - 1) / columns;
        using (Bitmap b = new Bitmap(w * columns, h * rows)) using (Graphics g = Graphics.FromImage(b)) using (Font font = new Font("Segoe UI", 11, FontStyle.Bold))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            for (int i = 0; i < f.Length; i++)
            {
                int x = i % columns * w, y = i / columns * h;
                using (Image p = Image.FromFile(f[i])) g.DrawImage(p, x, y, w, h);
                string name = Path.GetFileNameWithoutExtension(f[i]);
                SizeF size = g.MeasureString(name, font);
                g.FillRectangle(Brushes.Black, x, y, size.Width, size.Height);
                g.DrawString(name, font, Brushes.White, x, y);
            }
            b.Save(to, ImageFormat.Png);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO { public int cb; public string lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags; public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessW(string app, StringBuilder line, IntPtr pa, IntPtr ta, bool inherit, int flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern uint ResumeThread(IntPtr t);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObjectW(IntPtr a, string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int kind, byte[] info, int length);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDesktopW(string name, string device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
    [DllImport("iphlpapi.dll")] static extern int GetExtendedTcpTable(byte[] t, ref int size, bool sort, int family, int kind, int zero);
    [DllImport("iphlpapi.dll")] static extern int GetExtendedUdpTable(byte[] t, ref int size, bool sort, int family, int kind, int zero);
}
