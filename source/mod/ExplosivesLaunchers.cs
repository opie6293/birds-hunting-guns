using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // gun.json "launcher": what a rocket launcher or grenade launcher throws, and how it sits. Positions in rig space, metres.
    [Serializable]
    public class LauncherInfo
    {
        public string id;                        // in "others": the option of slot "Launcher" that these numbers are for
        public string projectile;                // what is seen flying (props/<projectile>)
        public bool rocket;                      // has a motor: trail, flame at both ends of the tube
        public float speed = 76f, topSpeed, burn;// m/s at the muzzle; a motor brings it to topSpeed in "burn" seconds
        public float drop = 1f;                  // how much of gravity it feels
        public float spread = 3f;                // thousandths of the distance
        public float radius = 6f, power = 1f;    // of the blast
        public float arming;                     // metres: closer than that it does not go off
        public float near = 1.2f;                // metres: goes off when it passes a bird this close
        public float fuse;                       // the same for what flies, once it is far enough from the shooter: birds in the air and clays
        public float zero = 50f;                 // the sights are right at this distance
        public float seconds = 6f;               // then it goes off by itself
        // how it sits in the hands, where the base gun's numbers do not fit
        public float openDegrees = -1f, shellScale, tubeRear;
        public float[] chamber, hip, hipTurn, reload, reloadTurn, sprint, sprintTurn;
        // a rocket is put in by hand: where the left hand holds it when it is home, and the way it comes from
        public float[] rocketHand, rocketHandForward, rocketHandPalm, rocketOut;
        public LauncherInfo[] others;
    }

    // A rocket or a 40 mm grenade in the air.
    class Round
    {
        public int Id;
        public LauncherInfo Info;
        public Vector3 At, Speed;
        public float Flown, Age;
        public GameObject Body;
        public bool Shown;                       // another hunter's, for the eye only: his PC decides what it hits
        public ulong From;
        AudioSource voice;
        float puff, turn;
        static readonly List<Duck.NearBird> birds = new List<Duck.NearBird>();
        static readonly RaycastHit[] hunters = new RaycastHit[8];

        public void Begin()
        {
            if (Body == null) return;
            Body.transform.position = At;
            if (Info.rocket) voice = BoomWorld.Voice(Body.transform, 0.9f, 0.8f, 7f);
        }

        public void End() { if (Body != null) UnityEngine.Object.Destroy(Body); }

        // in steps of a fiftieth of a second at most; the path between two places is tested without gaps
        public bool Step(BoomWorld w, float dt)
        {
            for (int guard = 0; dt > 0f && guard < 10; guard++)
            {
                float t = Mathf.Min(dt, 0.02f);
                dt -= t;
                if (!Advance(w, t)) return false;
            }
            if (Body != null)
            {
                turn += (Info.rocket ? 420f : 900f) * Time.deltaTime;            // fins and rifling make it spin
                Body.transform.SetPositionAndRotation(At, Quaternion.LookRotation(Speed) * Quaternion.Euler(0f, 0f, turn));
            }
            return true;
        }

        bool Advance(BoomWorld w, float t)
        {
            Speed = BoomLaunchers.Faster(Info, Speed, Age, t);
            Vector3 from = At, to = At + Speed * t;
            Age += t;
            if (Shown)
            {
                RaycastHit wall;
                if (Physics.Linecast(from, to, out wall, Explosives.Ground, QueryTriggerInteraction.Ignore)) { At = wall.point; return false; }
                Flown += (to - from).magnitude;
                At = to;
                Trail(w, from, to);
                return Age < Info.seconds + 1f && Flown < 1500f;
            }
            bool armed = Flown >= Info.arming;

            float first = 2f, length = (to - from).magnitude;
            Vector3 way = length > 0f ? (to - from) / length : Vector3.forward, where = to, normal = Vector3.up;
            int what = 0;                        // 1 ground or water, 2 a hunter, 3 a bird, 4 passing a bird, 5 a boss, 6 a clay
            Duck bird = null, struck;
            DuckHitZone zone = DuckHitZone.Body, z;
            object clay = null;
            bool wet = false;

            RaycastHit hit;
            if (Physics.Raycast(from, way, out hit, length, Explosives.Ground, QueryTriggerInteraction.Ignore))
            {
                first = hit.distance / length; where = hit.point; normal = hit.normal; what = 1;
                wet = hit.collider.gameObject.layer == 4;
            }
            int n = Physics.RaycastNonAlloc(from, way, hunters, length, 1 << 9, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                HunterHealth v = hunters[i].collider.GetComponentInParent<HunterHealth>();
                NetHunter friend = v == null ? hunters[i].collider.GetComponentInParent<NetHunter>() : null;       // online
                if (v != null ? v == HunterHealth.Player || v.IsDead : friend == null || friend.IsOwner || friend.IsDead) continue;
                if (hunters[i].distance / length >= first) continue;
                first = hunters[i].distance / length; where = hunters[i].point; normal = -way; what = 2;
            }

            float fuse = Flown > Info.radius + 4f ? Mathf.Max(Info.near, Info.fuse * Mathf.Min(1.5f, Bullets.Help)) : Info.near;      // never so close that it hurts the shooter
            float wide = fuse + 2f;
            Duck.BirdsNear(Vector3.Min(from, to) - Vector3.one * wide, Vector3.Max(from, to) + Vector3.one * wide, birds);
            Vector3 point;
            float at;
            if (birds.Count > 0 && Duck.TryHit(from, to, birds, out struck, out point, out at, out z) && at < first) { first = at; where = point; what = 3; bird = struck; zone = z; }
            if (armed)
            {
                // it goes off where it passes the nearest of them
                float miss = float.MaxValue, when = 2f;
                for (int i = 0; i < birds.Count; i++)
                {
                    if (birds[i].duck == null || birds[i].duck.CurrentState == Duck.State.Dead) continue;
                    Passing(from, to, birds[i].position - birds[i].delta, birds[i].position, Flies(birds[i].duck) ? fuse : Info.near, ref miss, ref when);
                }
                foreach (RangeClays.Disc c in RangeClays.Flying()) Passing(from, to, c.Was, c.At, fuse, ref miss, ref when);
                if (when < first && !Nearer(to, miss)) { first = when; where = Vector3.Lerp(from, to, when); what = 4; }
            }
            bool wing;
            if (EagleBoss.Instance != null && EagleBoss.TryHit(from, to, out point, out at, out wing) && at < first) { first = at; where = point; what = 5; }
            if (Fox.Instance != null && Fox.TryHit(from, to, out point, out at) && at < first) { first = at; where = point; what = 5; }
            object disc;
            if (TrainingRange.Active && TrainingRange.TryHit(from, to, out disc, out point, out at) && at < first) { first = at; where = point; what = 6; clay = disc; }

            Flown += length;
            if (what == 0)
            {
                At = to;
                Trail(w, from, to);
                if (Age < Info.seconds && Flown < 1500f) return true;
                Burst(At);                       // as the real ones do
                return false;
            }
            At = where;
            if (armed) { Burst(what == 1 ? where + normal * 0.12f : where); return false; }

            // Too close to go off: it only hits. What is left of it drops to the ground.
            Online.Over(Id);
            Explosives.CountFrom(Id, Time.time);
            HunterProfile me = Explosives.Me;
            if (what == 3 && me != null) bird.RegisterPelletHit(where, way * 300f, zone, 80f, me, Id, 4);
            if (what == 6 && TrainingRange.Instance != null) TrainingRange.Instance.RegisterHit(clay, me);
            BoomGrenades.Dud(Body, where + normal * 0.05f, wet ? Speed * 0.3f : Vector3.Reflect(Speed, normal) * 0.12f + normal * 1.2f);
            Body = null;
            return false;
        }

        static bool Flies(Duck d) { return d.CurrentState == Duck.State.Flying || d.CurrentState == Duck.State.Landing; }

        void Passing(Vector3 from, Vector3 to, Vector3 was, Vector3 at, float reach, ref float miss, ref float when)
        {
            Vector3 a = from - was, go = to - at - a;
            float k = -Vector3.Dot(a, go) / Mathf.Max(1e-6f, go.sqrMagnitude);
            if (k >= 1f || k <= 0f && Flown < 3f) return;                        // still coming closer; or it stood next to the gun
            k = Mathf.Clamp01(k);
            float far = (a + go * k).magnitude;
            if (far > reach || far >= miss) return;
            miss = far; when = k;
        }

        // Will it pass another one much nearer in a moment? Then this one can wait: it is in the middle of a flock.
        bool Nearer(Vector3 from, float miss)
        {
            if (miss < 1f) return false;
            foreach (RangeClays.Disc c in RangeClays.Flying()) if (Ahead(c.At - from, c.Speed, miss)) return true;
            List<Duck> all = Duck.Active;
            for (int i = 0; i < all.Count; i++) if (all[i] != null && Flies(all[i]) && Ahead(all[i].transform.position - from, all[i].Velocity, miss)) return true;
            return false;
        }

        bool Ahead(Vector3 off, Vector3 speed, float miss)
        {
            Vector3 v = speed - Speed;
            float t = -Vector3.Dot(off, v) / Mathf.Max(1e-6f, v.sqrMagnitude);
            return t > 0f && t < 0.15f && (off + v * t).magnitude < miss * 0.6f;
        }

        void Burst(Vector3 at)
        {
            Explosives.CountFrom(Id, Time.time);
            Explosives.Detonate(at, Info.radius, Info.power, Id);
        }

        void Trail(BoomWorld w, Vector3 from, Vector3 to)
        {
            float every = Info.rocket ? 0.8f : 2f, length = (to - from).magnitude;
            Vector3 back = -Speed.normalized;
            for (puff += length; puff > every; puff -= every)
            {
                Vector3 at = Vector3.Lerp(to, from, puff / Mathf.Max(length, 0.001f));
                float g = UnityEngine.Random.Range(0.55f, 0.75f);
                // thin at first, so that the shooter can see where it goes
                if (Info.rocket) w.Smoke(at, back * 2f + UnityEngine.Random.insideUnitSphere * 0.5f, UnityEngine.Random.Range(0.5f, 1.1f), UnityEngine.Random.Range(1.2f, 2.4f), new Color(g, g, g, 0.16f + 0.40f * Mathf.InverseLerp(4f, 30f, Flown)));
                else w.Smoke(at, UnityEngine.Random.insideUnitSphere * 0.2f, 0.28f, 0.9f, new Color(g, g, g, 0.25f));
            }
            if (Info.rocket && Age < Mathf.Max(0.5f, Info.burn * 2f)) w.Flame(to + back * 0.55f, Speed * 0.85f, 0.45f, 0.07f);
        }
    }

    // On a launcher in the player's hands: the rocket that is seen in the tube, and how it gets there.
    public class LauncherRig : MonoBehaviour
    {
        public GunVisual gun;
        internal LauncherInfo info;
        public Transform holder, onRocket, atExit;
        Vector3 heldAt;
        Quaternion heldTurn;
        internal bool loading, inHand;           // the hands decide whether the rocket is seen; it follows the left hand
        bool shown = true;
        readonly List<Renderer> parts = new List<Renderer>();

        internal Vector3 Out { get { return PackGun.V(info.rocketOut, new Vector3(0f, 0f, 0.45f)); } }

        // the rocket's parts move together
        internal void Collect(string gunId)
        {
            Transform visual = gun.Rig.actionPart.parent;
            if (holder == null)
            {
                holder = new GameObject("Rocket Holder").transform;
                holder.SetParent(visual, false);
            }
            string name = gunId + " Rocket";
            for (int i = visual.childCount - 1; i >= 0; i--)
            {
                Transform t = visual.GetChild(i);
                if (t != holder && t.name.StartsWith(name, StringComparison.Ordinal) && t.GetComponent<MeshRenderer>() != null) t.SetParent(holder, false);
            }
            parts.Clear();
            parts.AddRange(holder.GetComponentsInChildren<Renderer>(true));
            foreach (Renderer r in parts) r.enabled = shown;
            Anchors();
        }

        internal void Anchors()
        {
            if (holder == null || inHand) return;
            if (onRocket == null) { onRocket = new GameObject("Hand On Rocket").transform; atExit = new GameObject("Hand With Rocket").transform; atExit.SetParent(holder.parent, false); }
            onRocket.SetParent(holder.parent, false);
            Transform rig = gun.Rig.transform;
            onRocket.SetPositionAndRotation(rig.TransformPoint(PackGun.V(info.rocketHand, new Vector3(-0.03f, -0.045f, 0.45f))),
                rig.rotation * Quaternion.LookRotation(PackGun.V(info.rocketHandForward, new Vector3(0.45f, 0.35f, 0.82f)), PackGun.V(info.rocketHandPalm, new Vector3(0.35f, 0.9f, -0.3f))));
            heldAt = Quaternion.Inverse(onRocket.rotation) * (holder.parent.position - onRocket.position);
            heldTurn = Quaternion.Inverse(onRocket.rotation) * holder.parent.rotation;
            atExit.localPosition = onRocket.localPosition + Out;
            atExit.localRotation = onRocket.localRotation;
            onRocket.SetParent(holder, true);
        }

        internal void Follow(Transform hand)
        {
            if (inHand && holder != null && hand != null) holder.SetPositionAndRotation(hand.position + hand.rotation * heldAt, hand.rotation * heldTurn);
        }

        internal void Home()
        {
            inHand = false; loading = false;
            if (holder == null) return;
            holder.localPosition = Vector3.zero;
            holder.localRotation = Quaternion.identity;
        }

        internal void Show(bool on)
        {
            if (shown == on) return;
            shown = on;
            foreach (Renderer r in parts) if (r != null) r.enabled = on;
        }

        void LateUpdate()
        {
            if (gun == null || loading) return;
            HunterProfile p = Explosives.Me;
            if (gun.Gun == null || p == null) { Show(true); return; }            // a copy of the gun on the shop's stage
            // with rockets it shows what is inside; loaded with shells it only looks the part
            Show(!BoomLaunchers.TakesRockets(gun) || p.ShellsIn(gun.Gun.Info.gunId).Count > 0);
        }

        void OnDisable() { Home(); }
    }

    // The RPG-7, the bazooka and the M79. With their own ammunition the shot is a thing that flies and goes off; the game still counts it,
    // kicks, flashes and bangs as for any other shot. With shotgun shells they are the game's own gun with another look.
    public static class BoomLaunchers
    {
        class GunFile { public LauncherInfo launcher = null; }

        const int Spent = 109;                   // an empty 40 mm case, for the eye only: the game keeps it in the breech until the gun is opened
        static readonly Dictionary<PackGun, LauncherInfo> launchers = new Dictionary<PackGun, LauncherInfo>();
        static LauncherInfo firing;              // only while the game fires one of them
        static GunVisual firingGun;
        static int fired = -1;
        static float caseScale = 1.74f;
        static FieldInfo spent, lookField, viewField, pouchField, handField, rigField, reloadField;
        static MethodInfo moveHand, startHand, jolt, play;

        static T Need<T>(T member, string name) where T : class { return Explosives.Need(member, name); }
        static HarmonyMethod Mine(string name) { return new HarmonyMethod(typeof(BoomLaunchers).GetMethod(name)); }

        internal static void Install(Harmony h)
        {
            Type gun = typeof(SemiAutoShotgun), view = typeof(ViewmodelAnimator);
            foreach (PackGun g in GunCatalog.Packs)
            {
                if (g.Info.ammo != "rocket" && g.Info.ammo != "grenade40") continue;
                try
                {
                    LauncherInfo l = Json.Read<GunFile>(Path.Combine(g.Folder, "gun.json")).launcher;
                    if (l != null && l.speed > 1f && l.radius > 0f) launchers[g] = l;
                }
                catch (Exception e) { Plugin.Log.LogError("The " + g.Info.name + " fires shot: " + e.Message); }
            }
            if (launchers.Count == 0) return;
            spent = Need(AccessTools.Field(gun, "spent"), "SemiAutoShotgun.spent");
            lookField = Need(AccessTools.Field(gun, "look"), "SemiAutoShotgun.look");
            viewField = Need(AccessTools.Field(gun, "viewmodel"), "SemiAutoShotgun.viewmodel");
            reloadField = Need(AccessTools.Field(gun, "reload"), "SemiAutoShotgun.reload");
            play = Need(AccessTools.Method(gun, "Play"), "SemiAutoShotgun.Play");
            pouchField = Need(AccessTools.Field(view, "shellPouch"), "ViewmodelAnimator.shellPouch");
            handField = Need(AccessTools.Field(view, "leftHandTarget"), "ViewmodelAnimator.leftHandTarget");
            rigField = Need(AccessTools.Field(view, "rig"), "ViewmodelAnimator.rig");
            moveHand = Need(AccessTools.Method(view, "MoveHand"), "ViewmodelAnimator.MoveHand");
            startHand = Need(AccessTools.Method(view, "StartHandMove"), "ViewmodelAnimator.StartHandMove");
            jolt = Need(AccessTools.Method(view, "Jolt"), "ViewmodelAnimator.Jolt");

            HarmonyMethod first = Mine("AfterTake");
            first.priority = Priority.First;     // Ammo makes an ordinary shell of it right after
            h.Patch(Need(AccessTools.Method(typeof(PelletSimulation), "FireShell"), "PelletSimulation.FireShell"), Mine("BeforeShell"), Mine("AfterShell"));
            h.Patch(Need(AccessTools.Method(gun, "Fire"), "SemiAutoShotgun.Fire"), null, null, null, Mine("AfterFire"), null);
            h.Patch(Need(AccessTools.Method(gun, "Reload"), "SemiAutoShotgun.Reload"), Mine("BeforeReload"));
            h.Patch(Need(AccessTools.Method(view, "CancelReload"), "ViewmodelAnimator.CancelReload"), null, Mine("PutBack"));
            h.Patch(Need(AccessTools.Method(view, "SetRig"), "ViewmodelAnimator.SetRig"), Mine("PutBack"));
            h.Patch(Need(AccessTools.Method(view, "UpdateLeftHand"), "ViewmodelAnimator.UpdateLeftHand"), null, Mine("AfterHand"));
            h.Patch(Need(AccessTools.Method(view, "FullReloadTime"), "ViewmodelAnimator.FullReloadTime"), null, Mine("AfterFullReloadTime"));
            h.Patch(Need(AccessTools.Method(typeof(ShellLook), "Show", new Type[] { typeof(ShellType) }), "ShellLook.Show"), null, Mine("AfterLook"));
            h.Patch(Need(AccessTools.Method(typeof(ShellLook), "ShowFired", new Type[] { typeof(ShellType) }), "ShellLook.ShowFired"), null, Mine("AfterLookFired"));
            h.Patch(Need(AccessTools.Method(typeof(GunShop), "Measure"), "GunShop.Measure"), null, Mine("AfterMeasure"));
            h.Patch(Need(AccessTools.Method(typeof(GunVisual), "Fit"), "GunVisual.Fit"), null, Mine("AfterFit"));
            h.Patch(Need(AccessTools.Method(typeof(GunVisual), "Dress"), "GunVisual.Dress"), null, Mine("AfterDress"));
            h.Patch(Need(AccessTools.Method(typeof(HunterProfile), "FireShell"), "HunterProfile.FireShell"), null, first);      // last: without it the others do nothing
        }

        // The numbers of this gun with the launcher chosen in the customize menu, or null: no launcher.
        internal static LauncherInfo Of(PackGun g)
        {
            LauncherInfo l;
            if (g == null || !launchers.TryGetValue(g, out l)) return null;
            string id;
            if (l.others != null && g.Chosen.TryGetValue("Launcher", out id))
                foreach (LauncherInfo o in l.others) if (o.id == id) return o;
            return l;
        }

        // not when the config makes it fire shells
        internal static bool TakesRockets(GunVisual g)
        {
            LauncherInfo l = Explosives.On && g != null ? Of(g.Gun) : null;
            if (l == null || !l.rocket || Explosives.Gun == null) return false;
            return Explosives.Gun.EquippedSlot == g.Gun.Info.gunId && (int)Explosives.Gun.Selected == Ammo.Rocket;
        }

        // ---- the shot

        public static void AfterTake(HunterProfile __instance, bool __result, ref ShellType fired)
        {
            firing = null; firingGun = null;
            if (!__result || !Explosives.On || !__instance.IsPlayer || (int)fired != Ammo.Rocket && (int)fired != Ammo.Grenade40) return;
            GunVisual g = Cards.Of(__instance.Equipped);
            firing = g != null ? Of(g.Gun) : null;
            firingGun = g;
        }

        // no pellets: the number of the shot is all we need
        public static void BeforeShell(ref int count) { if (firing != null) count = 0; }

        public static void AfterShell(int __result, Vector3 muzzle)
        {
            if (firing == null) return;
            fired = __result;
            try { Launch(firing, firingGun, __result, muzzle); }
            catch (Exception e) { Plugin.Once("launching", e); }
        }

        public static void AfterFire(SemiAutoShotgun __instance)
        {
            if (firing == null) return;
            LauncherInfo l = firing;
            firing = null; firingGun = null;
            try
            {
                if (fired >= 0) Explosives.CountFrom(fired, Time.time + l.seconds + 1f);
                fired = -1;
                // a rocket leaves nothing behind, a 40 mm grenade its case
                List<ShellType>[] all = (List<ShellType>[])spent.GetValue(__instance);
                List<ShellType> here = all[__instance.EquippedSlot];
                if (here.Count > 0) { here.RemoveAt(here.Count - 1); if (!l.rocket) here.Add((ShellType)Spent); }
            }
            catch (Exception e) { Plugin.Once("after launching", e); }
        }

        static void Launch(LauncherInfo l, GunVisual g, int id, Vector3 muzzle)
        {
            GunRig rig = g.Rig;
            BoomWorld w = BoomWorld.Get();
            Vector3 rear = rig.rearSight.position, sight = (rig.frontSight.position - rear).normalized;
            float time, fall;
            Flight(l, l.zero, out time, out fall);
            Vector3 way = (rear + sight * l.zero + Vector3.up * fall - muzzle).normalized;
            way = (way + UnityEngine.Random.insideUnitSphere * l.spread * 0.001f).normalized;

            Round r = new Round();
            r.Id = id; r.Info = l; r.Speed = way * l.speed; r.At = muzzle;
            // with the muzzle inside a wall it starts at the eye, and the wall is the first thing it meets
            Vector3 eye = Explosives.Look != null ? Explosives.Look.WorldCamera.transform.position : rear;
            if (Physics.Linecast(eye, muzzle, Explosives.Ground & ~(1 << 4), QueryTriggerInteraction.Ignore)) r.At = eye;
            r.Body = Body(l, g);
            r.Begin();
            w.rounds.Add(r);
            Online.Launched(r, g.Gun.Info.gunId, l.id);

            if (l.rocket)
            {
                // the flame out of the back of the tube, behind the shooter
                Vector3 end = rig.transform.TransformPoint(new Vector3(0f, 0.004f, l.tubeRear)), back = -rig.transform.forward;
                for (int i = 0; i < 26; i++)
                {
                    float grey = UnityEngine.Random.Range(0.5f, 0.75f);
                    Vector3 side = UnityEngine.Random.insideUnitSphere;
                    w.Smoke(end + back * UnityEngine.Random.Range(0.6f, 2.2f), back * UnityEngine.Random.Range(4f, 16f) + side * 2.5f, UnityEngine.Random.Range(1f, 2.6f), UnityEngine.Random.Range(1f, 2.6f), new Color(grey, grey, grey, 0.55f));
                }
                for (int i = 0; i < 8; i++) w.Flame(end + back * 0.4f, back * UnityEngine.Random.Range(6f, 18f), UnityEngine.Random.Range(0.4f, 0.9f), UnityEngine.Random.Range(0.08f, 0.2f));
                // dust off the ground behind him
                RaycastHit floor;
                if (HuntEffects.Instance != null && Physics.Raycast(end + back * 1.5f, back * 0.5f + Vector3.down, out floor, 4f, Explosives.Ground & ~(1 << 4), QueryTriggerInteraction.Ignore))
                    for (int i = 0; i < 4; i++) HuntEffects.Instance.EmitImpact(floor.point, floor.normal, true);
            }
        }

        // one that another hunter fired
        internal static void Show(int gun, string launcher, ulong from, int id, Vector3 at, Vector3 speed)
        {
            GunVisual g = Cards.Of(gun);
            LauncherInfo l;
            if (g == null || !launchers.TryGetValue(g.Gun, out l)) return;
            if (l.others != null) foreach (LauncherInfo o in l.others) if (o.id == launcher) l = o;
            BoomWorld w = BoomWorld.Get();
            if (w.rounds.Count > 40) return;
            Round r = new Round();
            r.Shown = true; r.From = from; r.Id = id; r.Info = l; r.Speed = speed; r.At = at;
            r.Body = Body(l, g);
            r.Begin();
            w.rounds.Add(r);
        }

        // the flying model; without one the rocket out of the gun
        static GameObject Body(LauncherInfo l, GunVisual g)
        {
            GameObject go = null;
            if (!string.IsNullOrEmpty(l.projectile)) go = PropModel.Make(l.projectile, null, 0);
            if (go != null)
            {
                foreach (Transform t in go.transform) if (t.name.StartsWith("Case", StringComparison.Ordinal)) t.gameObject.SetActive(false);   // the case stays in the gun
                return go;
            }
            go = new GameObject("Round");
            bool any = false;
            Bounds all = new Bounds();
            List<PackGun.Piece> pieces = g.Gun.Shown().FindAll(delegate(PackGun.Piece p) { return p.Part.Name.StartsWith("Rocket", StringComparison.Ordinal); });
            foreach (PackGun.Piece p in pieces)
            {
                Bounds b = new Bounds();
                b.SetMinMax(p.Part.Low, p.Part.High);
                if (any) all.Encapsulate(b); else all = b;
                any = true;
            }
            foreach (PackGun.Piece p in pieces)
            {
                GameObject part = new GameObject(p.Part.Name);
                part.transform.SetParent(go.transform, false);
                part.transform.localPosition = p.Part.Pivot - all.center;
                part.AddComponent<MeshFilter>().sharedMesh = p.Part.Mesh;
                part.AddComponent<MeshRenderer>().sharedMaterials = g.Gun.MaterialsOf(p, g.Material);
            }
            return go;
        }

        // ---- ballistics

        // the speed a moment later: the motor pushes along the way it flies, gravity pulls down
        internal static Vector3 Faster(LauncherInfo l, Vector3 speed, float age, float t)
        {
            float now = speed.magnitude;
            if (l.topSpeed > l.speed && l.burn > 0f && age < l.burn && now > 0.01f) speed *= 1f + Mathf.Min(t, l.burn - age) * (l.topSpeed - l.speed) / l.burn / now;
            speed.y -= 9.81f * l.drop * t;
            return speed;
        }

        // How long it takes to this distance, and how far it has fallen by then.
        internal static void Flight(LauncherInfo l, float distance, out float time, out float fall)
        {
            Vector3 at = Vector3.zero, speed = new Vector3(0f, 0f, l.speed);
            time = 0f;
            const float t = 0.005f;
            while (at.z < distance && time < 20f) { speed = Faster(l, speed, time, t); at += speed * t; time += t; }
            fall = -at.y;
        }

        // ---- how it sits

        public static void AfterFit(GunVisual __instance)
        {
            try
            {
                LauncherInfo l = Of(__instance.Gun);
                if (l == null) return;
                GunRig rig = __instance.Rig;
                GunInfo i = __instance.Gun.Info;
                PartData p = __instance.Gun.Part("Launcher");
                if (p != null)
                {
                    Put(rig, rig.muzzle, p.muzzle); Put(rig, rig.rearSight, p.rearSight); Put(rig, rig.frontSight, p.frontSight);
                    Put(rig, rig.rightHandTarget, p.rightHand);
                    if (PackGun.Has(p.rightHandTurn)) rig.rightHandTarget.rotation = rig.transform.rotation * Quaternion.Euler(PackGun.V(p.rightHandTurn));
                    if (PackGun.Has(p.foreEndGrip)) rig.foreEndGrip.position = rig.transform.TransformPoint(PackGun.V(p.foreEndGrip) + PackGun.V(p.leftHandOff, PackGun.V(i.leftHandOff, Vector3.zero)));
                    if (PackGun.Has(p.leftHandForward) && PackGun.Has(p.leftHandPalm)) rig.foreEndGrip.rotation = rig.transform.rotation * Quaternion.LookRotation(PackGun.V(p.leftHandForward), PackGun.V(p.leftHandPalm));
                    if (p.eyeRelief > 0f) rig.eyeRelief = p.eyeRelief;
                }
                rig.hipPosition = PackGun.V(l.hip, rig.hipPosition); rig.hipEuler = PackGun.V(l.hipTurn, rig.hipEuler);
                rig.reloadPosition = PackGun.V(l.reload, rig.reloadPosition); rig.reloadEuler = PackGun.V(l.reloadTurn, rig.reloadEuler);
                rig.sprintPosition = PackGun.V(l.sprint, rig.sprintPosition); rig.sprintEuler = PackGun.V(l.sprintTurn, rig.sprintEuler);
                if (l.openDegrees >= 0f) { rig.openEuler = new Vector3(l.openDegrees, 0f, 0f); if (l.openDegrees == 0f) rig.leverEuler = Vector3.zero; }
                if (l.shellScale > 0f) rig.shellScale = l.shellScale;
                if (!l.rocket && rig.shellScale > 0f) caseScale = rig.shellScale;
                if (PackGun.Has(l.chamber) && rig.chambers != null) foreach (Transform c in rig.chambers) Put(rig, c, l.chamber);     // one barrel
                LauncherRig r = __instance.GetComponent<LauncherRig>();
                if (r == null) { r = __instance.gameObject.AddComponent<LauncherRig>(); r.gun = __instance; }
                r.info = l;
                r.Anchors();
            }
            catch (Exception e) { Plugin.Once("fitting a launcher", e); }
        }

        static void Put(GunRig rig, Transform t, float[] at) { if (t != null && PackGun.Has(at)) t.position = rig.transform.TransformPoint(PackGun.V(at)); }

        public static void AfterDress(GunVisual __instance)
        {
            try
            {
                LauncherRig r = __instance.GetComponent<LauncherRig>();
                if (r == null || Of(__instance.Gun) == null) return;
                r.Collect(__instance.Gun.Info.id);
                // both launchers have a trigger of their own, and the game's trigger sits where the last one was made
                foreach (PackGun.Piece p in __instance.Gun.Shown())
                    if (__instance.Rig.trigger != null && (p.Part.Name == "Trigger" || p.Part.Name.StartsWith("Trigger_", StringComparison.Ordinal)))
                        __instance.Rig.trigger.localPosition = __instance.triggerRest = p.Part.Pivot;
            }
            catch (Exception e) { Plugin.Once("dressing a launcher", e); }
        }

        // the shop's bars: one shot that reaches far and wide
        public static void AfterMeasure(int gun, float[] into)
        {
            GunVisual g = Cards.Of(gun);
            LauncherInfo l = Explosives.On && g != null ? Of(g.Gun) : null;
            if (l == null || into == null || into.Length < 4) return;
            into[2] = l.rocket ? 1f : 0.7f; into[3] = Mathf.Clamp01(l.radius / 10f);
        }

        // ---- 40 mm grenades in the breech and in the hand look like what they are

        static bool Forty(ShellType type) { return (int)type == Ammo.Grenade40 || (int)type == Spent; }

        public static void AfterLook(ShellLook __instance, ShellType type)
        {
            try
            {
                Transform round = __instance.transform.Find("Round 40");
                MeshRenderer shell = __instance.GetComponent<MeshRenderer>();
                if (shell == null) return;
                if (round == null && Forty(type))
                {
                    GameObject go = PropModel.Make("grenade40", __instance.transform, __instance.gameObject.layer);
                    if (go != null)
                    {
                        go.name = "Round 40";
                        round = go.transform;
                        round.localScale = Vector3.one / caseScale;              // the game blows its shells up by this much, the model has its real size
                    }
                }
                bool on = round != null && Forty(type), whole = (int)type != Spent;
                if (on)
                {
                    bool any = false;
                    foreach (Transform t in round)
                    {
                        bool seen = whole || t.name.StartsWith("Case", StringComparison.Ordinal);
                        if (t.gameObject.activeSelf != seen) t.gameObject.SetActive(seen);
                        any |= seen;
                    }
                    on = any;                    // a model without a case of its own: the game's hull, blown up, will do
                }
                if (round != null && round.gameObject.activeSelf != on) round.gameObject.SetActive(on);
                shell.enabled = !on;
            }
            catch (Exception e) { Plugin.Once("the look of 40 mm grenades", e); }
        }

        // the game draws a black mouth on a fired hull, where a shotgun shell would end
        public static void AfterLookFired(ShellLook __instance, ShellType type)
        {
            Transform round = (int)type == Spent ? __instance.transform.Find("Round 40") : null, mouth = __instance.transform.Find("Open Mouth");
            if (mouth != null && round != null && round.gameObject.activeSelf) mouth.gameObject.SetActive(false);
        }

        // ---- a rocket is put into the tube by hand. The M79 breaks open, which the game does itself.

        const float ToPouch = 0.30f, Take = 0.16f, Bring = 0.50f, Push = 0.42f;

        static LauncherRig Of(ViewmodelAnimator v)
        {
            GunRig rig = (GunRig)rigField.GetValue(v);
            return rig != null ? rig.GetComponent<LauncherRig>() : null;
        }

        static float Seconds { get { return 0.28f + ToPouch + Take + Bring + Push + 0.14f + 0.40f; } }

        public static void AfterFullReloadTime(GunRig gun, ref float __result)
        {
            LauncherRig r = gun != null ? gun.GetComponent<LauncherRig>() : null;
            if (r != null && r.info != null && r.info.rocket && Explosives.On) __result = Seconds;
        }

        public static bool BeforeReload(SemiAutoShotgun __instance, ShellType type, ref IEnumerator __result)
        {
            if (!Explosives.On || (int)type != Ammo.Rocket) return true;
            GunVisual g = Cards.Of(__instance.EquippedSlot);
            LauncherRig r = g != null ? g.GetComponent<LauncherRig>() : null;
            if (r == null || r.info == null || !r.info.rocket || r.holder == null) return true;
            __result = Guarded(__instance, PutIn(__instance, g.Rig, r, type));
            return false;
        }

        // an error must never leave the player unable to shoot or aim
        static IEnumerator Guarded(SemiAutoShotgun gun, IEnumerator first)
        {
            yield return null;                   // so that the game knows the reload has begun
            Stack<IEnumerator> steps = new Stack<IEnumerator>();
            steps.Push(first);
            while (steps.Count > 0)
            {
                object step;
                try
                {
                    if (!steps.Peek().MoveNext()) { steps.Pop(); continue; }
                    step = steps.Peek().Current;
                    IEnumerator inner = step as IEnumerator;
                    if (inner != null) { steps.Push(inner); continue; }
                }
                catch (Exception e)
                {
                    Plugin.Once("loading a rocket", e);
                    gun.Interrupt();
                    yield break;
                }
                yield return step;
            }
        }

        static IEnumerator PutIn(SemiAutoShotgun gun, GunRig rig, LauncherRig r, ShellType type)
        {
            HunterLook look = (HunterLook)lookField.GetValue(gun);
            ViewmodelAnimator view = (ViewmodelAnimator)viewField.GetValue(gun);
            Transform pouch = (Transform)pouchField.GetValue(view);
            HunterProfile owner = Explosives.Me;
            r.Home();
            if (owner.GunShells >= gun.Capacity || owner.Pouch(type) <= 0) { reloadField.SetValue(gun, null); yield break; }
            look.AimBlocked = true;
            view.ReloadSpeed = HuntEconomy.Instance.ReloadSpeedOf(owner);
            float speed = Mathf.Max(0.1f, view.ReloadSpeed);
            r.Show(false);
            r.loading = true;
            yield return view.EnterReload();

            // down for a rocket
            yield return Hand(view, pouch, ToPouch / speed, 0.04f);
            r.inHand = true;
            r.Show(true);
            yield return new WaitForSeconds(Take / speed);
            // to the end of the tube
            yield return Hand(view, r.atExit, Bring / speed, 0.06f);
            r.inHand = false;
            startHand.Invoke(view, new object[] { r.onRocket, 0.05f, 0f });
            if (HuntAudio.Instance != null) play.Invoke(gun, new object[] { HuntAudio.Instance.ShellInsert, 0.5f });
            for (float t = 1f; t > 0f; t -= Time.deltaTime * speed / Push)
            {
                r.holder.localRotation = Quaternion.identity;
                r.holder.localPosition = r.Out * Mathf.SmoothStep(0f, 1f, t);
                yield return null;
            }
            r.holder.localPosition = Vector3.zero;
            r.holder.localRotation = Quaternion.identity;
            jolt.Invoke(view, new object[] { 0.7f });
            if (HuntAudio.Instance != null) play.Invoke(gun, new object[] { HuntAudio.Instance.BreakClose, 0.7f });
            owner.LoadShell(type);
            r.loading = false;
            yield return new WaitForSeconds(0.14f / speed);
            yield return view.ExitReload();
            look.AimBlocked = false;
            reloadField.SetValue(gun, null);
        }

        static IEnumerator Hand(ViewmodelAnimator view, Transform to, float seconds, float arc)
        {
            return (IEnumerator)moveHand.Invoke(view, new object[] { to, seconds, arc });
        }

        public static void PutBack(ViewmodelAnimator __instance)
        {
            LauncherRig r = Of(__instance);
            if (r != null) r.Home();
        }

        public static void AfterHand(ViewmodelAnimator __instance)
        {
            LauncherRig r = Of(__instance);
            if (r != null && r.inHand) r.Follow((Transform)handField.GetValue(__instance));
        }
    }
}
