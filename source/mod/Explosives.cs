using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // Rockets, 40 mm grenades, thrown grenades, smoke, and the dynamite crate that sells them. Only when playing alone.
    // This file is the bang itself. A blast hands out ordinary hits under one shot number of the game, so the money, the hit markers, the
    // multi-kills, the missions and the achievements are the game's own, as for one very good shot.
    public static class Explosives
    {
        static bool off;
        static ConfigEntry<bool> hurtsYou;
        static FieldInfo nextShotId, groundMask, gunPellets, shotFired, streakShots, streakId, streakTime, streakJudged, feats, featTime, featGun, featJudged;
        static Type feat, streak;
        static Func<Vector3, float, float, bool>[] others = new Func<Vector3, float, float, bool>[0];

        internal static SemiAutoShotgun Gun;     // the player's, of this map
        internal static HunterLook Look;
        static PelletSimulation sim;
        static Vector3 burstAt;                  // only while a blast hands out its hits
        static bool bursting;

        public static bool On { get { return !off && !Online.Plain; } }
        internal static HunterProfile Me { get { return HuntEconomy.Instance != null ? HuntEconomy.Instance.Player : null; } }

        public static void Install(Harmony h, ConfigFile config, string root)
        {
            try
            {
                Type gun = typeof(SemiAutoShotgun), pellets = typeof(PelletSimulation);
                hurtsYou = config.Bind("Explosives", "HurtYou", true, "Your own rockets and grenades hurt you when they go off too close.");
                nextShotId = Need(AccessTools.Field(pellets, "nextShotId"), "PelletSimulation.nextShotId");
                groundMask = Need(AccessTools.Field(pellets, "environmentMask"), "PelletSimulation.environmentMask");
                gunPellets = Need(AccessTools.Field(gun, "pellets"), "SemiAutoShotgun.pellets");
                shotFired = Need(AccessTools.Field(gun, "ShotFired"), "SemiAutoShotgun.ShotFired");
                streakShots = Need(AccessTools.Field(typeof(KillStreak), "shots"), "KillStreak.shots");
                streak = Need(AccessTools.Inner(typeof(KillStreak), "Shot"), "KillStreak.Shot");
                streakId = Need(AccessTools.Field(streak, "id"), "KillStreak.Shot.id");
                streakTime = Need(AccessTools.Field(streak, "time"), "KillStreak.Shot.time");
                streakJudged = Need(AccessTools.Field(streak, "judged"), "KillStreak.Shot.judged");
                feats = Need(AccessTools.Field(typeof(FeatTracker), "shots"), "FeatTracker.shots");
                feat = Need(AccessTools.Inner(typeof(FeatTracker), "Shot"), "FeatTracker.Shot");
                featTime = Need(AccessTools.Field(feat, "Time"), "FeatTracker.Shot.Time");
                featGun = Need(AccessTools.Field(feat, "Gun"), "FeatTracker.Shot.Gun");
                featJudged = Need(AccessTools.Field(feat, "Judged"), "FeatTracker.Shot.Judged");
                h.Patch(Need(AccessTools.Method(gun, "Start"), "SemiAutoShotgun.Start"), null, Mine("AfterStart"));
                h.Patch(Need(AccessTools.Method(typeof(HunterRagdoll), "PushFrom"), "HunterRagdoll.PushFrom"), Mine("BeforePush"));
                h.Patch(Need(AccessTools.Method(typeof(HuntHud), "OnKilled"), "HuntHud.OnKilled"), Mine("BeforeKilled"));
                h.Patch(Need(AccessTools.Method(typeof(HuntHud), "DrawDeath"), "HuntHud.DrawDeath"), Mine("BeforeDeath"));
                h.Patch(Need(AccessTools.Method(typeof(HuntHud), "AddKill"), "HuntHud.AddKill"), Mine("BeforeAddKill"));
                FindOthers();
            }
            catch (Exception e)
            {
                off = true;
                Plugin.Log.LogError("Rockets and grenades are switched off: " + e);
                return;
            }
            Try("The launchers", delegate { BoomLaunchers.Install(h); });
            Try("The thrown grenades", delegate { BoomGrenades.Install(h, config); });
            Try("The dynamite crate", delegate { BoomCrate.Install(h, config); });
        }

        static void Try(string what, Action install)
        {
            try { install(); }
            catch (Exception e) { Plugin.Log.LogError(what + " are switched off: " + e); }
        }

        static HarmonyMethod Mine(string name) { return new HarmonyMethod(typeof(Explosives).GetMethod(name)); }

        internal static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("the game no longer has " + name);
            return member;
        }

        // the birds and the props have things of their own that a blast can reach
        static void FindOthers()
        {
            List<Func<Vector3, float, float, bool>> found = new List<Func<Vector3, float, float, bool>>();
            foreach (Type t in new Type[] { typeof(Critters), typeof(Props) })
            {
                MethodInfo m = AccessTools.Method(t, "BlastHit", new Type[] { typeof(Vector3), typeof(float), typeof(float) });
                if (m != null && m.IsStatic && m.ReturnType == typeof(bool)) found.Add((Func<Vector3, float, float, bool>)Delegate.CreateDelegate(typeof(Func<Vector3, float, float, bool>), m));
            }
            others = found.ToArray();
        }

        // after Cards has made the guns of this map
        public static void AfterStart(SemiAutoShotgun __instance, HunterLook ___look)
        {
            try
            {
                Gun = __instance; Look = ___look;
                sim = gunPellets.GetValue(__instance) as PelletSimulation;
                Online.Listen();
                if (!On) { BoomCrate.Here = false; return; }
                BoomGrenades.Begin(__instance, ___look);
                BoomCrate.Build();
            }
            catch (Exception e) { Plugin.Once("rockets and grenades on this map", e); }
        }

        // ---- shot numbers

        static PelletSimulation Sim
        {
            get
            {
                if (sim == null) sim = UnityEngine.Object.FindFirstObjectByType<PelletSimulation>();
                return sim;
            }
        }

        // ground, water and everything that stands in the way of a pellet
        internal static int Ground { get { PelletSimulation s = Sim; return s != null ? ((LayerMask)groundMask.GetValue(s)).value : 19; } }

        static int NewShot()
        {
            PelletSimulation s = Sim;
            if (s == null) return -1;
            int id = (int)nextShotId.GetValue(s);
            nextShotId.SetValue(s, id + 1);
            return id;
        }

        // A grenade becomes a shot when it goes off. Everyone who counts shots is told, but not the flash at the gun's muzzle, and not the
        // feats: they would look at the gun in the hands, how it is held and where it points.
        internal static int CountGrenade()
        {
            int id = NewShot();
            Action<int> listeners = shotFired.GetValue(null) as Action<int>;
            if (id < 0 || listeners == null) return id;
            foreach (Delegate d in listeners.GetInvocationList())
                if (!(d.Target is ShotFlash) && !(d.Target is FeatTracker)) ((Action<int>)d)(id);
            if (Me != null) Me.CountShot();
            NewFeat(id, false);
            return id;
        }

        // What blows up because it was shot is no shot of its own that could miss, but several birds at once still count together.
        static int CountNothing()
        {
            int id = NewShot();
            IList shots = KillStreak.Instance != null ? streakShots.GetValue(KillStreak.Instance) as IList : null;
            if (id < 0 || shots == null) return id;
            object s = Activator.CreateInstance(streak, true);
            streakId.SetValue(s, id);
            streakTime.SetValue(s, Time.time);
            streakJudged.SetValue(s, true);
            shots.Add(s);
            NewFeat(id, true);
            return id;
        }

        static void NewFeat(int id, bool judged)
        {
            IDictionary shots = Feats();
            if (shots == null) return;
            object s = Activator.CreateInstance(feat);
            featTime.SetValue(s, Time.time);
            featGun.SetValue(s, -1);             // no gun
            featJudged.SetValue(s, judged);
            shots[id] = s;
        }

        static FeatTracker tracker;
        static IDictionary Feats()
        {
            if (tracker == null) tracker = UnityEngine.Object.FindFirstObjectByType<FeatTracker>();
            return tracker != null ? feats.GetValue(tracker) as IDictionary : null;
        }

        // The game calls a shot a miss after a second and a half. A rocket may still be in the air by then: its time starts where it lands.
        internal static void CountFrom(int id, float time)
        {
            KillStreak k = KillStreak.Instance;
            IList shots = k != null ? streakShots.GetValue(k) as IList : null;
            if (shots != null)
                for (int i = shots.Count - 1; i >= 0; i--)
                    if ((int)streakId.GetValue(shots[i]) == id) { streakTime.SetValue(shots[i], time); break; }
            IDictionary d = Feats();
            if (d == null || !d.Contains(id)) return;
            object s = d[id];
            featTime.SetValue(s, time);
            d[id] = s;
        }

        // ---- the blast

        // For the others: a balloon, a UFO. Kills are the player's.
        public static void Blast(Vector3 at, float radius, float power)
        {
            if (!On || radius <= 0f || power <= 0f) return;
            try
            {
                if (bursting) BoomWorld.Get().Later(at, radius, power);         // one thing sets off the next
                else Detonate(at, radius, power, CountNothing());
            }
            catch (Exception e) { Plugin.Once("blast", e); }
        }

        // How much of the blast arrives: all of it in the middle, nothing at the edge.
        internal static float Share(float distance, float radius)
        {
            float d = distance / radius;
            return d >= 1f ? 0f : 1f - d * d;
        }

        const float HunterJoules = 150f, BossJoules = 4000f;   // at power 1, in the middle. A hunter falls at 100 J, a shell on a boss is about 2000 J

        internal static void Detonate(Vector3 at, float radius, float power, int id)
        {
            float deep;
            bool water = Wet(at, out deep), under = water && deep > 0.2f;
            Pond pond = Pond.Instance;
            Vector3 from = at + Vector3.up * (under ? deep + 0.2f : 0.35f);      // looking over the grass and out of the water
            BoomWorld.Get().Bang(at, radius, power, water, deep);
            Online.Blew(id, at, radius, power);

            HunterProfile me = Me;
            bursting = true;
            burstAt = at;
            try
            {
                float dry = under ? 0.45f : 1f;                                  // water takes the force out of it, except for who swims in it
                int hit = 0;
                List<Duck> all = Duck.Active;
                for (int i = 0; i < all.Count; i++)
                {
                    Duck d = all[i];
                    if (d == null) continue;
                    Vector3 to = d.transform.position - at;
                    float far = to.magnitude;
                    if (far > radius) continue;
                    if (d.CurrentState == Duck.State.Dead)
                    {
                        // one that floats would count as falling again
                        if (pond == null || !pond.Contains(d.transform.position)) d.Blown(at, radius);
                        continue;
                    }
                    float share = Share(far, radius) * (d.CurrentState == Duck.State.Swimming ? 1f : dry);
                    if (Behind(from, d.transform.position)) share *= 0.35f;
                    int strikes = Mathf.RoundToInt(share * power * 10f);          // a duck falls at 2, a goose at 4
                    if (strikes < 1 || me == null || id < 0) continue;
                    Vector3 way = (to.sqrMagnitude > 0.01f ? to.normalized : Vector3.up) + Vector3.up * 0.45f;
                    d.RegisterPelletHit(d.transform.position, way.normalized * Mathf.Lerp(170f, 370f, share), DuckHitZone.Body, 30f + 120f * share, me, id, strikes);
                    hit++;
                }

                EagleBoss eagle = EagleBoss.Instance;
                if (eagle != null && eagle.Hittable && me != null && id >= 0)
                {
                    float share = Share(Mathf.Max(0f, Vector3.Distance(eagle.Middle, at) - 1.5f), radius) * dry;
                    if (share > 0.05f) eagle.RegisterPelletHit(me, id, eagle.Middle, BossJoules * power * share, false);
                }
                Fox fox = Fox.Instance;
                if (fox != null && fox.Hittable && me != null && id >= 0)
                {
                    float share = Share(Mathf.Max(0f, Vector3.Distance(fox.Middle, at) - 0.4f), radius) * dry;
                    if (Behind(from, fox.Middle)) share *= 0.35f;
                    if (share > 0.05f) fox.RegisterPelletHit(me, id, fox.Middle, BossJoules * power * share, 4);
                }
                Hunters(at, from, radius, power * dry, me);
                Clays(at, radius, me);
                foreach (Func<Vector3, float, float, bool> other in others)
                {
                    try { other(at, radius, power); }
                    catch (Exception e) { Plugin.Once("blast on birds or props", e); }
                }
            }
            finally { bursting = false; }
            Duck.NotifyShot(at);                 // everyone else has heard it
        }

        // Above or in the pond, and how far under the water.
        static bool Wet(Vector3 at, out float deep)
        {
            deep = 0f;
            Pond pond = Pond.Instance;
            if (pond == null || !pond.Contains(at)) return false;
            deep = pond.SurfaceHeight(at) - at.y;
            return deep >= -2f;
        }

        // A blast of another hunter. What it hit is his PC's affair; here it is seen and heard, and the birds of the one who hosts hear it too.
        internal static void Show(Vector3 at, float radius, float power)
        {
            if (off) return;
            float deep;
            bool water = Wet(at, out deep);
            BoomWorld.Get().Bang(at, radius, power, water, deep);
            Duck.NotifyShot(at);
        }

        // Is there a hill or a wall in between?
        static bool Behind(Vector3 from, Vector3 to)
        {
            Vector3 way = to - from;
            float far = way.magnitude;
            return far > 0.8f && Physics.Raycast(from, way / far, far - 0.6f, Ground & ~(1 << 4), QueryTriggerInteraction.Ignore);
        }

        static readonly List<HunterHealth> near = new List<HunterHealth>();
        static void Hunters(Vector3 at, Vector3 from, float radius, float power, HunterProfile me)
        {
            if (TrainingDuel.LocalInDuel) return;
            near.Clear();
            near.AddRange(HunterHealth.All);     // who falls leaves the list
            bool others = false;
            foreach (HunterHealth v in near)
            {
                if (v == null || v.IsDead) continue;
                bool mine = v == HunterHealth.Player;
                if (mine ? !hurtsYou.Value : !HuntSettings.FriendlyFire) continue;
                Vector3 chest = v.transform.position + Vector3.up * 0.9f;
                float share = Share(Vector3.Distance(chest, at), radius);
                if (share <= 0f) continue;
                if (Behind(from, chest)) share *= 0.35f;
                float joules = HunterJoules * power * share;
                if (!mine) others = true;
                v.RegisterPelletHit(joules, me);
                if (!mine || v.IsDead || v.Protected) continue;
                // a near miss still shoves
                HunterMovement m = v.GetComponent<HunterMovement>();
                Vector3 away = chest - at;
                away.y = 0f;
                if (m != null && m.Seat == null && share > 0.15f) m.Push((away.sqrMagnitude > 0.01f ? away.normalized : Vector3.forward) * 6f * share + Vector3.up * 3f * share);
            }
            // friends online are told how hard it hit them, as the game does it with shot
            if (HuntSettings.FriendlyFire)
                foreach (NetHunter f in NetHunter.All)
                {
                    if (f == null || f.IsOwner || f.IsDead) continue;
                    Vector3 chest = f.transform.position + Vector3.up * 0.9f;
                    float share = Share(Vector3.Distance(chest, at), radius);
                    if (share <= 0f) continue;
                    if (Behind(from, chest)) share *= 0.35f;
                    others = true;
                    f.SendPelletHit(HunterJoules * power * share);
                }
            if (others) HunterHealth.StruckHunter(me);                           // who attacks is no longer protected himself
        }

        static void Clays(Vector3 at, float radius, HunterProfile me)
        {
            foreach (RangeClays.Disc c in RangeClays.Flying()) if (Vector3.Distance(c.At, at) < radius) TrainingRange.Instance.RegisterHit(c.Clay, me);
        }

        // ---- a hunter who was blown up

        public static bool BeforePush(Vector3 victim, ref Vector3 __result)
        {
            if (!bursting) return true;
            __result = HunterRagdoll.Blast(burstAt, victim);
            return false;
        }

        static bool OwnFault(HunterHealth v) { return v != null && v == HunterHealth.Player && v.KilledBy != null && v.KilledBy == v.Profile; }

        // "You shot You" is no news
        public static bool BeforeKilled(HunterHealth victim) { return !OwnFault(victim); }

        // a friend online who did it to himself
        public static bool BeforeAddKill(string shooter, string victim)
        {
            if (shooter != victim) return true;
            HuntHud.Notice(Loc.F("{0} got blown up", victim));
            return false;
        }

        // the game's own death screen with another text: "YOU WERE SHOT by yourself" would puzzle people
        public static bool BeforeDeath(HunterHealth me, float u)
        {
            if (!OwnFault(me)) return true;
            HudStyle.Box(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.35f, 0f, 0f, 0.16f), 0f, 0f);
            float y = EagleHud.Under(Screen.height * 0.08f, u);
            HudStyle.Text(new Rect(0f, y, Screen.width, 80f * u), Loc.T("YOU BLEW YOURSELF UP"), 72f, HudStyle.White, TextAnchor.MiddleCenter);
            HudStyle.Text(new Rect(0f, y + 84f * u, Screen.width, 50f * u), Loc.T("Next time keep your distance"), 38f, HudStyle.Gold, TextAnchor.MiddleCenter);
            int left = Mathf.Max(0, Mathf.CeilToInt(me.RespawnTime - Time.time));
            HudStyle.Text(new Rect(0f, y + 150f * u, Screen.width, 44f * u), Loc.F("Getting up in {0}", left), 30f, HudStyle.White, TextAnchor.MiddleCenter);
            return false;
        }
    }
}
