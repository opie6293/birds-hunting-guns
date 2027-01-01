using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Mono.Cecil;

// Runs before any code of the game. Ends the process when this is not the sandboxed copy, started by the runner.
public static class BHTestGuard
{
    public static IEnumerable<string> TargetDLLs { get { return new string[0]; } }
    public static void Patch(AssemblyDefinition a) { }

    public static void Initialize()
    {
        string problem;
        try { problem = Problem(); }
        catch (Exception e) { problem = "the check itself failed: " + e; }
        string dir = Environment.GetEnvironmentVariable("BHTEST_OUT");
        if (!string.IsNullOrEmpty(dir)) File.WriteAllText(Path.Combine(dir, "guard.txt"), problem == null ? "ok " + Desktop() : "refused: " + problem);
        // "guard" mode: show that the check works without letting the game itself run
        if (problem != null || Environment.GetEnvironmentVariable("BHTEST_MODE") == "guard") Process.GetCurrentProcess().Kill();
    }

    static string Problem()
    {
        string root = Environment.GetEnvironmentVariable("BHTEST_ROOT");
        if (string.IsNullOrEmpty(root)) return "not started by the test runner";
        root = Path.GetFullPath(root).TrimEnd('\\');
        string game = Path.GetFullPath(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName)).TrimEnd('\\');
        if (!string.Equals(game, root + "\\game", StringComparison.OrdinalIgnoreCase)) return "the game is not in the sandbox: " + game;
        if (game.ToLowerInvariant().Contains("steamapps")) return "this is a Steam folder: " + game;
        string mark = Path.Combine(root, "sandbox.id");
        if (!File.Exists(mark) || !string.Equals(File.ReadAllText(mark).Trim(), root, StringComparison.OrdinalIgnoreCase)) return "sandbox.id is missing or belongs to another folder";
        string data = Path.Combine(game, "Birds Hunting_Data");
        if (File.ReadAllLines(Path.Combine(data, "app.info"))[0].Trim() != "BHSandbox") return "app.info still names the owner's save folder";
        string all = Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(Path.Combine(data, "globalgamemanagers")));
        if (all.Contains("BuggyCode") || !all.Contains("BHSandbox")) return "globalgamemanagers still names the owner's save folder and registry key";
        if (File.Exists(Path.Combine(data, "Plugins\\x86_64\\steam_api64.dll"))) return "steam_api64.dll is in the sandbox";
        string saves = Environment.GetEnvironmentVariable("BHTEST_DATA");
        if (string.IsNullOrEmpty(saves) || !Path.GetFullPath(saves).StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) return "no save folder inside the sandbox was given";
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-logFile") < 0) return "no log file was given";
        if (Environment.GetEnvironmentVariable("BHTEST_MODE") != "batch" && Desktop() == "Default") return "the window would open on the owner's desktop";
        return null;
    }

    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformationW(IntPtr h, int index, StringBuilder text, int bytes, out int needed);
    public static string Desktop()
    {
        StringBuilder b = new StringBuilder(256);
        int n;
        return GetUserObjectInformationW(GetThreadDesktop(GetCurrentThreadId()), 2, b, 512, out n) ? b.ToString() : "?";
    }
}
