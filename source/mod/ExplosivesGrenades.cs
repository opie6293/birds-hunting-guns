using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HuntGuns
{
    // props/<id>/prop.json of a thrown grenade. What is left out keeps the numbers in BoomGrenades.kinds.
    [Serializable]
    public class ThrowInfo
    {
        public float speed = 18.5f;              // m/s out of the hand
        public float fuse = 4f;                  // seconds after it has left the hand
        public float radius = 7f, power = 1f;    // of the blast; of a smoke grenade: how far it drives birds away, and no blast
        public float smoke;                      // seconds of smoke; 0 = it explodes
        public float bounce = 0.35f, roll = 1.6f;
        public float thick = 0.035f;             // metres: half its thickness
        public bool floats, lies;                // swims; lies flat on the ground instead of rolling like a ball
        public float[] hold, holdTurn;           // in the left hand: +X thumb's opposite, +Y out of the palm, +Z along the fingers
    }

    // One grenade on its way, or lying there until its time is up.
    class Thrown
    {
        public ThrowInfo Info;                   // null: a 40 mm grenade that was too close to go off, it just lies there
        public GameObject Body;
        public Vector3 At, Speed;
        public float Left;
        public Color Colour;
        public bool Shown;                       // another hunter's, for the eye only
        public ulong From;
        public int Id;
        AudioSource voice;
        bool wet, resting, touching, smoking;
        float face, still, puff, flush, spin = 560f;
        Vector3 ground = Vector3.up, axis = Vector3.right;

        float Thick { get { return Info != null ? Info.thick : 0.02f; } }

        public void End() { if (Body != null) UnityEngine.Object.Destroy(Body); }

        public bool Step(BoomWorld w, float dt)
        {
            Left -= dt;
            if (Left <= 0f)
            {
                if (Info == null || smoking) return false;
                if (Info.smoke <= 0f)
                {
                    if (Shown) return Left > -2f;        // its blast is announced by the hunter who threw it
                    Online.Over(Id);
                    Explosives.Detonate(At + Vector3.up * 0.05f, Info.radius, Info.power, Explosives.CountGrenade());
                    return false;
                }
                smoking = true;
                Left = Info.smoke;
                if (Body != null) voice = BoomWorld.Voice(Body.transform, 0.35f, 1.25f, 3f);
            }
            float moved = dt;
            for (int guard = 0; !resting && moved > 0f && guard < 10; guard++)
            {
                float t = Mathf.Min(moved, 0.02f);
                moved -= t;
                Advance(t);
            }
            if (Body != null) Turn(dt);
            if (smoking) Smoke(w, dt);
            return At.y > -200f;
        }

        void Advance(float t)
        {
            if (!wet) Speed.y -= 9.81f * t;
            else if (Info != null && Info.floats)
            {
                Pond p = Pond.Instance;
                float top = p != null && p.Contains(At) ? p.SurfaceHeight(At) : face;
                Speed.y += ((top - At.y) * 22f - Speed.y * 5f) * t;              // bobs until it lies still on the waves
                float slow = Mathf.Exp(-2f * t);
                Speed.x *= slow; Speed.z *= slow;
            }
            else Speed = Vector3.Lerp(Speed, new Vector3(0f, -1.1f, 0f), 1f - Mathf.Exp(-5f * t));

            Vector3 path = Speed * t;
            float length = path.magnitude;
            if (length < 1e-5f) return;
            Vector3 way = path / length;
            int mask = wet ? Explosives.Ground & ~(1 << 4) : Explosives.Ground;
            RaycastHit hit;
            bool struck = Physics.SphereCast(At, Thick, way, out hit, length, mask, QueryTriggerInteraction.Ignore);
            float far = struck ? hit.distance : 0f;
            // a ball that touches something from the start does not feel it: then its middle decides
            if (!struck && Physics.Raycast(At, way, out hit, length, mask, QueryTriggerInteraction.Ignore)) { struck = true; far = Mathf.Max(0f, hit.distance - Thick); }
            touching = struck;
            if (!struck) { At += path; return; }
            if (hit.collider.gameObject.layer == 4)
            {
                wet = true; touching = false;
                face = hit.point.y;
                At = hit.point;
                if (HuntEffects.Instance != null) { HuntEffects.Instance.EmitSplash(hit.point, 0.45f); HuntEffects.Instance.EmitRipple(hit.point, 1.6f); }
                if (HuntAudio.Instance != null) BoomWorld.Get().Hear(HuntAudio.Instance.SmallSplash, hit.point, 0.7f, UnityEngine.Random.Range(0.85f, 1f), 5f);
                Speed *= 0.3f;
                return;
            }
            ground = hit.normal;
            At += way * far + ground * 0.002f;
            float into = -Vector3.Dot(Speed, ground);
            if (into <= 0f) return;
            Vector3 along = Speed + ground * into;
            if (into > 1f)
            {
                Speed = along * 0.72f + ground * into * (Info != null ? Info.bounce : 0.3f);
                spin *= 0.6f;
                if (into > 1.4f && HuntAudio.Instance != null) BoomWorld.Get().Hear(HuntAudio.Instance.GroundThud, At, Mathf.Clamp01(into * 0.06f), UnityEngine.Random.Range(1.3f, 1.6f), 4f);
                if (into > 3f && HuntEffects.Instance != null) HuntEffects.Instance.EmitImpact(At, ground, true);
                return;
            }
            // rolls out
            Speed = along * Mathf.Exp(-(Info != null ? Info.roll : 2.5f) * t);
            spin = Speed.magnitude / Thick * Mathf.Rad2Deg;
            still = ground.y > 0.7f && Speed.sqrMagnitude < 0.05f ? still + t : 0f;
            resting = still > 0.2f;
        }

        void Turn(float dt)
        {
            Transform b = Body.transform;
            b.position = At;
            if (resting) return;
            Vector3 flat = new Vector3(Speed.x, 0f, Speed.z);
            if (flat.sqrMagnitude > 0.04f) axis = Vector3.Cross(Vector3.up, flat.normalized);
            if (wet)
            {
                // the heavy end hangs down
                Vector3 up = Info != null && Info.floats && Info.lies ? Vector3.ProjectOnPlane(b.up, Vector3.up) : Vector3.up;
                if (up.sqrMagnitude > 0.01f) b.rotation = Quaternion.Slerp(b.rotation, Quaternion.FromToRotation(b.up, up.normalized) * b.rotation, 1f - Mathf.Exp(-3f * dt));
                return;
            }
            if (touching && Info != null && Info.lies)
            {
                Vector3 up = Vector3.ProjectOnPlane(b.up, ground);
                if (up.sqrMagnitude > 0.01f) b.rotation = Quaternion.Slerp(b.rotation, Quaternion.FromToRotation(b.up, up.normalized) * b.rotation, 1f - Mathf.Exp(-14f * dt));
                return;
            }
            b.rotation = Quaternion.AngleAxis(Mathf.Min(spin, 900f) * dt, axis) * b.rotation;
        }

        // A thick coloured cloud. Birds that sit in it or near it want to be elsewhere.
        void Smoke(BoomWorld w, float dt)
        {
            Vector3 from = wet && Info.floats ? At + Vector3.up * 0.08f : At;
            bool drowned = wet && !Info.floats;
            if (voice != null) voice.volume = Mathf.MoveTowards(voice.volume, Left < 2f ? 0f : 0.35f * GameSettings.GunshotVolume, dt * 0.3f);
            for (puff += dt * (Left > 2f ? 26f : 8f); puff > 1f; puff -= 1f)
            {
                if (drowned) continue;
                Color c = Colour * UnityEngine.Random.Range(0.85f, 1.1f);
                c.a = 1f;
                w.Smoke(from, Vector3.up * UnityEngine.Random.Range(0.4f, 2.4f) + UnityEngine.Random.insideUnitSphere * 3.2f + new Vector3(0.9f, 0f, 0.5f), UnityEngine.Random.Range(2.5f, 6.5f), UnityEngine.Random.Range(4f, 8f), c);
            }
            flush -= dt;
            if (flush > 0f || drowned || Shown) return;
            flush = 0.5f;
            List<Duck> all = Duck.Active;
            for (int i = 0; i < all.Count; i++)
            {
                Duck d = all[i];
                if (d != null && (d.CurrentState == Duck.State.Swimming || d.CurrentState == Duck.State.Perched) && (d.transform.position - At).sqrMagnitude < Info.radius * Info.radius)
                {
                    if (!d.IsPuppet) d.PelletScare(At);
                    else if (Duck.SendScare != null) Duck.SendScare(d, At);      // in somebody else's hunt his PC moves the birds
                }
            }
        }
    }

    public enum SmokeColour { Any, Red, Orange, Yellow, Green, Violet }

    // M67, M24 and M18: bought at the dynamite crate, carried in the pouch, thrown with the left hand.
    public static class BoomGrenades
    {
        internal class Kind
        {
            public int Place;                    // in the pouch, see Ammo
            public string Prop, Name, Names, Title, About;
            public string[] Signs;               // {0}: the price
            public int PerBox, Usual;
            public ThrowInfo Info;
            public Color Tint;
            public ConfigEntry<int> Price;
            public Texture2D Picture;
        }

        internal static readonly Kind[] kinds =
        {
            new Kind
            {
                Place = Ammo.Frag, Prop = "m67", Name = "Frag", Names = "frag grenades", Title = "Frag grenades", PerBox = 3, Usual = 60, Tint = new Color(0.42f, 0.50f, 0.28f),
                About = "3 M67 grenades. Four seconds after the throw they go off.", Signs = new string[] { "M67 ${0}", "3 FRAG" },
                Info = new ThrowInfo { speed = 18.5f, fuse = 4f, radius = 7f, power = 1f, bounce = 0.38f, roll = 1.3f, thick = 0.032f }
            },
            new Kind
            {
                Place = Ammo.Stick, Prop = "m24", Name = "Stick", Names = "stick grenades", Title = "Stick grenades", PerBox = 3, Usual = 50, Tint = new Color(0.60f, 0.46f, 0.28f),
                About = "3 M24 grenades. They fly further and float, but the blast is smaller.", Signs = new string[] { "M24 ${0}", "3 STICK" },
                Info = new ThrowInfo { speed = 23f, fuse = 4.5f, radius = 5.5f, power = 0.8f, bounce = 0.25f, roll = 3f, thick = 0.035f, floats = true, lies = true, hold = new float[] { -0.075f, 0.027f, 0.086f } }
            },
            new Kind
            {
                Place = Ammo.Smoke, Prop = "m18", Name = "Smoke", Names = "smoke grenades", Title = "Smoke grenades", PerBox = 3, Usual = 30, Tint = new Color(0.55f, 0.58f, 0.52f),
                About = "3 M18 grenades. Coloured smoke that hurts nobody and drives the birds off the water.", Signs = new string[] { "M18 ${0}", "3 SMOKE" },
                Info = new ThrowInfo { speed = 17.5f, fuse = 1.6f, radius = 16f, power = 0f, smoke = 25f, bounce = 0.28f, roll = 2.2f, thick = 0.032f, floats = true, lies = true }
            }
        };

        static ConfigEntry<bool> wanted, showArc;
        static ConfigEntry<Key> throwKey, kindKey;
        static ConfigEntry<SmokeColour> smokeColour;
        static bool off;
        internal static int chosen;
        internal static BoomHand hand;
        internal static FieldInfo viewField, handShell, handTarget;
        internal static Action<ViewmodelAnimator, Transform, float, float> startHand;

        static T Need<T>(T member, string name) where T : class { return Explosives.Need(member, name); }
        static HarmonyMethod Mine(string name) { return new HarmonyMethod(typeof(BoomGrenades).GetMethod(name)); }

        // no grenades where the rules allow only the double barrel and red shells
        internal static bool On { get { return !off && wanted != null && wanted.Value && Explosives.On && !MapRules.DoubleAndRedOnly && !TrainingDuel.LocalInDuel; } }
        internal static bool Arc { get { return showArc.Value; } }

        internal static void Install(Harmony h, ConfigFile config)
        {
            off = true;
            wanted = config.Bind("Explosives", "Grenades", true, "Grenades to throw, sold at the dynamite crate.");
            throwKey = config.Bind("Explosives", "ThrowKey", Key.F, "Hold to aim, let go to throw a grenade.");
            kindKey = config.Bind("Explosives", "KindKey", Key.H, "Takes another kind of grenade. While aiming: puts the grenade away.");
            showArc = config.Bind("Explosives", "ShowArc", true, "Shows where the grenade will fly while the throw key is held.");
            smokeColour = config.Bind("Explosives", "SmokeColour", SmokeColour.Any, "The colour of smoke grenades. Any: another one each time.");
            string[] names = { "FragPrice", "StickPrice", "SmokePrice" };
            for (int i = 0; i < kinds.Length; i++)
            {
                Kind k = kinds[i];
                k.Price = config.Bind("Explosives", names[i], k.Usual, new ConfigDescription("What " + k.PerBox + " " + k.Names + " cost.", new AcceptableValueRange<int>(1, 1000)));
                k.Info = Settings(k.Prop, k.Info);
            }
            Type gun = typeof(SemiAutoShotgun), view = typeof(ViewmodelAnimator);
            viewField = Need(AccessTools.Field(gun, "viewmodel"), "SemiAutoShotgun.viewmodel");
            handShell = Need(AccessTools.Field(view, "handShell"), "ViewmodelAnimator.handShell");
            handTarget = Need(AccessTools.Field(view, "leftHandTarget"), "ViewmodelAnimator.leftHandTarget");
            startHand = (Action<ViewmodelAnimator, Transform, float, float>)Delegate.CreateDelegate(typeof(Action<ViewmodelAnimator, Transform, float, float>), Need(AccessTools.Method(view, "StartHandMove"), "ViewmodelAnimator.StartHandMove"));
            foreach (string name in new string[] { "TryFire", "TryReload", "TrySwap" }) h.Patch(Need(AccessTools.Method(gun, name), "SemiAutoShotgun." + name), Mine("WhenFree"));
            h.Patch(Need(AccessTools.Method(typeof(HuntHud), "DrawHints"), "HuntHud.DrawHints"), Mine("BeforeHints"));
            h.Patch(Need(AccessTools.Method(typeof(HuntHud), "DrawShellSlots"), "HuntHud.DrawShellSlots"), null, Mine("AfterSlots"));
            h.Patch(Need(AccessTools.Method(typeof(TrainingRange), "KeepArmed"), "TrainingRange.KeepArmed"), null, Mine("AfterArmed"));
            off = false;
        }

        // Numbers in prop.json go over ours, one by one.
        static ThrowInfo Settings(string id, ThrowInfo usual)
        {
            string file = Path.Combine(Path.Combine(PropModel.Root, id), "prop.json");
            if (!File.Exists(file)) return usual;
            try { Json.Over(file, usual); return usual; }
            catch (Exception e) { Plugin.Log.LogError("prop.json of " + id + " left out: " + e.Message); return usual; }
        }

        internal static void Fail(Exception e) { off = true; Plugin.Once("thrown grenades", e); }

        internal static void Begin(SemiAutoShotgun gun, HunterLook look)
        {
            if (off) return;
            hand = gun.gameObject.GetComponent<BoomHand>();
            if (hand == null) hand = gun.gameObject.AddComponent<BoomHand>();
            hand.Begin(gun, look, (ViewmodelAnimator)viewField.GetValue(gun));
        }

        internal static int Owned { get { int n = 0; foreach (Kind k in kinds) n += Ammo.Count(k.Place); return n; } }

        // the kind in use, or the next one there is; null: the pouch is empty
        internal static Kind Current
        {
            get
            {
                for (int i = 0; i < kinds.Length; i++)
                {
                    int k = (chosen + i) % kinds.Length;
                    if (Ammo.Count(kinds[k].Place) > 0) { chosen = k; return kinds[k]; }
                }
                return null;
            }
        }

        internal static bool NextKind()
        {
            for (int i = 1; i < kinds.Length; i++)
            {
                int k = (chosen + i) % kinds.Length;
                if (Ammo.Count(kinds[k].Place) > 0) { chosen = k; return true; }
            }
            return false;
        }

        static UnityEngine.InputSystem.Controls.KeyControl KeyOf(ConfigEntry<Key> key)
        {
            Keyboard k = Keyboard.current;
            return k != null && key.Value != Key.None ? k[key.Value] : null;
        }
        internal static bool ThrowPressed { get { UnityEngine.InputSystem.Controls.KeyControl k = KeyOf(throwKey); return k != null && k.wasPressedThisFrame; } }
        internal static bool ThrowHeld { get { UnityEngine.InputSystem.Controls.KeyControl k = KeyOf(throwKey); return k != null && k.isPressed; } }
        internal static bool KindPressed { get { UnityEngine.InputSystem.Controls.KeyControl k = KeyOf(kindKey); return k != null && k.wasPressedThisFrame; } }

        static Color Coloured()
        {
            int c = smokeColour.Value == SmokeColour.Any ? UnityEngine.Random.Range(1, 6) : (int)smokeColour.Value;
            switch ((SmokeColour)c)
            {
                case SmokeColour.Red: return new Color(0.85f, 0.14f, 0.12f);
                case SmokeColour.Orange: return new Color(0.95f, 0.45f, 0.10f);
                case SmokeColour.Yellow: return new Color(0.93f, 0.80f, 0.16f);
                case SmokeColour.Green: return new Color(0.10f, 0.80f, 0.34f);
                default: return new Color(0.58f, 0.18f, 0.85f);
            }
        }

        static int count;
        internal static void Throw(Kind k, Vector3 at, Vector3 speed)
        {
            Thrown t = Fly(k, at, speed, Coloured());
            t.Id = --count;                      // below zero: never the number of a shot
            Online.Threw(t, k.Place);
        }

        // one that another hunter threw
        internal static void Show(int place, ulong from, int id, Vector3 at, Vector3 speed, Color colour)
        {
            if (BoomWorld.Get().thrown.Count > 40) return;
            foreach (Kind k in kinds)
                if (k.Place == place) { Thrown t = Fly(k, at, speed, colour); t.Shown = true; t.From = from; t.Id = id; }
        }

        static Thrown Fly(Kind k, Vector3 at, Vector3 speed, Color colour)
        {
            Thrown t = new Thrown();
            t.Info = k.Info;
            t.At = at; t.Speed = speed; t.Left = k.Info.fuse; t.Colour = colour;
            t.Body = Model(k, null, 0, true);
            if (t.Body != null) { t.Body.transform.position = at; t.Body.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(speed, Vector3.up) + Vector3.forward * 0.001f); }
            BoomWorld.Get().thrown.Add(t);
            return t;
        }

        internal static void Dud(GameObject body, Vector3 at, Vector3 speed)
        {
            Thrown t = new Thrown();
            t.Body = body; t.At = at; t.Speed = speed; t.Left = 15f;
            BoomWorld.Get().thrown.Add(t);
        }

        // A grenade standing upright along +Y, its middle in the origin. Some models lie along +Z: those are put up.
        internal static GameObject Model(Kind k, Transform on, int layer, bool live)
        {
            GameObject inner = PropModel.Make(k.Prop, null, layer);
            if (inner == null) return null;
            GunModel m = PropModel.Load(k.Prop);
            Bounds all = new Bounds();
            for (int i = 0; i < m.Parts.Count; i++)
            {
                Bounds b = new Bounds();
                b.SetMinMax(m.Parts[i].Low, m.Parts[i].High);
                if (i == 0) all = b; else all.Encapsulate(b);
            }
            GameObject go = new GameObject("Grenade " + k.Prop);
            go.layer = layer;
            go.transform.SetParent(on, false);
            inner.transform.SetParent(go.transform, false);
            if (all.size.z > all.size.y * 1.3f) inner.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            if (live)
                foreach (Transform t in inner.transform)
                    if (t.name.StartsWith("Pin", StringComparison.Ordinal) || t.name.StartsWith("Cap", StringComparison.Ordinal) || on == null && t.name.StartsWith("Lever", StringComparison.Ordinal)) t.gameObject.SetActive(false);
            return go;
        }

        // ---- while the left hand is busy the gun waits

        public static bool WhenFree() { return hand == null || !hand.Busy; }

        // ---- training range: free, like the rest

        public static void AfterArmed()
        {
            if (!On || !TrainingRange.Active) return;
            foreach (Kind k in kinds) { int n = Ammo.Count(k.Place); if (n < 30) Ammo.Add(k.Place, 30 - n); }
        }

        // ---- the screen

        public static void BeforeHints(List<System.ValueTuple<string, Texture2D, string>> ___hints, bool ___hintsBuilt)
        {
            if (!___hintsBuilt || off) return;
            try
            {
                string a = Loc.T("Throw grenade"), b = Loc.T("Other grenade");
                int have = ___hints.FindIndex(delegate(System.ValueTuple<string, Texture2D, string> x) { return x.Item3 == a; });
                bool show = On && Owned > 0;
                if (show == have >= 0) return;
                if (show)
                {
                    ___hints.Insert(Mathf.Max(0, ___hints.Count - 1), new System.ValueTuple<string, Texture2D, string>(throwKey.Value.ToString(), null, a));
                    ___hints.Insert(Mathf.Max(0, ___hints.Count - 1), new System.ValueTuple<string, Texture2D, string>(kindKey.Value.ToString(), null, b));
                }
                else ___hints.RemoveAll(delegate(System.ValueTuple<string, Texture2D, string> x) { return x.Item3 == a || x.Item3 == b; });
            }
            catch (Exception e) { Fail(e); }
        }

        static float shownAt = -10f;
        internal static void Flash() { shownAt = Time.time; }

        // A box like the shells', in the corner across from them.
        public static void AfterSlots(float u)
        {
            if (!On) return;
            try
            {
                Kind k = Current;
                if (k == null) return;
                float size = 96f * u, edge = 40f * u, fresh = Mathf.Clamp01(1.4f - (Time.time - shownAt));
                Rect r = new Rect(edge, Screen.height - edge - size, size, size);
                float cap = HudStyle.KeyCap(r.x, r.y - 44f * u, throwKey.Value.ToString(), 34f);
                HudStyle.Text(new Rect(r.x + cap + 10f * u, r.y - 44f * u, 300f * u, 34f * u), Loc.T(k.Title), 24f, HudStyle.White, TextAnchor.MiddleLeft);
                HudStyle.Box(r, new Color(1f, 1f, 1f, 0.3f + 0.16f * fresh), 4f, 12f);
                HudStyle.Icon(new Rect(r.x + size * 0.13f, r.y + size * 0.06f, size * 0.7f, size * 0.7f), Picture(k), Color.white);
                HudStyle.Text(new Rect(r.x, r.yMax - 36f * u, r.width - 10f * u, 32f * u), HudStyle.Number(Ammo.Count(k.Place)), 28f, Color.Lerp(HudStyle.White, HudStyle.Green, fresh), TextAnchor.MiddleRight);
                // the other kinds, small
                float x = r.xMax + 12f * u;
                foreach (Kind o in kinds)
                {
                    int n = Ammo.Count(o.Place);
                    if (o == k || n == 0) continue;
                    Rect s = new Rect(x, r.yMax - 56f * u, 56f * u, 56f * u);
                    HudStyle.Box(s, new Color(1f, 1f, 1f, 0.18f), 0f, 9f);
                    HudStyle.Icon(new Rect(s.x + 7f * u, s.y + 2f * u, 40f * u, 40f * u), Picture(o), new Color(1f, 1f, 1f, 0.75f));
                    HudStyle.Text(new Rect(s.x, s.yMax - 23f * u, s.width - 5f * u, 21f * u), HudStyle.Number(n), 18f, HudStyle.White, TextAnchor.MiddleRight);
                    x += 64f * u;
                }
                if (x > r.xMax + 20f * u) HudStyle.KeyCap(r.xMax + 12f * u, r.yMax - 56f * u - 36f * u, kindKey.Value.ToString(), 28f);
            }
            catch (Exception e) { Fail(e); }
        }

        // props/<id>/icon.png, or a small drawing
        internal static Texture2D Picture(Kind k)
        {
            if (k.Picture != null) return k.Picture;
            string file = Path.Combine(Path.Combine(PropModel.Root, k.Prop), "icon.png");
            if (File.Exists(file)) k.Picture = GunModel.Icon(file);
            if (k.Picture == null) k.Picture = Draw(k);
            return k.Picture;
        }

        static Texture2D Draw(Kind k)
        {
            const int n = 96;
            Color32[] c = new Color32[n * n];
            Color dark = k.Tint * 0.55f, steel = new Color(0.72f, 0.72f, 0.70f);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                    Color to = new Color(0f, 0f, 0f, 0f);
                    if (k.Place == Ammo.Frag)
                    {
                        to = Over(to, p, new Vector2(46f, 36f), new Vector2(27f, 28f), 27f, k.Tint, dark);
                        to = Over(to, p, new Vector2(46f, 70f), new Vector2(8f, 9f), 2f, steel, steel * 0.6f);
                        to = Over(to, p, new Vector2(64f, 64f), new Vector2(3.5f, 18f), 3f, steel, steel * 0.6f);
                    }
                    else if (k.Place == Ammo.Stick)
                    {
                        to = Over(to, p, new Vector2(48f, 32f), new Vector2(5f, 28f), 4f, k.Tint, dark);
                        to = Over(to, p, new Vector2(48f, 74f), new Vector2(14f, 17f), 3f, new Color(0.42f, 0.46f, 0.40f), new Color(0.24f, 0.27f, 0.23f));
                    }
                    else
                    {
                        to = Over(to, p, new Vector2(46f, 38f), new Vector2(18f, 32f), 4f, k.Tint, dark);
                        to = Over(to, p, new Vector2(46f, 52f), new Vector2(18f, 5f), 0f, new Color(0.62f, 0.25f, 0.78f), new Color(0.40f, 0.15f, 0.52f));
                        to = Over(to, p, new Vector2(46f, 76f), new Vector2(7f, 7f), 2f, steel, steel * 0.6f);
                        to = Over(to, p, new Vector2(66f, 66f), new Vector2(3.5f, 17f), 3f, steel, steel * 0.6f);
                    }
                    c[y * n + x] = to;
                }
            Texture2D t = new Texture2D(n, n, TextureFormat.RGBA32, true);
            t.name = "HuntGuns " + k.Prop;
            t.SetPixels32(c);
            t.Apply(true, true);
            t.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return t;
        }

        // a rounded box with a dark rim, light from the left
        static Color Over(Color under, Vector2 p, Vector2 middle, Vector2 half, float round, Color fill, Color rim)
        {
            Vector2 d = new Vector2(Mathf.Abs(p.x - middle.x), Mathf.Abs(p.y - middle.y)) - half + Vector2.one * round;
            float far = new Vector2(Mathf.Max(d.x, 0f), Mathf.Max(d.y, 0f)).magnitude + Mathf.Min(Mathf.Max(d.x, d.y), 0f) - round;
            float inside = Mathf.Clamp01(0.5f - far);
            if (inside <= 0f) return under;
            Color c = Color.Lerp(fill, rim, Mathf.Clamp01((far + 3.5f) * 0.6f));
            c = Color.Lerp(c, Color.white, 0.22f * Mathf.Clamp01((middle.x - p.x) / half.x));
            c.a = 1f;
            Color mix = Color.Lerp(under, c, inside);
            mix.a = under.a + (1f - under.a) * inside;
            if (under.a < 0.01f) { mix = c; mix.a = inside; }
            return mix;
        }
    }

    // The left hand: down to the pouch, up with a grenade, back over the shoulder and away. It uses the game's own way of leading the left
    // hand from place to place, so the gun stays where it is in the right one.
    public class BoomHand : MonoBehaviour
    {
        enum Phase { Free, Down, Up, Aim, Back, Swing, Home }

        SemiAutoShotgun gun;
        HunterLook look;
        ViewmodelAnimator view;
        Transform ready, back, away;
        GameObject held;
        GunRig rig;
        BoomGrenades.Kind kind;
        Phase phase;
        float until, pressedAt, told = -10f;
        bool shown;
        readonly Vector3[] dots = new Vector3[64];

        internal bool Busy { get { return phase != Phase.Free; } }

        internal void Begin(SemiAutoShotgun g, HunterLook l, ViewmodelAnimator v)
        {
            gun = g; look = l; view = v;
            if (ready != null || v == null) return;
            // +X right, +Y up, +Z ahead of the eye; then along the fingers, then out of the palm
            ready = Place("Grenade Ready", new Vector3(-0.19f, -0.15f, 0.36f), new Vector3(0.22f, 0.34f, 0.91f), new Vector3(0.95f, -0.05f, -0.21f));
            back = Place("Grenade Back", new Vector3(-0.28f, 0.02f, 0.16f), new Vector3(-0.05f, 0.90f, -0.42f), new Vector3(0.45f, 0.40f, 0.80f));
            away = Place("Grenade Away", new Vector3(-0.05f, 0.01f, 0.56f), new Vector3(0.10f, 0.35f, 0.93f), new Vector3(0.20f, -0.92f, 0.34f));
        }

        Transform Place(string name, Vector3 at, Vector3 fingers, Vector3 palm)
        {
            Transform t = new GameObject(name).transform;
            t.SetParent(view.transform, false);
            t.localPosition = at;
            t.localRotation = Quaternion.LookRotation(fingers, palm);
            return t;
        }

        void OnDisable() { if (Busy) Stop(); }

        void Stop()
        {
            if (held != null) Destroy(held);
            held = null;
            Hide();
            if (phase != Phase.Free && look != null && gun != null && !gun.IsReloading) look.AimBlocked = false;
            phase = Phase.Free;
        }

        void Update()
        {
            try { Run(); }
            catch (Exception e) { Stop(); BoomGrenades.Fail(e); enabled = false; }
        }

        bool CanAct
        {
            get
            {
                return BoomGrenades.On && gun != null && gun.enabled && look != null && view != null && look.InputActive && look.LockFrame != Time.frameCount && !GunShop.IsOpen && !EaglePieces.Carrying
                    && (HunterHealth.Player == null || !HunterHealth.Player.IsDead);
            }
        }

        void Run()
        {
            if (phase == Phase.Free)
            {
                if (!CanAct) return;
                if (BoomGrenades.KindPressed && BoomGrenades.Owned > 0)
                {
                    BoomGrenades.Flash();
                    if (BoomGrenades.NextKind() && HuntAudio.Instance != null) HuntAudio.Instance.PlayAt(HuntAudio.Instance.ShellInsert, view.transform.position, 0.12f, 1.2f, 3f);
                }
                if (!BoomGrenades.ThrowPressed) return;
                kind = BoomGrenades.Current;
                if (kind == null)
                {
                    if (Time.time - told < 2f || !BoomCrate.Here) return;
                    told = Time.time;
                    HuntHud.Notice(Loc.T("No grenades - buy some at the dynamite crate"));
                    if (HuntAudio.Instance != null) HuntAudio.Instance.Deny();
                    return;
                }
                if (gun.IsReloading || view.IsLowered) return;
                rig = view.Rig;
                pressedAt = Time.time;
                look.AimBlocked = true;
                Go(Phase.Down, (Transform)pouch.GetValue(view), 0.20f, 0.03f);
                return;
            }

            // another gun, a fall, the end of the game: the grenade goes back
            if (view.Rig != rig || gun.IsReloading || !gun.enabled || HunterHealth.Player != null && HunterHealth.Player.IsDead || !BoomGrenades.On)
            {
                bool home = view.Rig == rig && !gun.IsReloading;
                Stop();
                if (home) BoomGrenades.startHand(view, rig.foreEndGrip, 0.2f, 0f);       // else the empty hand would stay where it was
                return;
            }
            look.AimBlocked = true;
            bool over = Time.time >= until;
            switch (phase)
            {
                case Phase.Down:
                    if (!over) return;
                    Take();
                    Go(Phase.Up, ready, 0.24f, 0.03f);
                    return;
                case Phase.Up:
                    if (over) phase = Phase.Aim;
                    return;
                case Phase.Aim:
                    if (BoomGrenades.KindPressed || !look.InputActive)
                    {
                        if (held != null) Destroy(held);
                        held = null;
                        Hide();
                        Go(Phase.Home, rig.foreEndGrip, 0.28f, 0.03f);
                        return;
                    }
                    if (BoomGrenades.ThrowHeld) return;
                    Hide();
                    Go(Phase.Back, back, 0.13f, 0f);
                    return;
                case Phase.Back:
                    if (over) Go(Phase.Swing, away, 0.12f, 0f);
                    return;
                case Phase.Swing:
                    if (!over) return;
                    Release();
                    Go(Phase.Home, rig.foreEndGrip, 0.30f, 0.02f);
                    return;
                default:
                    if (over) Stop();
                    return;
            }
        }

        static readonly FieldInfo pouch = AccessTools.Field(typeof(ViewmodelAnimator), "shellPouch");

        void Go(Phase next, Transform to, float seconds, float bend)
        {
            phase = next;
            until = Time.time + seconds;
            BoomGrenades.startHand(view, to, seconds, bend);
        }

        void Take()
        {
            GameObject shell = BoomGrenades.handShell.GetValue(view) as GameObject;
            Transform on = shell != null ? shell.transform.parent : (Transform)BoomGrenades.handTarget.GetValue(view);
            held = BoomGrenades.Model(kind, on, shell != null ? shell.layer : view.gameObject.layer, true);
            if (held != null)
            {
                // the top of the grenade to the side of the thumb
                held.transform.localPosition = PackGun.V(kind.Info.hold, new Vector3(-0.004f, 0.040f, 0.088f));
                held.transform.localRotation = Quaternion.Euler(PackGun.V(kind.Info.holdTurn, new Vector3(0f, 0f, 90f)));
            }
            if (HuntAudio.Instance != null) HuntAudio.Instance.PlayAt(HuntAudio.Instance.ShellInsert, view.transform.position, 0.20f, 1.5f, 3f);
        }

        // Where it leaves and how fast. Slightly upwards, as everyone throws.
        void Aim(out Vector3 from, out Vector3 speed)
        {
            Transform eye = look.WorldCamera.transform;
            from = eye.position + eye.forward * 0.55f - eye.right * 0.10f + eye.up * 0.03f;
            if (Physics.Linecast(eye.position, from, Explosives.Ground & ~(1 << 4), QueryTriggerInteraction.Ignore)) from = eye.position;
            speed = (eye.forward + Vector3.up * 0.16f).normalized * kind.Info.speed;
        }

        void Release()
        {
            if (held != null) Destroy(held);
            held = null;
            if (Ammo.Count(kind.Place) <= 0) return;
            Ammo.Add(kind.Place, -1);
            Vector3 from, speed;
            Aim(out from, out speed);
            BoomGrenades.Throw(kind, from, speed);
            BoomGrenades.Flash();
            look.Jolt(0.25f);
        }

        // after the camera has turned
        void LateUpdate()
        {
            if (phase != Phase.Up && phase != Phase.Aim || Time.time - pressedAt < 0.3f || !BoomGrenades.Arc) return;
            try { Show(); }
            catch (Exception e) { Plugin.Once("the grenade's path", e); }
        }

        void Show()
        {
            Vector3 at, speed;
            Aim(out at, out speed);
            const float t = 0.05f;
            int n = 0;
            dots[n++] = at;
            while (n < dots.Length)
            {
                speed.y -= 9.81f * t;
                Vector3 to = at + speed * t;
                RaycastHit hit;
                bool end = Physics.Linecast(at, to, out hit, Explosives.Ground, QueryTriggerInteraction.Ignore);
                at = end ? hit.point : to;
                dots[n++] = at;
                if (end) break;
            }
            BoomWorld.Get().Path(dots, n, look.WorldCamera.transform.position);
            shown = true;
        }

        void Hide() { if (shown) BoomWorld.Get().NoPath(); shown = false; }
    }
}
