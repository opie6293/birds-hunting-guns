using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // gun.json "bullet": what the gun fires when single bullets are switched on. Guns without it always fire shot.
    [Serializable]
    public class BulletInfo
    {
        public bool rifle;                       // fires bullets unless they are switched off; false: a handgun, which fires them only when asked for
        public bool always;                      // a crossbow has nothing else to fire
        public float fly = 1f;                   // seconds until it is out of reach of every bird
        public float grams, speed;               // weight and muzzle velocity (m/s); together they are the energy
        public float drag;                       // mm: a round ball of the same weight and this thickness slows down as much as the bullet
        public float spread;                     // the gun's own scatter, thousandths of the distance (one sigma)
        public float radius;                     // metres: passing a bird this near is still a hit
        public float help = 18f;                 // and this much more for every metre of distance (thousandths): shot spreads on its way, a single bullet does not
        public int hits = 2;                     // how many ordinary pellets one body hit counts for (a duck falls to 2, a goose to 4)
        public float zero = 35f;                 // the sights are right at this distance (m)
        public float power = 1f;                 // energy on bosses compared with the real one
    }

    public enum BulletGuns { Off, Rifles, RiflesAndPistols }

    // Rifles and pistols fire one bullet instead of a cloud of shot. It is an ordinary pellet of the game, only heavy and fast,
    // so hits, falls, hit markers, statistics and achievements are the game's own.
    public static class Bullets
    {
        class GunFile { public BulletInfo bullet = null; }
        struct Flying { public int Id; public Vector3 From; public float Radius, Help, Fired, Until; public bool Silent; }
        struct Path { public Vector3 A, B, From; public float Radius, Help, Late; public bool Silent; }

        public static ConfigEntry<BulletGuns> On;
        static ConfigEntry<float> help;
        static readonly Dictionary<PackGun, BulletInfo> bullets = new Dictionary<PackGun, BulletInfo>();
        static readonly List<Flying> flying = new List<Flying>();
        static readonly List<Path> paths = new List<Path>();        // where our bullets go in this frame
        static PelletSimulation sim;
        static SemiAutoShotgun shooter;                             // only while one of these guns fires a bullet
        static GunVisual gun;
        static HunterLook look;
        static int pathsFrame = -1;
        static bool looking, burst, listening;
        static int landing = -1;                                    // the silent bolt that has just struck something

        public static void Install(Harmony h) { Install(h, null); }

        // Call after GunCatalog.Load.
        public static void Install(Harmony h, ConfigFile config)
        {
            try
            {
                if (On == null)
                {
                    if (config == null) config = Chainloader.ManagerObject.GetComponent<Plugin>().Config;
                    On = config.Bind("Guns", "SingleBullets", BulletGuns.Rifles, "Which of the new guns fire one bullet instead of a cloud of shot: harder to hit with, and one hit brings a bird down. Shotguns always use shot.");
                }
                if (help == null && config != null)
                    help = config.Bind("Guns", "AimHelp", 1f, new ConfigDescription("How near a single bullet or a rocket has to pass something that flies. 1: about as easy to hit with as the game's shotguns. 0: it has to touch. 2: twice as easy.", new AcceptableValueRange<float>(0f, 3f)));
                foreach (PackGun g in GunCatalog.Packs)
                {
                    try
                    {
                        BulletInfo b = Json.Read<GunFile>(System.IO.Path.Combine(g.Folder, "gun.json")).bullet;
                        if (b != null && b.grams > 0f && b.speed > 0f && b.drag > 0f && b.zero > 0f) bullets[g] = b;
                    }
                    catch (Exception e) { Plugin.Log.LogError("The bullet of the " + g.Info.name + " left out: " + e.Message); }
                }
                if (bullets.Count == 0) return;
                h.Patch(Need(AccessTools.Method(typeof(SemiAutoShotgun), "Fire"), "Fire"), Mine("BeforeFire"), null, null, Mine("AfterFire"), null);
                h.Patch(Need(AccessTools.Method(typeof(PelletSimulation), "FireShell"), "FireShell"), Mine("BeforeShell"), Mine("AfterShell"));
                h.Patch(Need(AccessTools.Method(typeof(PelletSimulation), "AddToShot"), "AddToShot"), Mine("BeforeAddToShot"));
                h.Patch(Need(AccessTools.Method(typeof(Duck), "TryHit"), "Duck.TryHit"), null, Mine("AfterTryHit"));
                h.Patch(Need(AccessTools.Method(typeof(TrainingRange), "TryHit"), "TrainingRange.TryHit"), null, Mine("AfterClay"));
                h.Patch(Need(AccessTools.Method(typeof(HuntEffects), "EmitImpact"), "EmitImpact"), null, Mine("AfterImpact"));
                h.Patch(Need(AccessTools.Method(typeof(HuntEffects), "EmitWaterImpact"), "EmitWaterImpact"), null, Mine("AfterWaterImpact"));
                h.Patch(Need(AccessTools.Method(typeof(GunShop), "Measure"), "GunShop.Measure"), null, Mine("AfterMeasure"));
            }
            catch (Exception e)
            {
                bullets.Clear();                 // whatever is hooked by now does nothing
                Plugin.Log.LogError("Single bullets are switched off, all guns fire shot: " + e);
            }
        }

        static HarmonyMethod Mine(string name) { return new HarmonyMethod(typeof(Bullets).GetMethod(name)); }

        static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("the game no longer has " + name);
            return member;
        }

        internal static float Help { get { return help != null ? Mathf.Clamp(help.Value, 0f, 3f) : 1f; } }

        // The bullet this gun fires now, or null: it fires shot.
        public static BulletInfo Of(GunVisual g)
        {
            BulletInfo b;
            if (ReferenceEquals(g, null) || On == null || Online.Plain || !bullets.TryGetValue(g.Gun, out b)) return null;
            if (b.always) return b;
            if (On.Value == BulletGuns.Off) return null;
            return b.rifle || On.Value == BulletGuns.RiflesAndPistols ? b : null;
        }

        // ---- the shot

        public static void BeforeFire(SemiAutoShotgun __instance, HunterLook ___look)
        {
            look = ___look;
            GunVisual g = Cards.Of(__instance.EquippedSlot);
            bool ours = Of(g) != null;
            shooter = ours ? __instance : null;
            gun = ours ? g : null;
        }

        public static void AfterFire() { shooter = null; gun = null; }

        // What the kind of shell loaded means for the bullet: speed, energy, hit radius, body hits. A rifle round arrives here as Standard (see Ammo.AfterFireShell).
        static void Loaded(ShellType type, out float speed, out float power, out float radius, out float hits)
        {
            speed = power = radius = hits = 1f;                                                           // red: the bullet as it is
            if (type == ShellType.Magnum) { speed = 1.08f; power = 1.25f; hits = 1.5f; }                 // black: faster and harder
            else if (type == ShellType.SuperMagnum) { speed = 1.15f; power = 1.6f; hits = 2f; }          // gold: the hardest
            else if (type == ShellType.Quail) { speed = 0.9f; power = 0.5f; radius = 1.5f; hits = 0.5f; } // blue: a soft round, easier to hit with, weak on big prey
        }

        public static void BeforeShell(PelletSimulation __instance, Vector3 muzzle, ref Vector3 direction, ref int count, ref float muzzleVelocity, ref float velocitySpread,
            ref float spreadRadians, ref float pelletMass, ref float pelletDiameter, ref float power, ref int strikes, ref float carry, out float __state)
        {
            __state = -1f;
            if (shooter == null || gun == null) return;
            try
            {
                BulletInfo b = Of(gun);
                if (b == null) return;
                float faster, harder, wider, more;
                Loaded(shooter.LastFired, out faster, out harder, out wider, out more);
                float mass = b.grams * 0.001f, across = b.drag * 0.001f, speed = b.speed * faster;
                // the game aims for the drop of shot at 35 m: the same sum for the bullet
                GunRig rig = gun.Rig;
                float t = __instance.FlightTime(b.zero, speed, mass, across);
                // At rest the sights point at the middle of the view. The kick of the last shot throws the gun up, in full auto for good: a cloud of shot forgives that,
                // a single bullet does not. So the bullet goes where the hunter looks, and only a little of the kick is left.
                Vector3 line = (rig.frontSight.position - rig.rearSight.position).normalized, from = rig.rearSight.position;
                if (look != null && look.WorldCamera != null)
                {
                    Transform eye = look.WorldCamera.transform;
                    line = Vector3.Slerp(eye.forward, line, 0.2f); from = eye.position;
                }
                Vector3 way = from + line * b.zero + Vector3.up * (0.5f * -Physics.gravity.y * t * t) - muzzle;
                if (way.sqrMagnitude < 1f) return;
                if (!listening) { PelletSimulation.PlayerPelletStruck += OnStruck; listening = true; }
                direction = way.normalized;
                count = 1;
                muzzleVelocity = speed; velocitySpread = 0.008f;
                spreadRadians = b.spread * 0.001f / PelletSimulation.SpreadScale;
                pelletMass = mass; pelletDiameter = across;
                power = b.power * harder; carry = 10f;                                                    // a bullet loses its force by slowing down, not by thinning out
                strikes = Mathf.Max(2, Mathf.RoundToInt(b.hits * more));        // 2 bring down a duck: a bullet through the body never just wounds one
                __state = Mathf.Max(0f, b.radius * wider);
            }
            catch (Exception e) { Plugin.Once("bullet", e); }
        }

        public static void AfterShell(PelletSimulation __instance, int __result, Vector3 muzzle, Vector3 direction, float __state)
        {
            if (__state < 0f) return;
            if (!ReferenceEquals(sim, __instance)) { sim = __instance; flying.Clear(); }                  // a new map counts its shots from 1 again
            for (int i = flying.Count - 1; i >= 0; i--) if (Landed(flying[i])) flying.RemoveAt(i);        // full auto: no garbage, and never more than a second of rounds
            Flying f = new Flying();
            BulletInfo b = gun != null ? Of(gun) : null;
            f.Id = __result; f.Radius = __state; f.Until = Time.time + (b != null ? b.fly : 1f);          // by then it is out of reach of every bird
            f.Silent = gun != null && gun.Gun.Info.silent;
            f.From = muzzle; f.Fired = Time.time; f.Help = b != null ? Mathf.Max(0f, b.help) * 0.001f * Help : 0f;
            flying.Add(f);
            if (!f.Silent) return;
            try { FlyingBolt.Launch(__result, gun, muzzle, direction); }
            catch (Exception e) { Plugin.Once("flying bolt", e); }
        }

        // does this stretch of a pellet's way belong to a crossbow bolt?
        public static bool Silent(Vector3 a)
        {
            if (paths.Count == 0 || pathsFrame != Time.frameCount) return false;
            for (int i = 0; i < paths.Count; i++) if (paths[i].Silent && paths[i].A == a) return true;
            return false;
        }

        static bool Landed(Flying f) { return Time.time > f.Until; }

        // ---- the hit radius: the game's own test is a thin line, which only a cloud of pellets can hit with

        public static void BeforeAddToShot(PelletSimulation __instance, int id, Vector3 a, Vector3 b)
        {
            if (flying.Count == 0 || !ReferenceEquals(sim, __instance)) return;
            if (pathsFrame != Time.frameCount) { pathsFrame = Time.frameCount; paths.Clear(); }
            foreach (Flying f in flying)
            {
                if (f.Id != id || f.Radius + f.Help <= 0f || Landed(f)) continue;
                Path p = new Path();
                p.A = a; p.B = b; p.From = f.From; p.Radius = f.Radius; p.Help = f.Help; p.Late = (Time.time - f.Fired) * Mathf.Clamp01(0.5f * Help); p.Silent = f.Silent;
                paths.Add(p);
                if (f.Silent) FlyingBolt.Fly(id, a, b);
            }
        }

        public static void AfterTryHit(Vector3 a, Vector3 b, List<Duck.NearBird> near, ref Duck hitDuck, ref Vector3 point, ref float t, ref DuckHitZone zone, ref bool __result)
        {
            if (__result || looking || paths.Count == 0 || near.Count == 0 || pathsFrame != Time.frameCount) return;
            Path mine;
            Vector3 way = b - a;
            if (!Ours(a, b, out mine) || way.sqrMagnitude < 1E-06f) return;
            float radius = mine.Radius;
            looking = true;
            try
            {
                Vector3 side = Vector3.Cross(way, Mathf.Abs(way.normalized.y) > 0.9f ? Vector3.right : Vector3.up).normalized, over = Vector3.Cross(way, side).normalized;
                // the same test again on lines around the first: half the radius out, then all of it
                for (int ring = 1; ring <= 2 && !__result; ring++)
                    for (int i = 0; i < 8; i++)
                    {
                        float angle = i * Mathf.PI / 4f;
                        Vector3 off = (side * Mathf.Cos(angle) + over * Mathf.Sin(angle)) * (radius * 0.5f * ring);
                        Duck d; Vector3 at; float s; DuckHitZone z;
                        if (!Duck.TryHit(a + off, b + off, near, out d, out at, out s, out z) || __result && s >= t) continue;
                        __result = true; hitDuck = d; point = at; t = s; zone = z;
                    }
                if (!__result && mine.Help > 0f) Passing(a, b, near, mine, ref hitDuck, ref point, ref t, ref zone, ref __result);
            }
            catch (Exception e) { Plugin.Once("bullet hit", e); }
            finally { looking = false; }
        }

        // is this stretch of a pellet's way one of our bullets?
        static bool Ours(Vector3 a, Vector3 b, out Path mine)
        {
            for (int i = 0; i < paths.Count; i++) if (paths[i].A == a && paths[i].B == b) { mine = paths[i]; return true; }
            mine = new Path();
            return false;
        }

        // Where something that moves from "was" to "at" in this frame is passed nearest: 0 to 1 along the way, or more than 1: later than that.
        // Who points right at a clay shoots behind it, for it flies on while the bullet is on its way. Half of that is forgiven: "late" seconds of its flight.
        static float Nearest(Vector3 a, Vector3 b, Vector3 was, Vector3 at, Vector3 speed, float late, out float miss)
        {
            Vector3 from = a - was, go = b - at - from;
            float long2 = go.sqrMagnitude, k = long2 > 1E-09f ? -Vector3.Dot(from, go) / long2 : 0f;
            Vector3 off = from + go * Mathf.Clamp01(k), tail = speed * -late;
            if (tail.sqrMagnitude > 1E-06f) off -= tail * Mathf.Clamp01(Vector3.Dot(off, tail) / tail.sqrMagnitude);
            miss = off.magnitude;
            return k;
        }

        const float Body = 0.15f;                // of a bird, from its middle

        // A bullet that touched nothing, but came as near as the edge of a cloud of shot would have been. What sits still needs less help.
        static void Passing(Vector3 a, Vector3 b, List<Duck.NearBird> near, Path mine, ref Duck hitDuck, ref Vector3 point, ref float t, ref DuckHitZone zone, ref bool hit)
        {
            float best = 1f;
            for (int i = 0; i < near.Count; i++)
            {
                Duck d = near[i].duck;
                if (d == null || d.CurrentState == Duck.State.Dead) continue;
                float miss, k = Nearest(a, b, near[i].position - near[i].delta, near[i].position, d.Velocity, mine.Late, out miss);
                if (k >= 1f) continue;           // still coming nearer: the next frame knows better
                bool flies = d.CurrentState == Duck.State.Flying || d.CurrentState == Duck.State.Landing;
                float share = miss / (Body + mine.Radius + mine.Help * (flies ? 1f : 0.4f) * (near[i].position - mine.From).magnitude);
                if (share >= best) continue;
                best = share;
                hit = true; hitDuck = d; point = near[i].position; t = Mathf.Clamp01(k); zone = DuckHitZone.Body;
            }
        }

        public static void AfterClay(Vector3 a, Vector3 b, ref object clay, ref Vector3 point, ref float t, ref bool __result)
        {
            if (__result || paths.Count == 0 || pathsFrame != Time.frameCount) return;
            Path mine;
            if (!Ours(a, b, out mine)) return;
            try
            {
                float best = 1f;
                List<RangeClays.Disc> all = RangeClays.Flying();
                for (int i = 0; i < all.Count; i++)
                {
                    float miss, k = Nearest(a, b, all[i].Was, all[i].At, all[i].Speed, mine.Late, out miss);
                    if (k >= 1f) continue;
                    float share = miss / (all[i].Radius + mine.Radius + mine.Help * (all[i].At - mine.From).magnitude);
                    if (share >= best) continue;
                    best = share;
                    __result = true; clay = all[i].Clay; point = all[i].At; t = Mathf.Clamp01(k);
                }
            }
            catch (Exception e) { Plugin.Once("bullet on a clay", e); }
        }

        // ---- one bullet throws up more dust than one pellet, so a miss can be seen

        static void OnStruck(int shotId, byte kind)
        {
            burst = false;
            landing = -1;
            foreach (Flying f in flying)
            {
                if (f.Id != shotId || Landed(f)) continue;
                if (f.Silent) landing = shotId; else burst = true;
            }
        }

        public static void AfterImpact(HuntEffects __instance, Vector3 point, Vector3 normal, bool ground)
        {
            if (landing >= 0) { FlyingBolt.Land(landing, point, true); landing = -1; }
            if (!burst) return;
            burst = false;
            for (int i = 0; i < 4; i++) __instance.EmitImpact(point + UnityEngine.Random.insideUnitSphere * 0.06f, normal, ground);
        }

        public static void AfterWaterImpact(HuntEffects __instance, Vector3 point)
        {
            if (landing >= 0) { FlyingBolt.Land(landing, point, false); landing = -1; }
            if (!burst) return;
            burst = false;
            for (int i = 0; i < 2; i++) __instance.EmitWaterImpact(point);
        }

        // ---- the gun shop's bars: full range, next to no spread

        public static void AfterMeasure(int gun, float[] into)
        {
            if (into == null || into.Length < 4 || Of(Cards.Of(gun)) == null) return;
            into[2] = 1f; into[3] = 0.03f;
        }
    }
}
