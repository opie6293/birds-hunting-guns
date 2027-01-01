using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // props/ufo/prop.json, all optional
    public class UfoLook
    {
        public float size;                  // metres across in the game; the model is scaled to it
        public float spin = 35f;            // degrees a second
        public float[] glow;                // colour of its light, 0 to 1
    }

    // The flying saucer: a rare visitor of the two lakes. It hovers, darts about, and its beam takes birds you shot down or lifts you or your dog.
    // It borrows the eagle's place in the game for being hit, and comes only while the eagle and the other big events are far off.
    public class Ufo : MonoBehaviour
    {
        enum Phase { Signs, Coming, Hover, Dart, Aim, Beam, Reel, Leaving, Falling, Gone }

        // ---- numbers
        static readonly Vector2 FirstVisit = new Vector2(900f, 2100f), Between = new Vector2(1800f, 3000f);      // seconds of hunting on a map
        const float Stays = 105f, NeedsQuiet = 160f, KeepEagleAway = 45f;
        const float PerJoule = 0.028f, BotShare = 0.17f;                // as for the eagle
        const float BlastJoules = 4000f;                                // what an explosion of power 1 does to the eagle
        const float BaseHealth = 520f, MoreHealth = 110f, LevelEvery = 1200f;
        const int BasePay = 600, MorePay = 100;
        const float MostPerShot = 0.28f;                                // of its health: no gun brings it down in less than four hits
        const float BreaksBeam = 60f;                                   // damage while it beams that makes it let go: two rifle rounds or a good load of shot
        const float BeamWide = 2.8f, HangsAt = 12f, LiftTo = 4.5f;

        internal static Ufo Current;
        static EagleBoss map;                                           // the eagle of this map: there is one on each lake
        static float wait;
        static bool noModel, aimedAtUs;
        static FieldInfo eagleClock, eagleNext, crashClip, burstClip, whooshClips, sparks, dogOwner;
        static Action<Vector3, float, float> explode;
        static DamageNumbers numbers;
        static readonly BossBar bar = new BossBar();
        static Texture2D icon;
        static bool pictured;
        static float cameAt = -1000f, downAt = -1000f, leftAt = -1000f;
        static int paid, blasts;

        Phase phase;
        float since, age, nextBeam, hoverFor, ringSince, beamHurt;
        int level;
        float health, maxHealth;
        bool angry, caught, forPlayer, locked;
        HuntingDog dog;                                                 // the one it aims at
        LiftedDog lifted;
        Transform ship, turning;
        Vector3 at, speed, goal, spot, tossFrom;
        float across = 7f, tall = 2f, spin;
        Color glow = new Color(0.45f, 1f, 0.6f);
        UfoLook looks;
        Light lamp, under;
        AudioSource hum;
        Transform cone, ring;
        HunterMovement legs;
        HunterLook look;
        sealed class Held { public Duck Bird; public Transform Hook; public Vector3 From; }
        readonly List<Held> held = new List<Held>();
        readonly List<Duck> prey = new List<Duck>();
        sealed class Blow { public HunterProfile Shooter; public int Shot; public float Damage, Total, Since; public Vector3 Point; }
        readonly List<Blow> blows = new List<Blow>();

        public static void Install(Harmony h)
        {
            Type e = typeof(EagleBoss);
            eagleClock = Critters.Need(AccessTools.DeclaredField(e, "clock"), "EagleBoss.clock");
            eagleNext = Critters.Need(AccessTools.DeclaredField(e, "nextVisit"), "EagleBoss.nextVisit");
            crashClip = Critters.Need(AccessTools.DeclaredField(e, "crash"), "EagleBoss.crash");
            burstClip = Critters.Need(AccessTools.DeclaredField(e, "burst"), "EagleBoss.burst");
            whooshClips = Critters.Need(AccessTools.DeclaredField(e, "whooshes"), "EagleBoss.whooshes");
            dogOwner = Critters.Need(AccessTools.DeclaredField(typeof(HuntingDog), "owner"), "HuntingDog.owner");
            sparks = Critters.Need(AccessTools.DeclaredField(typeof(HuntEffects), "goldSparks"), "HuntEffects.goldSparks");
            // without it there is only the light and the noise
            MethodInfo blast = typeof(Explosives).GetMethod("Blast", new Type[] { typeof(Vector3), typeof(float), typeof(float) });
            explode = blast == null ? null : (Action<Vector3, float, float>)Delegate.CreateDelegate(typeof(Action<Vector3, float, float>), blast, false);
            MethodInfo hit = Critters.Need(AccessTools.DeclaredMethod(e, "TryHit"), "EagleBoss.TryHit");
            MethodInfo hurt = Critters.Need(AccessTools.DeclaredMethod(e, "RegisterPelletHit"), "EagleBoss.RegisterPelletHit");
            MethodInfo top = Critters.Need(AccessTools.DeclaredMethod(typeof(EagleHud), "DrawTop"), "EagleHud.DrawTop");
            h.Patch(hit, null, new HarmonyMethod(typeof(Ufo), "AfterTryHit"));
            h.Patch(hurt, new HarmonyMethod(typeof(Ufo), "BeforePelletHit"));
            h.Patch(top, null, new HarmonyMethod(typeof(Ufo), "AfterDrawTop"));
        }

        // ---- when it comes

        internal static void Schedule(float dt)
        {
            if (numbers != null) numbers.Move();
            EagleBoss eagle = EagleBoss.Instance;
            if (eagle == null || noModel) return;
            if (!ReferenceEquals(eagle, map))
            {
                map = eagle;
                numbers = new DamageNumbers("Saucer damage", 8f, 110f);
                wait = UnityEngine.Random.Range(FirstVisit.x, FirstVisit.y);
                cameAt = downAt = leftAt = -1000f;
            }
            if (Current != null) return;
            wait -= dt;
            if (wait > 0f) return;
            if (!Quiet(eagle)) { wait = 4f; return; }
            Begin();
        }

        // nobody else's big moment now, nor before it would be gone again
        static bool Quiet(EagleBoss eagle)
        {
            if (!Free(eagle) || EagleComesIn(eagle) < NeedsQuiet) return false;
            MarshEvents m = MarshEvents.Instance;
            return m == null || m.BehindLeft > NeedsQuiet && m.RushLeft > NeedsQuiet;
        }

        static float EagleComesIn(EagleBoss eagle) { return (float)eagleNext.GetValue(eagle) - (float)eagleClock.GetValue(eagle); }

        static bool Free(EagleBoss eagle)
        {
            HunterHealth me = HunterHealth.Player;
            if (eagle == null || eagle.Out || me == null || me.IsDead || NetSession.IsMultiplayer || TrainingRange.Active || LoadingScreen.Showing) return false;
            MarshEvents m = MarshEvents.Instance;
            if (m != null && (m.FromBehind || m.ShellRush)) return false;
            if (ScaryMeteor.Instance != null && ScaryMeteor.Instance.Falling) return false;
            return !GunShop.IsOpen && !SellShow.Active && BirdVacuum.PendingLocal == 0;
        }

        // for testing: now, unless the eagle or an event is there
        internal static bool Summon()
        {
            if (Current != null || noModel || map == null || !Free(map)) return false;
            return Begin();
        }

        static bool Begin()
        {
            GameObject o = new GameObject("HuntGuns Saucer");
            Ufo u = o.AddComponent<Ufo>();
            bool ready = false;
            try { ready = u.SetUp(); }
            catch (Exception e) { Plugin.Once("the flying saucer", e); noModel = true; }
            if (!ready) { Destroy(o); wait = 5f; return false; }
            Current = u;
            cameAt = Time.time; downAt = leftAt = -1000f;
            wait = UnityEngine.Random.Range(Between.x, Between.y);
            u.Enter(Phase.Signs);
            return true;
        }

        bool SetUp()
        {
            GunModel model = PropModel.Load("ufo");
            if (model == null) { noModel = true; return false; }
            looks = Critters.Settings<UfoLook>("ufo");
            if (looks.size > 0f) across = looks.size;
            if (looks.glow != null && looks.glow.Length >= 3) glow = new Color(looks.glow[0], looks.glow[1], looks.glow[2]);
            spin = looks.spin;
            if (!pictured) { pictured = true; icon = Critters.Picture("ufo", delegate { return Portrait(model); }); }

            ship = new GameObject("Ship").transform;
            ship.SetParent(transform, false);
            GameObject body = PropModel.Make("ufo", ship, 0);
            if (body == null) return false;                             // no gun material yet: next time
            Vector3 low = Vector3.one * float.MaxValue, high = Vector3.one * float.MinValue;
            foreach (GunPart p in model.Parts) { low = Vector3.Min(low, p.Low); high = Vector3.Max(high, p.High); }
            float scale = across / Mathf.Max(high.x - low.x, high.z - low.z, 0.01f);
            turning = body.transform;
            turning.localScale = Vector3.one * scale;
            Transform middle = new GameObject("Middle").transform;      // turns about its own middle, wherever the model has it
            middle.SetParent(ship, false);
            turning.SetParent(middle, false);
            turning.localPosition = -(low + high) * 0.5f * scale;
            turning = middle;
            tall = Mathf.Max((high.y - low.y) * scale, 1f);

            lamp = new GameObject("Glow").AddComponent<Light>();
            lamp.transform.SetParent(ship, false);
            lamp.transform.localPosition = Vector3.down * (tall * 0.5f + 0.6f);
            lamp.type = LightType.Point; lamp.color = glow; lamp.range = 16f; lamp.intensity = 14f; lamp.shadows = LightShadows.None;
            under = new GameObject("Beam light").AddComponent<Light>();
            under.transform.SetParent(ship, false);
            under.type = LightType.Spot; under.color = glow; under.range = 30f; under.spotAngle = 32f; under.intensity = 0f; under.shadows = LightShadows.None;
            under.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

            hum = ship.gameObject.AddComponent<AudioSource>();
            hum.clip = Critters.Clip("ufo_hum");
            hum.loop = true; hum.spatialBlend = 1f; hum.minDistance = 14f; hum.maxDistance = 320f; hum.dopplerLevel = 0.4f; hum.volume = 0f; hum.playOnAwake = false;
            if (hum.clip != null) hum.Play();
            Lights();

            HunterHealth me = HunterHealth.Player;
            legs = me.GetComponentInParent<HunterMovement>();
            if (legs == null) legs = UnityEngine.Object.FindFirstObjectByType<HunterMovement>();
            look = UnityEngine.Object.FindFirstObjectByType<HunterLook>();

            float played = GameSession.Instance != null ? GameSession.Instance.PlaySeconds : 0f;
            level = Mathf.Clamp(1 + Mathf.FloorToInt(played / LevelEvery), 1, 10);
            maxHealth = health = BaseHealth + MoreHealth * (level - 1);
            goal = Somewhere();
            Vector3 away = goal - MyPlace; away.y = 0f;
            at = goal + away.normalized * 150f + Vector3.up * 150f;
            Place(0f);
            bar.Began();
            return true;
        }

        static Texture2D Portrait(GunModel model)
        {
            List<Vector3> v = new List<Vector3>(); List<Vector2> uv = new List<Vector2>();
            List<int[]> tris = new List<int[]>(); List<string> names = new List<string>();
            foreach (GunPart p in model.Parts)
            {
                if (p.pos == null) return null;
                int first = v.Count;
                foreach (Vector3 q in p.pos) v.Add(q + p.Pivot);
                uv.AddRange(p.uv);
                for (int m = 0; m < p.tris.Length; m++)
                {
                    int[] t = new int[p.tris[m].Length];
                    for (int i = 0; i < t.Length; i++) t[i] = p.tris[m][i] + first;
                    tris.Add(t); names.Add(model.MaterialName(p.MaterialIds[m]));
                }
            }
            return CritterPicture.Draw(v.ToArray(), uv.ToArray(), tris.ToArray(), names.ToArray(), Path.Combine(PropModel.Root, "ufo"), new Color(0.7f, 0.74f, 0.78f), Quaternion.Euler(0f, 0f, -16f));
        }

        // ---- the beam and the ring on the ground, from the game's own glowing material

        static Mesh coneMesh, ringMesh;
        static Material beamLooks;

        void Lights()
        {
            if (beamLooks == null)
            {
                ParticleSystem from = HuntEffects.Instance != null ? sparks.GetValue(HuntEffects.Instance) as ParticleSystem : null;
                ParticleSystemRenderer r = from != null ? from.GetComponent<ParticleSystemRenderer>() : null;
                if (r == null || r.sharedMaterial == null) return;      // then there is only the light
                beamLooks = new Material(r.sharedMaterial);
                beamLooks.name = "HuntGuns beam";
                beamLooks.SetTexture("_BaseMap", Texture2D.whiteTexture);
                beamLooks.hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            beamLooks.SetColor("_BaseColor", glow * 1.3f);
            if (coneMesh == null) coneMesh = Band("HuntGuns beam", 0.35f, 1f, 1f, 0f, 0.34f, 0.1f);
            if (ringMesh == null) ringMesh = Band("HuntGuns ring", 0.84f, 0f, 1f, 0f, 0.25f, 0.85f);
            cone = Shown("Beam", coneMesh);
            ring = Shown("Ring", ringMesh);
        }

        Transform Shown(string name, Mesh mesh)
        {
            GameObject o = new GameObject(name);
            o.transform.SetParent(transform, false);
            o.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = o.AddComponent<MeshRenderer>();
            r.sharedMaterial = beamLooks;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            o.SetActive(false);
            return o.transform;
        }

        // a round strip from one circle to another, each with its own height and strength
        static Mesh Band(string name, float r0, float y0, float r1, float y1, float a0, float a1)
        {
            const int n = 28;
            Vector3[] v = new Vector3[2 * (n + 1)]; Color[] c = new Color[v.Length]; Vector2[] uv = new Vector2[v.Length]; int[] t = new int[6 * n];
            for (int i = 0; i <= n; i++)
            {
                float a = i * 2f * Mathf.PI / n;
                v[2 * i] = new Vector3(Mathf.Cos(a) * r0, y0, Mathf.Sin(a) * r0); c[2 * i] = new Color(1f, 1f, 1f, a0);
                v[2 * i + 1] = new Vector3(Mathf.Cos(a) * r1, y1, Mathf.Sin(a) * r1); c[2 * i + 1] = new Color(1f, 1f, 1f, a1);
                uv[2 * i] = uv[2 * i + 1] = new Vector2(0.5f, 0.5f);
                if (i == n) break;
                int k = 6 * i, b = 2 * i;
                t[k] = b; t[k + 1] = b + 1; t[k + 2] = b + 2; t[k + 3] = b + 1; t[k + 4] = b + 3; t[k + 5] = b + 2;
            }
            Mesh m = new Mesh();
            m.name = name; m.vertices = v; m.colors = c; m.uv = uv; m.triangles = t;
            m.RecalculateNormals(); m.RecalculateBounds();
            m.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return m;
        }

        // ---- where things are

        static Vector3 MyPlace { get { HunterHealth me = HunterHealth.Player; return me != null ? me.transform.position : Vector3.zero; } }

        // ground or water, whichever is higher
        internal static float Floor(Vector3 p)
        {
            Terrain t = Terrain.activeTerrain;
            float y = t != null ? t.SampleHeight(p) + t.GetPosition().y : 0f;
            Pond w = Pond.Instance;
            return w != null && w.Contains(p, 0f) ? Mathf.Max(y, w.WaterLevel) : y;
        }

        static bool OnWater(Vector3 p) { Pond w = Pond.Instance; return w != null && w.Contains(p, 0f) && w.Depth(p) > 0.3f; }

        // a place in the air over the water before the hunter, near enough to shoot at
        Vector3 Somewhere()
        {
            Vector3 me = MyPlace, to = (Pond.Instance != null ? Pond.Instance.Center : me + Vector3.forward) - me;
            to.y = 0f;
            if (to.sqrMagnitude < 1f) to = Vector3.forward;
            Vector3 best = at;
            for (int i = 0; i < 12; i++)
            {
                best = me + Quaternion.Euler(0f, UnityEngine.Random.Range(-60f, 60f), 0f) * to.normalized * UnityEngine.Random.Range(22f, 42f);
                best.y = Mathf.Max(Floor(best), me.y) + UnityEngine.Random.Range(11f, 19f);
                if ((best - at).sqrMagnitude > 144f) break;
            }
            return best;
        }

        bool Hittable { get { return phase != Phase.Signs && phase != Phase.Falling && phase != Phase.Gone; } }
        bool Beaming { get { return phase == Phase.Beam; } }
        static float FlatTo(Vector3 a, Vector3 b) { a.y = b.y; return Vector3.Distance(a, b); }

        // ---- every frame

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || Current != this) return;
            try { Live(dt); }
            catch (Exception e) { Plugin.Once("flying saucer", e); Dismiss(); }
        }

        void Live(float dt)
        {
            age += dt; since += dt;
            if (map != null && phase != Phase.Gone && EagleComesIn(map) < KeepEagleAway) eagleNext.SetValue(map, (float)eagleClock.GetValue(map) + KeepEagleAway + 15f);
            Blows();
            if (phase < Phase.Leaving && phase != Phase.Signs && !StillAlone()) Enter(Phase.Leaving);
            switch (phase)
            {
                case Phase.Signs:
                    at = Vector3.MoveTowards(at, goal + (at - goal).normalized * 90f, 9f * dt);
                    if (since > 7f) { Whoosh(0.8f); Enter(Phase.Coming); }
                    break;
                case Phase.Coming:
                    Fly(0.75f, 75f, dt);
                    if (since > 1f && Vector3.Distance(at, goal) < 2f || since > 6f) Enter(Phase.Hover);
                    break;
                case Phase.Hover:
                    Fly(0.9f, 7f, dt);
                    if (since < hoverFor) break;
                    if (age > Stays) Enter(Phase.Leaving);
                    else if (Time.time > nextBeam && PickTarget()) Enter(Phase.Aim);
                    else Enter(Phase.Dart);
                    break;
                case Phase.Dart:
                    Fly(angry ? 0.24f : 0.3f, angry ? 46f : 36f, dt);
                    if (Vector3.Distance(at, goal) < 1.5f || since > 2f) Enter(Phase.Hover);
                    break;
                case Phase.Aim: Aim(dt); break;
                case Phase.Beam: Pull(dt); break;
                case Phase.Reel:
                    Fly(0.35f, 30f, dt);
                    if (since > 1.3f) Enter(Phase.Hover);
                    break;
                case Phase.Leaving:
                    speed += (Vector3.up * 26f + Away * 18f) * dt;
                    at += speed * dt;
                    if (since > 3.5f) { leftAt = Time.time; Dismiss(); return; }
                    break;
                case Phase.Falling: Fall(dt); break;
                case Phase.Gone:
                    if (since > 3f) Dismiss();
                    return;
            }
            Place(dt);
        }

        Vector3 Away { get { Vector3 v = at - MyPlace; v.y = 0f; return v.sqrMagnitude > 0.01f ? v.normalized : Vector3.forward; } }

        // something the game started in the meantime goes first
        static bool StillAlone()
        {
            if (map == null || map.Out || NetSession.IsMultiplayer) return false;
            MarshEvents m = MarshEvents.Instance;
            return m == null || !m.FromBehind && !m.ShellRush;
        }

        void Enter(Phase next)
        {
            if (phase == Phase.Beam && next != Phase.Beam) LetGo(next == Phase.Hover);
            phase = next; since = 0f;
            bool lit = next == Phase.Aim || next == Phase.Beam;
            if (ring != null) ring.gameObject.SetActive(false);
            if (cone != null) cone.gameObject.SetActive(next == Phase.Beam);
            under.intensity = next == Phase.Beam ? 260f : 0f;
            if (!lit) locked = false;
            switch (next)
            {
                case Phase.Hover: hoverFor = UnityEngine.Random.Range(2.4f, 4.2f) * (angry ? 0.65f : 1f); break;
                case Phase.Dart: goal = Somewhere(); Whoosh(0.55f); break;
                case Phase.Aim: ringSince = 0f; break;
                case Phase.Beam: Grab(); break;
                case Phase.Reel: goal = at + Away * 7f + Vector3.up * 5f; break;
                case Phase.Leaving: Whoosh(0.9f); break;
                case Phase.Falling: speed = new Vector3(speed.x, 2f, speed.z) + Away * 3f; break;
            }
            Critters.Trace("saucer: " + next + ", health " + health.ToString("0") + "/" + maxHealth.ToString("0"));
        }

        void Fly(float ease, float fastest, float dt) { at = Vector3.SmoothDamp(at, goal, ref speed, ease, fastest, dt); }

        void Place(float dt)
        {
            float bob = phase == Phase.Hover || phase == Phase.Aim || phase == Phase.Beam ? Mathf.Sin(age * 2.3f) * 0.3f : 0f;
            ship.position = at + Vector3.up * bob;
            if (phase != Phase.Falling)
            {
                Vector3 lean = Vector3.ClampMagnitude(new Vector3(speed.x, 0f, speed.z), 24f) * 1.15f;
                Quaternion to = Quaternion.Euler(lean.z, 0f, -lean.x);
                if (phase == Phase.Reel) to *= Quaternion.Euler(Mathf.Sin(since * 19f) * 14f, 0f, Mathf.Cos(since * 16f) * 14f);
                ship.rotation = Quaternion.Slerp(ship.rotation, to, 1f - Mathf.Exp(-7f * dt));
            }
            turning.Rotate(0f, spin * (phase == Phase.Dart || Beaming ? 4f : angry ? 2f : 1f) * dt, 0f, Space.Self);
            lamp.intensity = (Beaming ? 26f : 14f) * (angry ? 0.7f + 0.3f * Mathf.Sin(age * 24f) : 0.9f + 0.1f * Mathf.Sin(age * 5f));
            hum.volume = Mathf.MoveTowards(hum.volume, phase == Phase.Gone ? 0f : Beaming ? 0.85f : 0.55f, dt * 1.5f);
            hum.pitch = Mathf.MoveTowards(hum.pitch, phase == Phase.Falling ? 0.45f : Beaming ? 1.5f : phase == Phase.Aim ? 1.25f : 1f + Mathf.Min(0.3f, speed.magnitude * 0.008f), dt * 1.2f);
        }

        // ---- the beam

        bool PickTarget()
        {
            prey.Clear();
            dog = null;
            Vector3 me = MyPlace;
            Duck first = null; int n = 0;
            foreach (Duck d in Duck.Active)
                if (Lies(d) && FlatTo(d.transform.position, me) < 50f && UnityEngine.Random.Range(0, ++n) == 0) first = d;
            bool player = CanLift();
            HuntingDog hound = null;
            // the other hunters' dogs are in this list too
            HunterProfile mine = HuntEconomy.Instance != null ? HuntEconomy.Instance.Player : null;
            foreach (HuntingDog d in HuntingDog.All)
                if (mine != null && d != null && ReferenceEquals(dogOwner.GetValue(d), mine) && CanLift(d) && FlatTo(d.transform.position, me) < 45f) hound = d;
            if (first != null && (!player && hound == null || UnityEngine.Random.value < 0.6f))
            {
                forPlayer = false;
                prey.Add(first);
                foreach (Duck d in Duck.Active)
                    if (prey.Count < 3 && d != first && Lies(d) && FlatTo(d.transform.position, first.transform.position) < BeamWide) prey.Add(d);
                spot = first.transform.position;
                return true;
            }
            if (hound != null && (!player || UnityEngine.Random.value < 0.4f))
            {
                forPlayer = false;
                dog = hound;
                spot = Vector3.Lerp(at, hound.transform.position, 0.7f);
                return true;
            }
            if (!player) return false;
            forPlayer = true;
            spot = Vector3.Lerp(at, me, 0.7f);
            return true;
        }

        static bool Lies(Duck d) { return d != null && d.isActiveAndEnabled && d.CurrentState == Duck.State.Dead && !d.IsCarried && !d.IsPuppet && d.IsAtRest && !DuckSpeciesInfo.IsWorthless(d.Species); }

        // Only a hunter who stands outside with his hands free: nobody is pulled through a roof, off a seat or out of a menu.
        bool CanLift()
        {
            HunterHealth me = HunterHealth.Player;
            if (me == null || me.IsDead || legs == null || look == null || !look.InputActive || look.MenuOpen || HunterMovement.Rooted || legs.Seat != null || GunShop.IsOpen || SellShow.Active) return false;
            return OpenSky(me.transform.position);
        }

        static bool CanLift(HuntingDog d) { return d != null && d.isActiveAndEnabled && d.Ready && d.GetComponent<LiftedDog>() == null && OpenSky(d.transform.position); }

        // not through water, birds on the ground or people
        static bool OpenSky(Vector3 from) { return !Physics.Raycast(from + Vector3.up * 2f, Vector3.up, LiftTo + 3f, ~(1 << 2 | 1 << 4 | 1 << 8 | 1 << 9), QueryTriggerInteraction.Ignore); }

        void Aim(float dt)
        {
            if (forPlayer && !locked)
            {
                // slower than a hunter who walks away, once it is near: who keeps walking gets out of it
                if (!CanLift()) { Enter(Phase.Hover); return; }
                Vector3 me = MyPlace;
                spot = Vector3.MoveTowards(spot, me, (FlatTo(spot, me) > 7f ? 16f : 1.8f) * dt);
            }
            else if (!ReferenceEquals(dog, null))
            {
                if (!CanLift(dog)) { dog = null; Enter(Phase.Hover); return; }
                if (!locked) spot = Vector3.MoveTowards(spot, dog.transform.position, 14f * dt);
            }
            else if (!forPlayer && (prey.Count == 0 || !Lies(prey[0]))) { nextBeam = Time.time + 3f; Enter(Phase.Hover); return; }
            else if (!forPlayer) spot = prey[0].transform.position;     // it may drift on the water
            spot.y = Floor(spot);
            goal = spot + Vector3.up * HangsAt;
            Fly(0.5f, 20f, dt);
            bool above = FlatTo(at, goal) < 2.5f;
            if (ring != null)
            {
                ring.gameObject.SetActive(FlatTo(at, goal) < 12f && Mathf.Repeat(age * (locked ? 9f : 4f), 1f) < 0.7f);
                ring.position = spot + Vector3.up * 0.3f;
                ring.localScale = Vector3.one * BeamWide;
            }
            if (!above && ringSince == 0f) { if (since > 7f) Enter(Phase.Hover); return; }
            ringSince += dt;
            if (ringSince > 1.1f && !locked) { locked = true; Say("ufo_beam", 0.9f); }      // from here on it no longer follows
            if (ringSince > 2.1f) Enter(Phase.Beam);
        }

        void Grab()
        {
            beamHurt = 0f;
            nextBeam = Time.time + UnityEngine.Random.Range(9f, 15f) * (angry ? 0.7f : 1f);
            tossFrom = spot;
            if (forPlayer) return;
            if (!ReferenceEquals(dog, null))
            {
                if (CanLift(dog) && FlatTo(dog.transform.position, spot) < BeamWide) lifted = LiftedDog.Begin(dog, this);
                dog = null;
                return;
            }
            foreach (Duck d in prey)
            {
                if (!Lies(d) || FlatTo(d.transform.position, spot) > BeamWide + 0.5f) continue;
                Held h = new Held();
                h.Bird = d; h.From = d.transform.position;
                h.Hook = new GameObject("Hook").transform;
                h.Hook.SetParent(transform, false);
                h.Hook.position = h.From;
                d.Carry(h.Hook);
                held.Add(h);
            }
            prey.Clear();
        }

        void Pull(float dt)
        {
            goal = spot + Vector3.up * HangsAt;
            Fly(0.5f, 10f, dt);
            Vector3 mouth = ship.position - ship.up * tall * 0.4f;
            under.transform.position = mouth;
            under.transform.rotation = Quaternion.LookRotation(spot - mouth, Vector3.forward);
            if (cone != null)
            {
                cone.position = spot;
                cone.rotation = Quaternion.FromToRotation(Vector3.up, mouth - spot);
                float wide = BeamWide * Mathf.Clamp01(since * 5f) * (1f + 0.03f * Mathf.Sin(age * 31f));
                cone.localScale = new Vector3(wide, Vector3.Distance(mouth, spot), wide);
                beamLooks.SetColor("_BaseColor", glow * (caught ? 0.5f : 1.3f));            // from inside one looks through it
            }
            if (forPlayer) { Lift(); if (since > 3f) Enter(Phase.Hover); return; }
            if (lifted != null) { if (since > 4.5f) Enter(Phase.Hover); return; }

            float way = Mathf.Clamp01(since / 2.8f);
            for (int i = held.Count - 1; i >= 0; i--)
            {
                Held h = held[i];
                // picked up by the hunter or his dog after all
                if (!Has(h)) { Destroy(h.Hook.gameObject); held.RemoveAt(i); continue; }
                float a = age * 3f + i * 2.1f, r = 0.7f * (1f - way);
                h.Hook.position = Vector3.Lerp(h.From, mouth, way * way) + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r * way * 2f;
                h.Hook.Rotate(40f * dt, 130f * dt, 0f, Space.Self);
            }
            if (held.Count == 0) { Enter(Phase.Hover); return; }
            if (since < 2.8f) return;
            foreach (Held h in held)
            {
                HunterProfile owner = h.Bird.Owner;
                if (owner != null && owner.IsPlayer)
                {
                    HudToasts.AddLost(h.Bird.Species, BirdIcons.Of(h.Bird), Loc.T("The saucer"), HudStyle.Red);
                    if (HuntAudio.Instance != null) HuntAudio.Instance.BirdLost();
                }
                h.Bird.Retire();
                Destroy(h.Hook.gameObject);
            }
            held.Clear();
            Enter(Phase.Hover);
        }

        static bool Has(Held h) { return h.Bird != null && h.Bird.isActiveAndEnabled && h.Bird.IsCarried && h.Bird.CarriedBy == h.Hook; }

        // Up, slowly, and held there. He can turn and shoot the whole time, and that is the way out.
        void Lift()
        {
            HunterHealth me = HunterHealth.Player;
            if (me == null || me.IsDead || legs == null || HunterMovement.Rooted || look == null || look.MenuOpen) { caught = false; return; }
            Vector3 p = me.transform.position;
            if (!caught)
            {
                if (FlatTo(p, spot) > BeamWide || p.y > spot.y + LiftTo) return;
                caught = true;
                tossFrom = p;
                look.Jolt(0.5f);
            }
            Vector3 v = (spot - p) * 1.2f;
            v.y = 0f;
            v = Vector3.ClampMagnitude(v, 2f);
            v.y = Mathf.Clamp((tossFrom.y + LiftTo - p.y) * 2f, -1f, 3.4f);
            legs.Push(v);
        }

        internal bool Holds(LiftedDog d) { return ReferenceEquals(lifted, d) && phase == Phase.Beam; }
        internal Vector3 Spot { get { return spot; } }

        // Dropped birds fall where they are, and the dog comes down by itself. The hunter is set down with a push towards dry land; falling does not hurt in this game.
        void LetGo(bool toss)
        {
            foreach (Held h in held)
            {
                if (Has(h)) h.Bird.Drop(h.Bird.transform.position, h.Bird.transform.rotation, true);
                if (h.Hook != null) Destroy(h.Hook.gameObject);
            }
            held.Clear();
            lifted = null;
            if (caught && toss && legs != null)
            {
                Vector3 land = MyPlace - (Pond.Instance != null ? Pond.Instance.Center : at);
                land.y = 0f;
                legs.Push((land.sqrMagnitude > 0.01f ? land.normalized : Vector3.forward) * 6f + Vector3.up * 2.5f);
                if (look != null) look.Jolt(0.8f);
            }
            caught = false;
        }

        // ---- being hit. The game asks for the eagle; while the saucer is there the eagle is not, so the question is ours to answer.

        public static void AfterTryHit(Vector3 a, Vector3 b, ref Vector3 point, ref float t, ref bool wing, ref bool __result)
        {
            aimedAtUs = false;
            Ufo u = Current;
            if (__result || ReferenceEquals(u, null) || !u.Hittable) return;
            // a flat ball about the ship: the segment in a space where that is a ball of size 1
            Vector3 o = a - u.at, d = b - a;
            float reach = u.across * 0.5f + d.magnitude;
            if (o.sqrMagnitude > reach * reach) return;
            float wide = 2f / u.across, high = 2f / (u.tall * 1.15f);
            o = new Vector3(o.x * wide, o.y * high, o.z * wide); d = new Vector3(d.x * wide, d.y * high, d.z * wide);
            float aa = d.sqrMagnitude, bb = Vector3.Dot(o, d), cc = o.sqrMagnitude - 1f;
            if (aa < 1e-9f) return;
            float root = bb * bb - aa * cc;
            if (root < 0f) return;
            float at = cc <= 0f ? 0f : (-bb - Mathf.Sqrt(root)) / aa;
            if (at < 0f || at > 1f) return;
            t = at; point = a + (b - a) * at;
            wing = !(u.Beaming && point.y < u.at.y);                    // its open belly is the soft spot
            __result = aimedAtUs = true;
        }

        public static bool BeforePelletHit(EagleBoss __instance, HunterProfile shooter, int shotId, Vector3 point, float energy, bool wing)
        {
            if (!aimedAtUs || Current == null) return true;
            aimedAtUs = false;
            try { Current.Struck(shooter, shotId, point, energy * (wing ? 1f : 1.5f)); }
            catch (Exception e) { Plugin.Once("hitting the flying saucer", e); }
            return false;
        }

        internal bool Blast(Vector3 where, float radius, float power)
        {
            if (!Hittable || radius <= 0f || power <= 0f) return false;
            float far = Mathf.Max(0f, Vector3.Distance(where, at) - across * 0.35f) / radius;
            if (far >= 1f) return false;
            HunterProfile me = HuntEconomy.Instance != null ? HuntEconomy.Instance.Player : null;
            if (me == null) return false;
            Struck(me, -1000 - blasts++, Vector3.Lerp(at, where, 0.3f), power * BlastJoules * (1f - far * far));
            return true;
        }

        // All pellets of a shot make one number, as with the eagle.
        void Struck(HunterProfile shooter, int shot, Vector3 point, float energy)
        {
            if (!Hittable || shooter == null || energy < 2f) return;
            Blow b = null;
            for (int i = 0; i < blows.Count; i++) if (blows[i].Shot == shot && blows[i].Shooter == shooter) b = blows[i];
            if (b == null)
            {
                b = new Blow();
                b.Shooter = shooter; b.Shot = shot; b.Since = Time.time;
                blows.Add(b);
                if (HuntEffects.Instance != null) HuntEffects.Instance.EmitGoldBurst(point, speed * 0.5f, 0.35f);
                if (shooter.IsPlayer)
                {
                    HuntHud.ShowHit(false);
                    if (shot >= 0 && KillStreak.Instance != null) KillStreak.Instance.MarkBossHit(shot);
                }
            }
            b.Damage += energy * PerJoule * (shooter.IsPlayer ? 1f : BotShare);
            b.Point = point;
        }

        void Blows()
        {
            for (int i = blows.Count - 1; i >= 0; i--)
            {
                Blow b = blows[i];
                float old = Time.time - b.Since;
                if (b.Damage > 0f && old > 0.05f)
                {
                    float d = Mathf.Min(b.Damage, maxHealth * MostPerShot - b.Total);
                    b.Damage = 0f;
                    if (d > 0f && Hittable)
                    {
                        b.Total += d;
                        if (b.Shooter.IsPlayer && numbers != null) numbers.Show(b.Shot, b.Point, b.Total);
                        Hurt(d);
                    }
                }
                if (old > 2f) blows.RemoveAt(i);
            }
        }

        void Hurt(float damage)
        {
            health = Mathf.Max(0f, health - damage);
            if (health <= 0f) { Enter(Phase.Falling); return; }
            if (!angry && health < maxHealth * 0.4f) angry = true;
            if (phase == Phase.Beam && (beamHurt += damage) >= BreaksBeam) { Critters.Trace("saucer: the beam is broken"); Enter(Phase.Reel); }
        }

        // ---- the end of it

        float nextSpark;
        void Fall(float dt)
        {
            speed.y -= 11f * dt;
            speed.x *= 1f - 0.3f * dt; speed.z *= 1f - 0.3f * dt;
            at += speed * dt;
            ship.Rotate(150f * dt, 320f * dt, 90f * dt, Space.Self);
            HuntEffects fx = HuntEffects.Instance;
            if (fx != null && age > nextSpark)
            {
                nextSpark = age + 0.07f;
                fx.EmitGoldStar(at + UnityEngine.Random.insideUnitSphere * across * 0.4f, speed * 0.3f + UnityEngine.Random.insideUnitSphere * 3f, 0.4f, 0.8f);
                fx.EmitImpact(at + UnityEngine.Random.insideUnitSphere * across * 0.3f, Vector3.up, true);
            }
            float floor = Floor(at);
            if (at.y > floor + 0.5f && since < 6f) return;
            at.y = floor + 0.3f;
            Crash();
        }

        void Crash()
        {
            bool water = OnWater(at);
            HuntEffects fx = HuntEffects.Instance;
            if (fx != null)
            {
                fx.EmitPartyBurst(at + Vector3.up, Vector3.up * 3f, 2f);
                fx.EmitGoldBurst(at + Vector3.up, Vector3.up * 3f, 2.2f);
                if (water) for (int i = 0; i < 4; i++) fx.EmitSplash(at + Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward * across * 0.25f, 2.5f);
            }
            if (HuntAudio.Instance != null && map != null)
            {
                AudioClip c = crashClip.GetValue(map) as AudioClip, b = burstClip.GetValue(map) as AudioClip;
                if (c != null) HuntAudio.Instance.PlayAt(c, at, 1f, 0.85f, 30f);
                if (b != null) HuntAudio.Instance.PlayAt(b, at, 0.9f, 0.9f, 30f);
            }
            // a real explosion too, unless it would be the hunter's
            float far = Vector3.Distance(at, MyPlace);
            phase = Phase.Gone;                                          // from here on nothing reaches it, its own explosion least of all
            if (explode != null && far > 14f) explode(at + Vector3.up * 0.5f, 7f, 1.2f);
            if (look != null) look.Jolt(Mathf.Clamp01(1f - far / 60f));

            paid = BasePay + MorePay * (level - 1);
            if (HuntEconomy.Instance != null && HuntEconomy.Instance.Player != null) HuntEconomy.Instance.Player.Gift(paid);
            HuntHud.ConfirmKill();
            downAt = Time.time;
            Enter(Phase.Gone);
            ship.gameObject.SetActive(false);
        }

        // At once, whatever it was doing. What it held falls down, and the hunter is free.
        internal void Dismiss()
        {
            try { LetGo(false); }
            catch (Exception e) { Plugin.Once("flying saucer's birds", e); }
            if (Current == this) Current = null;
            if (this != null) Destroy(gameObject);
        }

        void OnDestroy()
        {
            if (Current == this) Current = null;
            caught = false;
        }

        void Whoosh(float volume)
        {
            AudioClip[] all = map != null ? whooshClips.GetValue(map) as AudioClip[] : null;
            if (all == null || all.Length == 0 || HuntAudio.Instance == null) return;
            AudioClip c = all[UnityEngine.Random.Range(0, all.Length)];
            if (c != null) HuntAudio.Instance.PlayAt(c, at, volume, UnityEngine.Random.Range(1.25f, 1.45f), 22f);
        }

        void Say(string sound, float volume)
        {
            AudioClip c = Critters.Clip(sound);
            if (c != null && HuntAudio.Instance != null) HuntAudio.Instance.PlayAt(c, at, volume, 1f, 20f);
        }

        // ---- on the screen, in the place of the eagle's bar and cards

        static readonly Color Dark = new Color(0.05f, 0.2f, 0.24f, 0.94f);

        public static void AfterDrawTop(float u)
        {
            try { DrawTop(u); }
            catch (Exception e) { Plugin.Once("flying saucer on the screen", e); }
        }

        static void DrawTop(float u)
        {
            Ufo s = Current;
            float now = Time.time;
            if (ReferenceEquals(s, null) && now - downAt > 8f && now - leftAt > 5f) return;
            if (EagleBoss.Instance == null || EagleBoss.Instance.Out || NetSession.IsMultiplayer) return;
            float y = 160f * u;
            // first, so that the bar stays readable when it is straight above
            Camera cam = s != null ? Camera.main : null;
            if (cam != null && s.phase != Phase.Signs && s.phase != Phase.Gone) EagleHud.Pointer(u, cam, s.at, icon, s.phase == Phase.Aim && s.forPlayer);
            if (s != null && s.phase != Phase.Signs && s.phase != Phase.Gone) y = bar.Draw(u, y, Loc.T("FLYING SAUCER"), s.level, s.health, s.maxHealth, icon, new Color(0.16f, 0.5f, 0.45f), s.angry, 0f);

            if (now - downAt < 8f) EagleHud.Note(u, y, now - downAt, 8f, new Color(0.13f, 0.5f, 0.2f, 0.92f), Loc.T("THE SAUCER IS DOWN!"), Loc.F("You got ${0} for it.", paid));
            else if (now - leftAt < 5f) EagleHud.Note(u, y, now - leftAt, 5f, Dark, Loc.T("IT FLEW AWAY"), Loc.T("Nobody will believe you."));
            else if (s != null && now - cameAt < 13f) EagleHud.Note(u, y, now - cameAt, 13f, Dark, Loc.T("STRANGE LIGHTS OVER THE LAKE!"), Loc.F("A flying saucer! It takes the prey you shot down. Shoot it down for ${0}.", BasePay + MorePay * (s.level - 1)));
            else EagleHud.Drew(y);
            if (s == null) return;

            if (s.caught) Loud(u, Loc.T("SHOOT IT TO BREAK FREE!"), 54f + 5f * Mathf.Sin(now * 18f));
            else if (s.lifted != null) Loud(u, Loc.T("IT HAS YOUR DOG! SHOOT IT!"), 48f + 4f * Mathf.Sin(now * 14f));
            else if (s.phase == Phase.Aim && s.forPlayer && s.ringSince > 0f && FlatTo(MyPlace, s.spot) < BeamWide + 1f) Loud(u, Loc.T("LOOK OUT! GET AWAY FROM THE LIGHT!"), 46f);
        }

        static void Loud(float u, string text, float size)
        {
            HudStyle.Box(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.4f, 1f, 0.6f, 0.07f), 0f, 0f);
            HudStyle.Text(new Rect(0f, Screen.height * 0.36f, Screen.width, 90f * u), text, size, new Color(0.7f, 1f, 0.75f), TextAnchor.MiddleCenter);
        }
    }

    // On a dog in the beam. It sets the dog down again by itself, whatever becomes of the saucer, and nothing can happen to the dog:
    // the game's own part of it only rests meanwhile. A bird it carried falls down.
    public class LiftedDog : MonoBehaviour
    {
        const float High = 5f, Longest = 8f;
        HuntingDog dog;
        DogAnimator body;
        Ufo by;
        float foot, age, falling;

        internal static LiftedDog Begin(HuntingDog dog, Ufo by)
        {
            LiftedDog l = dog.gameObject.AddComponent<LiftedDog>();
            l.dog = dog; l.by = by; l.body = dog.GetComponent<DogAnimator>();
            l.foot = dog.transform.position.y;
            dog.enabled = false;
            if (!HuntingDog.All.Contains(dog)) HuntingDog.All.Add(dog);       // still counted: a dog bought meanwhile gets a place of its own
            return l;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            age += dt;
            Vector3 p = transform.position;
            if (by != null && by.Holds(this) && age < Longest)
            {
                Vector3 to = by.Spot;
                to.y = foot + High + Mathf.Sin(age * 3f) * 0.3f;
                transform.position = Vector3.MoveTowards(p, to, 2.6f * dt);
                transform.rotation = Quaternion.Euler(Mathf.Sin(age * 2.2f) * 16f, transform.eulerAngles.y + 70f * dt, Mathf.Cos(age * 1.7f) * 12f);
                if (body != null) body.Swimming = true;                 // it paddles
                return;
            }
            falling = Mathf.Min(falling + 9f * dt, 5f);
            p.y -= falling * dt;
            transform.position = p;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, transform.eulerAngles.y, 0f), 1f - Mathf.Exp(-6f * dt));
            if (p.y > Ufo.Floor(p) + 0.05f && age < Longest + 3f) return;
            HuntHud.Notice(Loc.T("Your dog is back, safe and sound."));
            Critters.Trace("saucer: the dog is down again");
            Destroy(this);
        }

        void OnDestroy()
        {
            if (!ReferenceEquals(dog, null)) HuntingDog.All.Remove(dog);       // it puts itself back when it is switched on
            if (dog == null) return;
            dog.transform.rotation = Quaternion.Euler(0f, dog.transform.eulerAngles.y, 0f);
            dog.enabled = true;
        }
    }
}
