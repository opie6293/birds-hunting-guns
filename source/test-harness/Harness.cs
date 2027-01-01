using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace BHTest
{
    // Plays a scenario file in the sandboxed game. The name sorts before the mod's, so that it is loaded first.
    [BepInPlugin("a.bhtest.harness", "Test harness", "1.0.0")]
    public class Harness : BaseUnityPlugin
    {
        public static Harness I;
        public Report Out;
        public string Dir;
        public bool Steady = true;             // every frame is 1/60 s of game time, as fast as the PC can
        public Report.Frames Now;
        public int Skip;                       // frames not worth measuring: after a picture or a load
        bool finished;

        void Awake()
        {
            I = this;
            Dir = Environment.GetEnvironmentVariable("BHTEST_OUT");
            string data = Environment.GetEnvironmentVariable("BHTEST_DATA");
            if (string.IsNullOrEmpty(Dir) || string.IsNullOrEmpty(data)) { Process.GetCurrentProcess().Kill(); return; }
            Out = new Report(Dir);
            Application.runInBackground = true;
            try { Redirect.Install(new Harmony("a.bhtest.harness"), data); }
            catch (Exception e) { Die("the sandbox is not tight: " + e); return; }
            StartCoroutine(Play());
        }

        void Die(string why)
        {
            Out.Fatal(why);
            Out.Write(false);
            Process.GetCurrentProcess().Kill();
        }

        void Update()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = Steady ? -1 : Uncapped ? -1 : 60;
            Time.captureDeltaTime = Steady ? 1f / 60f : 0f;
            if (Skip > 0) Skip--; else if (Now != null) Now.Ms.Add(Time.unscaledDeltaTime * 1000f);
        }
        public bool Uncapped;

        IEnumerator Play()
        {
            string[] lines = File.ReadAllLines(Environment.GetEnvironmentVariable("BHTEST_SCENARIO"));
            yield return null;
            Pad.Init();
            if (SteamPlatform.Ready) { Die("Steam is connected"); yield break; }
            Steps steps = new Steps(this);
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                steps.Note = null;
                string wrong = null;
                double from = Out.Now;
                // pumped by hand, so that a problem ends one step and not the run
                Stack<IEnumerator> stack = new Stack<IEnumerator>();
                try { stack.Push(steps.Do(line)); } catch (Exception e) { wrong = Why(e); }
                while (stack.Count > 0 && wrong == null)
                {
                    bool more = false;
                    try { more = stack.Peek().MoveNext(); } catch (Exception e) { wrong = Why(e); break; }
                    if (!more) { stack.Pop(); continue; }
                    IEnumerator inner = stack.Peek().Current as IEnumerator;
                    if (inner != null) stack.Push(inner); else yield return stack.Peek().Current;
                }
                if (wrong != null) { Pad.Release(); steps.Tidy(); }
                Out.Step(line, wrong == null, Out.Now - from, wrong ?? steps.Note);
                Out.Write(false);
                if (steps.Ended) break;
            }
            Pad.Release();
            if (Now != null) Report.Memory(Now);
            finished = true;
            Out.Write(true);
            yield return null;
            Application.Quit();
            double t = Out.Now;
            while (Out.Now < t + 4) yield return null;
            Process.GetCurrentProcess().Kill();
        }

        static string Why(Exception e)
        {
            while (e is System.Reflection.TargetInvocationException && e.InnerException != null) e = e.InnerException;
            if (e is IndexOutOfRangeException && e.StackTrace != null && e.StackTrace.Contains("BHTest.Steps.Do")) return "this command needs more words";
            return e is StepFailed || e is FormatException ? e.Message : e.ToString();
        }

        void OnApplicationQuit() { if (Out != null) Out.Write(finished); }
    }

    public class StepFailed : Exception { public StepFailed(string why) : base(why) { } }
}
