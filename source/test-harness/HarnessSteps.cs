using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace BHTest
{
    // The commands of a scenario file. README.md lists them.
    public partial class Steps
    {
        readonly Harness h;
        public string Note;
        public bool Ended;
        string[] a;

        public Steps(Harness harness) { h = harness; }

        static StepFailed Fail(string why) { return new StepFailed(why); }
        static float F(string s) { return float.Parse(s, CultureInfo.InvariantCulture); }
        string Arg(int i, string other) { return i < a.Length ? a[i] : other; }
        float Num(int i, float other) { return i < a.Length ? F(a[i]) : other; }
        int Int(int i, int other) { return i < a.Length ? int.Parse(a[i], CultureInfo.InvariantCulture) : other; }

        static SemiAutoShotgun Gun { get { SemiAutoShotgun g = UnityEngine.Object.FindFirstObjectByType<SemiAutoShotgun>(); if (g == null) throw Fail("there is no hunter here: load a map first"); return g; } }
        static HunterLook Look { get { HunterLook l = UnityEngine.Object.FindFirstObjectByType<HunterLook>(); if (l == null) throw Fail("there is no hunter here: load a map first"); return l; } }
        static HunterMovement Body { get { return UnityEngine.Object.FindFirstObjectByType<HunterMovement>(); } }
        static HunterProfile Me { get { if (HuntEconomy.Instance == null) throw Fail("there is no hunter here: load a map first"); return HuntEconomy.Instance.Player; } }
        static object Get(object o, string field) { FieldInfo f = Field(o.GetType(), field); if (f == null) throw Fail("no field " + field + " in " + o.GetType().Name); return f.GetValue(o); }
        static void Set(object o, string field, object v) { FieldInfo f = Field(o.GetType(), field); if (f == null) throw Fail("no field " + field + " in " + o.GetType().Name); f.SetValue(o, v); }
        static bool Busy(SemiAutoShotgun g) { return Get(g, "busy") != null; }
        static GunRig Rig(SemiAutoShotgun g) { return ((ViewmodelAnimator)Get(g, "viewmodel")).Rig; }

        static Key KeyOf(string s)
        {
            string l = s.ToLowerInvariant();
            if (l == "up" || l == "down" || l == "left" || l == "right") s += "Arrow";
            else if (l.Length == 1 && char.IsDigit(l[0])) s = "Digit" + l;
            else if (l == "shift" || l == "ctrl" || l == "alt") s = "Left" + s;
            try { return (Key)Enum.Parse(typeof(Key), s, true); } catch (ArgumentException) { throw Fail("no such key: " + s); }
        }

        public void Tidy() { if (rt != null) { Look.WorldCamera.targetTexture = null; } }

        public IEnumerator Do(string line)
        {
            List<string> w = new List<string>();
            foreach (Match m in Regex.Matches(line, "\"([^\"]*)\"|(\\S+)")) w.Add(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
            a = w.ToArray();
            switch (a[0].ToLowerInvariant())
            {
                case "scene": return Scene(a[1]);
                case "menu": return ToMenu();
                case "host": return Host(a[1]);
                case "join": return Join(Arg(1, "Friend"));
                case "say": return Now(delegate { File.WriteAllText(Shared(a[1]), Arg(2, "")); });
                case "hear": return Hear(a[1], Num(2, 60f));
                case "friend": return Friend();
                case "feed": return Feed(F(a[1]), Num(2, 30f), Int(3, 3));
                case "numbers": return Now(Numbers);
                case "parts": return Now(Parts);
                case "figure": return Figure();
                case "figuredata": return Now(FigureData);
                case "wait": return Wait(F(a[1]));
                case "frames": return Frames(int.Parse(a[1]));
                case "pace": return Now(delegate { h.Steady = a[1] != "real"; });
                case "seed": return Now(delegate { UnityEngine.Random.InitState(int.Parse(a[1])); });
                case "money": return Now(delegate { int by = int.Parse(a[1]) - Me.Money; if (by > 0) Me.Gift(by); else if (by < 0) Me.TrySpend(-by); });
                case "ammo": return Now(delegate { Me.AddToPouch((ShellType)int.Parse(a[1]), int.Parse(a[2])); Note = "pouch " + a[1] + ": " + Me.Pouch((ShellType)int.Parse(a[1])); });
                case "give": return Now(delegate { Gun.PutGun(int.Parse(a[1]), Int(2, 1) - 1); });
                case "equip": return Equip(int.Parse(a[1]), Int(2, 0));
                case "aim": return Aim(a[1] == "on");
                case "fire": return Fire(Int(1, 1));
                case "hold": return Hold(F(a[1]));
                case "reload": return Reload();
                case "key": return Tap(KeyOf(a[1]), Num(2, 0f));
                case "down": return Now(delegate { Pad.Press(KeyOf(a[1]), true); });
                case "up": return Now(delegate { Pad.Press(KeyOf(a[1]), false); });
                case "wheel": return Now(delegate { Pad.Wheel(F(a[1])); });
                case "stand": return Stand(new Vector3(F(a[1]), F(a[2]), F(a[3])), Num(4, 0f));
                case "at": return At(a[1], Num(2, 1.9f), a.Length > 3 ? (float?)F(a[3]) : null);
                case "look": return LookTo(F(a[1]), F(a[2]));
                case "lookat": return Now(delegate { Face(a.Length > 3 ? new Vector3(F(a[1]), F(a[2]), F(a[3])) : Box(One(a[1])).center); });
                case "track": return Track(F(a[1]), Num(2, 0f));
                case "shoot": return Shoot();
                case "shop": return Shop(Int(1, -1));
                case "buy": return Buy(int.Parse(a[1]), Int(2, 1));
                case "customize": return Customize();
                case "close": return Close();
                case "birds": return Birds();
                case "pic": return Pic(a[1]);
                case "find": return Now(FindAll);
                case "get": return Now(delegate { object v = Read(a[1]); h.Out.Value(a[1], v); Note = Report.Show(v); });
                case "set": return Now(delegate { Write(a[1], a[2]); });
                case "expect": return Now(Expect);
                case "call": return Call();
                case "day": return Now(Day);
                case "perf": return Perf(a[1], Num(2, 5f));
                case "allow": return Now(delegate { h.Out.Allowed.Add(a[1]); });
                case "bake": return Bake(a[1]);
                case "log": return Now(delegate { Note = string.Join(" ", a, 1, a.Length - 1); });
                case "end": return Now(delegate { Ended = true; });
                default: throw Fail("no such command: " + a[0]);
            }
        }

        static IEnumerator Now(Action what) { what(); yield return null; }
        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
        static IEnumerator Wait(float seconds) { float t = Time.time + seconds; double real = Time.realtimeSinceStartupAsDouble + seconds + 10; while (Time.time < t && Time.realtimeSinceStartupAsDouble < real) yield return null; }

        IEnumerator Until(Func<bool> done, float realSeconds, string what)
        {
            double end = h.Out.Now + realSeconds;
            while (!done()) { if (h.Out.Now > end) throw Fail("still waiting after " + realSeconds + " s: " + what); yield return null; }
        }

        // ---- maps

        IEnumerator ToMenu()
        {
            Pad.Release();
            if (h.Now != null) { Report.Memory(h.Now); h.Now = null; }
            if (GameSession.Instance != null) NetSession.BackToMenu();
            yield return Until(delegate { return SceneManager.GetActiveScene().name == "MainMenu" && !LoadingScreen.Showing && NetSession.Instance != null; }, 40f, "the main menu");
            yield return Frames(5);
        }

        IEnumerator Scene(string scene) { return Scene(scene, false); }
        IEnumerator Scene(string scene, bool host)
        {
            string real = GameMaps.Of(scene).Scene;
            if (!string.Equals(real, scene, StringComparison.OrdinalIgnoreCase)) throw Fail("no such map: " + scene);
            yield return ToMenu();
            double t = h.Out.Now;
            GameSession.Slot = SaveGame.NewSlot();
            GameSession.NewTitle = "Test"; GameSession.NewFriendlyFire = Arg(2, "") == "ff"; GameSession.NewBots = false; GameSession.NewMap = real;
            if (host) Meet(true); else NetSession.Instance.StartSolo(true);
            yield return Until(delegate { return SceneManager.GetActiveScene().name == real && !LoadingScreen.Showing && HuntEconomy.Instance != null && UnityEngine.Object.FindFirstObjectByType<SemiAutoShotgun>() != null; }, 60f, "the map " + real);
            yield return Frames(20);
            if (SteamPlatform.Ready || NetSession.IsMultiplayer != host) throw Fail("this is not the kind of game that was asked for");
            Note = "playing after " + Report.Show(h.Out.Now - t) + " s";
            h.Skip = 5;
            h.Now = new Report.Frames(); h.Now.Name = real; h.Out.Perf.Add(h.Now);
        }

        // ---- guns

        IEnumerator Equip(int id, int key)
        {
            SemiAutoShotgun g = Gun;
            if (g.RigIn(id) == null) throw Fail("the game knows no gun " + id);
            HunterProfile me = Me;
            int k = me.KeyOf(id);
            if (k < 0 || key > 0)
            {
                if (key <= 0) { key = me.FreeKey + 1; if (key <= 0) key = 4; }
                g.PutGun(id, key - 1);
                k = me.KeyOf(id);
                if (k < 0) throw Fail("gun " + id + " did not get a number");
                yield return Frames(3);
            }
            for (int i = 0; i < 3 && g.EquippedSlot != id; i++)
            {
                yield return Until(delegate { return !Busy(g); }, 10f, "the last gun being put away");
                if (g.EquippedSlot == id) break;
                yield return Tap(Key.Digit1 + k, 0f);
                float t = Time.time + 2f;
                while (Time.time < t && g.EquippedSlot != id) yield return null;
            }
            if (g.EquippedSlot != id) throw Fail("gun " + id + " is not in hand, but " + g.EquippedSlot);
            yield return Until(delegate { return !Busy(g); }, 10f, "the gun coming up");
            yield return Wait(0.3f);
            Note = Rig(g).NameInText + ", " + g.Rounds + " of " + g.Capacity + " rounds, " + g.Reserve + " in the pouch";
        }

        IEnumerator Aim(bool on) { Pad.Right(on); yield return Wait(on ? 0.6f : 0.4f); if (on && !Look.IsAiming) throw Fail("the gun is not aimed"); }

        IEnumerator Fire(int shots)
        {
            SemiAutoShotgun g = Gun;
            int first = g.Rounds;
            for (int i = 0; i < shots; i++)
            {
                int before = g.Rounds;
                if (before == 0) throw Fail("empty after " + i + " shots");
                Pad.Left(true); yield return Frames(2);
                float t = Time.time + 2f;
                while (g.Rounds >= before && Time.time < t) yield return null;
                Pad.Left(false);
                if (g.Rounds >= before) throw Fail("no shot: still " + before + " rounds");
                yield return Frames(2);
                if (i < shots - 1) yield return Until(delegate { return !Busy(g) && Time.time >= (float)Get(g, "nextShotTime"); }, 10f, "the next shot");
            }
            Note = "rounds " + first + " -> " + g.Rounds;
        }

        IEnumerator Hold(float seconds)
        {
            SemiAutoShotgun g = Gun;
            int first = g.Rounds;
            Pad.Left(true); yield return Wait(seconds); Pad.Left(false); yield return Frames(3);
            Note = "rounds " + first + " -> " + g.Rounds;
        }

        IEnumerator Reload()
        {
            SemiAutoShotgun g = Gun;
            yield return Until(delegate { return !Busy(g) || g.IsReloading; }, 10f, "the last shot");
            int first = g.Rounds;
            float from = Time.time;
            if (!g.IsReloading) yield return Tap(Key.R, 0f);
            float t = Time.time + 1.5f;
            while (!g.IsReloading && Time.time < t) yield return null;
            if (!g.IsReloading) throw Fail("no reload began: " + g.Rounds + " of " + g.Capacity + ", " + g.Reserve + " in the pouch");
            yield return Until(delegate { return !g.IsReloading; }, 40f, "the reload");
            if (g.Rounds <= first) throw Fail("nothing was loaded: " + first + " -> " + g.Rounds);
            Note = "rounds " + first + " -> " + g.Rounds + " in " + Report.Show(Time.time - from) + " s";
        }

        static IEnumerator Tap(Key k, float seconds)
        {
            Pad.Press(k, true);
            if (seconds > 0f) yield return Wait(seconds); else yield return Frames(2);
            Pad.Press(k, false);
            yield return Frames(2);
        }

        // ---- where the hunter stands

        IEnumerator Stand(Vector3 p, float yaw) { Body.Teleport(p, yaw); yield return Frames(3); Note = Report.Show(Body.transform.position); }
        IEnumerator LookTo(float yaw, float pitch) { Set(Look, "yaw", yaw); Set(Look, "pitch", pitch); yield return Frames(2); }

        static void Face(Vector3 to)
        {
            HunterLook l = Look;
            Vector3 d = to - l.WorldCamera.transform.position;
            Set(l, "yaw", Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg);
            Set(l, "pitch", -Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg);
        }

        // In front of a thing, on the ground, with nothing in between.
        IEnumerator At(string name, float distance, float? yaw)
        {
            Transform t = One(name);
            Bounds b = Box(t);
            Vector3 c = b.center;
            float start;
            if (yaw != null) start = yaw.Value;
            else if (t.GetComponentInParent<Interactable>() != null || t.GetComponentInChildren<Interactable>() != null) start = Quaternion.LookRotation(Flat(t.forward)).eulerAngles.y;
            else start = Quaternion.LookRotation(Flat(Body.transform.position - c)).eulerAngles.y;
            float reach = distance + (yaw == null && t.GetComponentInParent<Interactable>() != null ? 0f : Mathf.Min(b.extents.x, b.extents.z));
            Vector3? spot = null;
            for (int i = 0; i < 24 && spot == null; i++)
            {
                if (yaw != null && i > 0) break;
                float turn = start + (i % 2 == 0 ? 1 : -1) * ((i + 1) / 2) * 15f;
                Vector3 p = c + Quaternion.Euler(0f, turn, 0f) * Vector3.forward * reach;
                RaycastHit hit;
                if (!Physics.Raycast(new Vector3(p.x, c.y + 1.2f, p.z), Vector3.down, out hit, 12f, ~0, QueryTriggerInteraction.Ignore)) continue;
                p = hit.point + Vector3.up * 0.05f;
                if (Physics.CheckCapsule(p + Vector3.up * 0.4f, p + Vector3.up * 1.5f, 0.28f, ~(1 << Body.gameObject.layer), QueryTriggerInteraction.Ignore)) continue;
                Vector3 eye = p + Vector3.up * 1.65f;
                if (Physics.Linecast(eye, c, out hit, ~(1 << Body.gameObject.layer), QueryTriggerInteraction.Ignore) && !hit.transform.IsChildOf(t) && !t.IsChildOf(hit.transform) && !b.Contains(hit.point) && (hit.point - c).magnitude > b.extents.magnitude) continue;
                spot = p;
            }
            bool free = spot != null;
            if (!free) spot = new Vector3(c.x, b.min.y, c.z) + Quaternion.Euler(0f, start, 0f) * Vector3.forward * reach;
            Body.Teleport(spot.Value, 0f);
            yield return Frames(4);
            Face(c);
            yield return Frames(3);
            Note = PathOf(t) + " at " + Report.Show(c) + (free ? "" : ", no free place in front of it");
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude < 1e-6f ? Vector3.forward : v.normalized; }

        // ---- the shop

        static GunShop Page { get { return (GunShop)Field(typeof(GunShop), "instance").GetValue(null); } }

        IEnumerator Shop(int gun)
        {
            if (!GunShop.IsOpen)
            {
                Interactable rack = null;
                Vector3 me = Body.transform.position;
                foreach (Interactable i in UnityEngine.Object.FindObjectsByType<Interactable>(FindObjectsSortMode.None))
                    if (i.Kind == Interactable.Use.GunShop && (rack == null || (i.transform.position - me).sqrMagnitude < (rack.transform.position - me).sqrMagnitude)) rack = i;
                if (rack == null) throw Fail("no gun shop on this map");
                GunShop.Open(rack, Gun, Look);
                yield return Frames(3);
                if (!GunShop.IsOpen) throw Fail("the shop page did not open");
            }
            if (gun >= 0)
            {
                List<int> guns = (List<int>)Get(Page, "guns");
                if (!guns.Contains(gun)) throw Fail("gun " + gun + " is not in the shop, only " + Report.Show(guns));
                Set(Page, "chosen", gun);
            }
            // the page runs on real time
            double t = h.Out.Now + 1.2;
            while (h.Out.Now < t) yield return null;
        }

        IEnumerator Buy(int gun, int key)
        {
            yield return Shop(gun);
            int money = Me.Money;
            Set(Page, "moving", gun);
            AccessTools.Method(typeof(GunShop), "Put").Invoke(Page, new object[] { key - 1 });
            yield return Frames(3);
            if (!Me.Owns(gun)) throw Fail("gun " + gun + " was not bought, money " + money);
            Note = "paid " + (money - Me.Money);
        }

        IEnumerator Customize()
        {
            yield return Tap(Key.C, 0f);
            double t = h.Out.Now + 0.9;
            while (h.Out.Now < t) yield return null;
            Type m = Kind("HuntGuns.CustomizeMenu");
            Note = "open: " + Field(m, "open").GetValue(null);
        }

        IEnumerator Close()
        {
            for (int i = 0; i < 4 && GunShop.IsOpen; i++) { yield return Tap(Key.Escape, 0f); yield return Frames(5); }
            if (GunShop.IsOpen) throw Fail("the shop page does not close");
            yield return Frames(5);
        }

        // ---- birds

        IEnumerator Birds()
        {
            DuckSpawner s = UnityEngine.Object.FindFirstObjectByType<DuckSpawner>(FindObjectsInactive.Include);
            if (a[1] == "off" || a[1] == "on") { if (s != null) s.enabled = a[1] == "on"; yield break; }
            if (a[1] == "clear") { foreach (Duck d in new List<Duck>(Duck.Active)) d.Retire(); yield return null; Note = Duck.Active.Count + " left"; yield break; }
            if (s == null) throw Fail("this map sends no birds");
            int n = int.Parse(a[1]);
            string want = Arg(2, "");
            float far = Num(3, 30f), high = Num(4, 8f);
            List<Duck> all = s.AllPrefabs();
            Duck kind = want == "" ? all[0] : all.Find(delegate(Duck d) { return string.Equals(d.Species.ToString(), want, StringComparison.OrdinalIgnoreCase); });
            if (kind == null) { List<string> names = new List<string>(); foreach (Duck d in all) names.Add(d.Species.ToString()); throw Fail("no " + want + " here, only " + Report.Show(names)); }
            Transform me = Look.transform;
            for (int i = 0; i < n; i++)
            {
                Vector3 at = me.position + me.forward * (far + i % 3) + me.right * (-12f - 1.6f * i) + Vector3.up * (high + i % 2);
                s.Take(kind).Launch(at, me.right, at + me.right * 60f, 11f);
            }
            yield return Frames(2);
            Note = Duck.Active.Count + " birds in the air and on the ground";
        }

        // Keeps the nearest bird in the sights. With a speed given, leads it.
        IEnumerator Track(float seconds, float speed)
        {
            float end = Time.time + seconds;
            Duck best = null;
            while (Time.time < end)
            {
                Vector3 eye = Look.WorldCamera.transform.position;
                if (best == null || !best.isActiveAndEnabled || best.CurrentState != Duck.State.Flying)
                {
                    best = null;
                    foreach (Duck d in Duck.Active) if (d.CurrentState == Duck.State.Flying && (best == null || (d.transform.position - eye).sqrMagnitude < (best.transform.position - eye).sqrMagnitude)) best = d;
                }
                if (best != null) Face(best.transform.position + (speed > 0f ? best.Velocity * ((best.transform.position - eye).magnitude / speed) : Vector3.zero));
                yield return null;
            }
            Note = best == null ? "no bird in the air" : best.Species + " at " + Report.Show((best.transform.position - Look.WorldCamera.transform.position).magnitude) + " m";
        }

        // 0: the night begins to lift, 0.5: the middle of the day, 1: dark again. The sun then stands still.
        void Day()
        {
            DayCycle d = DayCycle.Instance;
            if (d == null) { Note = "no day and night on this map"; return; }
            Set(d, "holdAt", Mathf.Clamp(F(a[1]), 0.001f, 0.999f) * d.CycleSeconds);
        }

        // ---- measuring

        IEnumerator Perf(string name, float seconds)
        {
            bool steady = h.Steady;
            Report.Frames was = h.Now, f = new Report.Frames();
            f.Name = name; h.Out.Perf.Add(f);
            h.Steady = false; h.Uncapped = true;
            yield return Frames(10);
            h.Now = f;
            double end = h.Out.Now + seconds;
            while (h.Out.Now < end) yield return null;
            Report.Memory(f);
            h.Now = was; h.Steady = steady; h.Uncapped = false;
        }

        IEnumerator Bake(string folder)
        {
            string root = Environment.GetEnvironmentVariable("BHTEST_ROOT"), at = Path.GetFullPath(Path.Combine(root, folder)), ours = Path.GetFullPath(Path.Combine(root, "..")) + "\\";
            if (!at.StartsWith(ours, StringComparison.OrdinalIgnoreCase)) throw Fail("only folders in " + ours + " may be written to");
            MethodInfo bake = AccessTools.Method(Kind("HuntGuns.GunModel"), "Bake");
            int n = 0;
            List<string> all = new List<string>(Directory.GetDirectories(at, "*", SearchOption.AllDirectories));
            all.Add(at);
            foreach (string d in all)
            {
                if (Directory.GetFiles(d, "*.png").Length == 0) continue;
                n += (int)bake.Invoke(null, new object[] { d });
                yield return null;
            }
            Note = n + " pictures";
        }
    }
}
