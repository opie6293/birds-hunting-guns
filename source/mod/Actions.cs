using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // Lever, bolt, revolver, spinning barrels, crossbow and muzzle-loader: what the game's own three actions cannot do.
    // The game keeps its say in when a gun may fire, what is in it and what a reload costs; here is only how it is done and how long it takes.
    // With plain guns online (see Online) the hands do the same, but no gun is faster or slower than the game's gun it is built on.
    public static class Actions
    {
        static FieldInfo spentField, smokeField, sparksField, weaponField, aimField;
        static MethodInfo cancelReload;
        static ConfigEntry<bool> heavy;
        static bool off;

        static GunRig seen;                      // the gun asked for last, and what was found on it
        static ActionRig found;
        static GunVisual held, firing;           // in the hands; firing: only while it fires
        static SemiAutoShotgun owner, shooter;
        static int puffs;

        public static void Install(Harmony h, ConfigFile config, string root)
        {
            heavy = config.Bind("Guns", "HeavyGunsSlow", true, "The Barrett M82 and the M134 minigun slow you down while you carry them in your hands.");
            Type view = typeof(ViewmodelAnimator), gun = typeof(SemiAutoShotgun), pellets = typeof(PelletSimulation);
            spentField = Need(AccessTools.Field(gun, "spent"), "SemiAutoShotgun.spent");
            smokeField = Need(AccessTools.Field(gun, "muzzleSmoke"), "SemiAutoShotgun.muzzleSmoke");
            sparksField = Need(AccessTools.Field(pellets, "showSparks"), "PelletSimulation.showSparks");
            weaponField = Need(AccessTools.Field(view, "weapon"), "ViewmodelAnimator.weapon");
            aimField = Need(AccessTools.Field(view, "aimBlend"), "ViewmodelAnimator.aimBlend");
            cancelReload = Need(AccessTools.Method(gun, "CancelReload"), "SemiAutoShotgun.CancelReload");

            h.Patch(Need(AccessTools.Method(typeof(GunRig), "SetAction"), "GunRig.SetAction"), null, Mine("AfterSetAction"));
            h.Patch(Need(AccessTools.Method(view, "UpdateAction"), "ViewmodelAnimator.UpdateAction"), null, Mine("AfterUpdateAction"));
            h.Patch(Need(AccessTools.Method(view, "UpdateLeftHand"), "ViewmodelAnimator.UpdateLeftHand"), null, Mine("AfterLeftHand"));
            h.Patch(Need(AccessTools.Method(view, "Rack"), "ViewmodelAnimator.Rack"), Mine("BeforeRack"));
            h.Patch(Need(AccessTools.PropertyGetter(view, "RackTime"), "ViewmodelAnimator.RackTime"), null, Mine("AfterRackTime"));
            h.Patch(Need(AccessTools.Method(view, "FullReloadTime"), "ViewmodelAnimator.FullReloadTime"), null, Mine("AfterFullReloadTime"));
            h.Patch(Need(AccessTools.Method(view, "CancelReload"), "ViewmodelAnimator.CancelReload"), null, Mine("AfterCancel"));
            h.Patch(Need(AccessTools.Method(view, "SetRig"), "ViewmodelAnimator.SetRig"), null, Mine("AfterRig"));
            h.Patch(Need(AccessTools.Method(view, "Fire"), "ViewmodelAnimator.Fire"), null, Mine("AfterKick"));
            h.Patch(Need(AccessTools.Method(view, "PullTrigger"), "ViewmodelAnimator.PullTrigger"), null, Mine("AfterTrigger"));
            h.Patch(Need(AccessTools.Method(gun, "SecondsBetweenShots"), "SemiAutoShotgun.SecondsBetweenShots"), null, Mine("AfterSecondsBetween"));
            h.Patch(Need(AccessTools.Method(gun, "Reload"), "SemiAutoShotgun.Reload"), Mine("BeforeReload"));
            h.Patch(Need(AccessTools.Method(gun, "TryFire"), "SemiAutoShotgun.TryFire"), Mine("BeforeTryFire"));
            h.Patch(Need(AccessTools.Method(gun, "Fire"), "SemiAutoShotgun.Fire"), Mine("BeforeFire"), null, null, Mine("AfterFire"), null);
            h.Patch(Need(AccessTools.Method(gun, "CountForSmoke"), "SemiAutoShotgun.CountForSmoke"), Mine("UnlessSilent"));
            h.Patch(Need(AccessTools.Method(typeof(ShotFlash), "OnShot"), "ShotFlash.OnShot"), Mine("BeforeScreenFlash"));
            h.Patch(Need(AccessTools.Method(typeof(HuntAudio), "GunshotOf"), "HuntAudio.GunshotOf"), null, Mine("AfterGunshot"));
            h.Patch(Need(AccessTools.Method(pellets, "FireShell"), "PelletSimulation.FireShell"), Mine("BeforeShell"), null, null, Mine("AfterShell"), null);
            h.Patch(Need(AccessTools.Method(typeof(Duck), "NotifyShot"), "Duck.NotifyShot"), Mine("UnlessSilent"));
            h.Patch(Need(AccessTools.Method(typeof(NetHunter), "OnLocalShot"), "NetHunter.OnLocalShot"), Mine("BeforeTelling"));
            h.Patch(Need(AccessTools.Method(typeof(Duck), "PelletNear"), "Duck.PelletNear"), Mine("BeforeNear"));
            h.Patch(Need(AccessTools.PropertyGetter(typeof(HunterMovement), "SpeedMultiplier"), "HunterMovement.SpeedMultiplier"), null, Mine("AfterSpeed"));
        }

        static HarmonyMethod Mine(string name) { return new HarmonyMethod(typeof(Actions).GetMethod(name)); }

        static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("the game no longer has " + name);
            return member;
        }

        // From here on these guns work like the guns they are built on.
        static void Fail(Exception e)
        {
            if (off) return;
            off = true;
            Plugin.Once("lever, bolt and the like", e);
            try { if (found != null) found.Tidy(); } catch (Exception again) { Plugin.Once("lever, bolt and the like, putting back", again); }
        }

        static ActionRig Of(GunRig rig)
        {
            if (!ReferenceEquals(rig, seen)) { seen = rig; found = rig != null ? rig.GetComponent<ActionRig>() : null; }
            return off ? null : found;
        }

        // a gun was asked about before it had its ActionRig
        public static void Forget() { seen = null; }

        public static GunInfo InfoOf(string id)
        {
            foreach (PackGun p in GunCatalog.Packs) if (p.Info.id == id) return p.Info;
            return null;
        }

        public static SemiAutoShotgun GunOf(ViewmodelAnimator view)
        {
            if (owner == null || !ReferenceEquals(MagazineReload.viewField.GetValue(owner), view))
            {
                owner = null;
                foreach (SemiAutoShotgun g in UnityEngine.Object.FindObjectsByType<SemiAutoShotgun>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (ReferenceEquals(MagazineReload.viewField.GetValue(g), view)) owner = g;
            }
            return owner;
        }

        public static Transform WeaponOf(ViewmodelAnimator view) { return weaponField.GetValue(view) as Transform; }
        public static float AimOf(ViewmodelAnimator view) { return (float)aimField.GetValue(view); }

        static bool Alone { get { return !Online.Plain; } }

        // ---- every picture

        public static void AfterSetAction(GunRig __instance, float amount)
        {
            ActionRig a = Of(__instance);
            if (a == null) return;
            try { a.Show(amount); } catch (Exception e) { Fail(e); }
        }

        public static void AfterUpdateAction(ViewmodelAnimator __instance, float dt)
        {
            ActionRig a = Of(__instance.Rig);
            if (a == null) return;
            try { a.Tick(__instance, dt); } catch (Exception e) { Fail(e); }
        }

        public static void AfterLeftHand(ViewmodelAnimator __instance)
        {
            ActionRig a = Of(__instance.Rig);
            if (a != null) a.Follow((Transform)MagazineReload.handField.GetValue(__instance));
        }

        public static void AfterCancel(ViewmodelAnimator __instance) { ActionRig a = Of(__instance.Rig); if (a != null) a.GiveUp(); }
        public static void AfterRig(GunRig next) { held = next != null ? next.GetComponent<GunVisual>() : null; }
        public static void AfterKick(ViewmodelAnimator __instance) { ActionRig a = Of(__instance.Rig); if (a != null) a.Fired(); }
        public static void AfterTrigger(ViewmodelAnimator __instance) { ActionRig a = Of(__instance.Rig); if (a != null) a.Clicked(); }

        // A heavy gun is slow to carry.
        public static void AfterSpeed(ref float __result)
        {
            if (off || held == null || held.Gun == null || held.Gun.Info.weight == 1f || !heavy.Value || Online.Plain) return;
            __result *= Mathf.Clamp(held.Gun.Info.weight, 0.3f, 1.2f);
        }

        // ---- lever and bolt: the game asks for a stroke of the pump, and gets one of these

        static bool Cycles(ActionRig a) { return a != null && (a.Kind == ActionRig.Kinds.Lever || a.Kind == ActionRig.Kinds.Bolt); }

        const float Pump = 0.26f;                // the game's two strokes of 0.13 s

        public static bool BeforeRack(ViewmodelAnimator __instance, Action atBack, float speed, ref IEnumerator __result)
        {
            ActionRig a = Of(__instance.Rig);
            if (!Cycles(a)) return true;
            SemiAutoShotgun gun = GunOf(__instance);
            __result = MagazineReload.Guarded(gun, Cycle(gun, __instance, a, atBack, speed * (Alone ? 1f : a.CycleTime / Pump)), false);
            return false;
        }

        static IEnumerator Cycle(SemiAutoShotgun gun, ViewmodelAnimator view, ActionRig a, Action atBack, float speed)
        {
            ActionInfo w = a.Info.work;
            a.AtWork(a.CycleTime / speed + 0.1f);
            a.Anchors();
            yield return Open(gun, view, a, speed);
            if (atBack != null) atBack();
            yield return new WaitForSeconds(w.dwell / speed);
            yield return Close(gun, view, a, speed);
            yield return new WaitForSeconds(w.back / speed);
        }

        static IEnumerator Open(SemiAutoShotgun gun, ViewmodelAnimator view, ActionRig a, float speed)
        {
            ActionInfo w = a.Info.work;
            a.HandTo(true, speed);
            yield return new WaitForSeconds(w.reach * (1f - a.HandOut) / speed);
            a.OpenTo(1f, speed);
            Sounds.Hands(gun, a.Kind == ActionRig.Kinds.Lever ? "lever_open" : "rbolt_open", w.open * 0.85f / speed);
            yield return new WaitForSeconds(w.open / speed);
            Jolt(view, 0.25f);
        }

        static IEnumerator Close(SemiAutoShotgun gun, ViewmodelAnimator view, ActionRig a, float speed)
        {
            ActionInfo w = a.Info.work;
            a.HandTo(true, speed);
            if (a.HandOut < 1f) yield return new WaitForSeconds(w.reach * (1f - a.HandOut) / speed);
            a.OpenTo(0f, speed);
            Sounds.Hands(gun, a.Kind == ActionRig.Kinds.Lever ? "lever_close" : "rbolt_close", w.close * 0.9f / speed);
            yield return new WaitForSeconds(w.close / speed);
            Jolt(view, 0.4f);
            a.HandTo(false, speed);
        }

        static void Jolt(ViewmodelAnimator view, float amount) { MagazineReload.jolt.Invoke(view, new object[] { amount }); }

        public static void AfterRackTime(ViewmodelAnimator __instance, ref float __result)
        {
            ActionRig a = Of(__instance.Rig);
            if (Cycles(a) && Alone) __result = a.CycleTime;
        }

        // the shop asks for a gun that is not in the hands
        public static void AfterSecondsBetween(GunRig rig, ref float __result, float ___pumpDelay)
        {
            ActionRig a = rig != null && !off ? rig.GetComponent<ActionRig>() : null;
            if (Cycles(a) && Alone) __result = ___pumpDelay + a.CycleTime + 0.05f;
        }

        // ---- the minigun: no shot before the barrels are up to speed

        public static bool BeforeTryFire(SemiAutoShotgun __instance)
        {
            GunVisual v = held;
            if (off || v == null || Online.Plain) return true;
            ActionRig a = Of(v.Rig);
            if (a == null || a.Kind != ActionRig.Kinds.Spin || !Ammo.HoldsTrigger || !TrainingDuel.MayShoot) return true;
            try
            {
                if (__instance.EquippedSlot != v.Gun.Info.gunId || __instance.Rounds == 0) return true;
                a.Ask();
                if (a.AtSpeed) return true;
                if (__instance.IsReloading) cancelReload.Invoke(__instance, null);
                ViewmodelAnimator view = (ViewmodelAnimator)MagazineReload.viewField.GetValue(__instance);
                view.RaiseForShot();
                return false;
            }
            catch (Exception e) { Fail(e); return true; }
        }

        // ---- the shot

        static bool Silent(GunVisual v) { return v != null && v.Gun.Info.silent && !Online.Plain; }

        public static void BeforeFire(SemiAutoShotgun __instance, ref ParticleSystem __state)
        {
            firing = off ? null : Cards.Of(__instance.EquippedSlot);
            shooter = __instance;
            __state = null;
            if (firing == null || Online.Plain) return;
            // a minigun would drown in its own smoke: every third shot is enough
            bool less = firing.Gun.Info.cycleTime > 0f && firing.Gun.Info.cycleTime < 0.06f && ++puffs % 3 != 0;
            if (!less && !firing.Gun.Info.silent) return;
            __state = smokeField.GetValue(__instance) as ParticleSystem;
            smokeField.SetValue(__instance, null);
        }

        public static void AfterFire(SemiAutoShotgun __instance, ParticleSystem __state)
        {
            if (__state != null) smokeField.SetValue(__instance, __state);
            try
            {
                if (firing != null && !Online.Plain && firing.Gun.Info.smoke > 0)
                {
                    ParticleSystem s = smokeField.GetValue(__instance) as ParticleSystem;
                    if (s != null) s.Emit(firing.Gun.Info.smoke);
                }
            }
            catch (Exception e) { Plugin.Once("powder smoke", e); }
            firing = null; shooter = null;
        }

        public static bool UnlessSilent() { return !Silent(firing); }

        // What the others in an online hunt see and hear of a shot. Nothing of a bolt; of a minigun every third, the rest would only fill the line.
        public static bool BeforeTelling()
        {
            if (firing == null || Online.Plain) return true;
            return !firing.Gun.Info.silent && !(firing.Gun.Info.cycleTime > 0f && firing.Gun.Info.cycleTime < 0.06f && puffs % 3 != 0);
        }

        // twenty flashes a second over the whole screen are hard on the eyes
        public static bool BeforeScreenFlash() { return firing == null || Online.Plain || !(firing.Gun.Info.silent || firing.Gun.Info.cycleTime > 0f && firing.Gun.Info.cycleTime < 0.06f && puffs % 3 != 0); }

        public static void AfterGunshot(ref AudioClip __result)
        {
            if (!Silent(firing) || shooter == null) return;
            __result = null;
            Sounds.Hands(shooter, "string_shot", 0f);
        }

        public static void BeforeShell(PelletSimulation __instance, ref int count, ref bool __state)
        {
            __state = false;
            if (firing == null || Online.Plain) return;
            GunInfo i = firing.Gun.Info;
            if (i.pelletScale != 1f) count = Mathf.Clamp(Mathf.RoundToInt(count * i.pelletScale), 1, 1500);
            if (!i.silent || !(bool)sparksField.GetValue(__instance)) return;
            sparksField.SetValue(__instance, false);           // no glowing streak behind a wooden bolt
            __state = true;
        }

        public static void AfterShell(PelletSimulation __instance, bool __state) { if (__state) sparksField.SetValue(__instance, true); }

        // a silent bolt that misses does not scare the flock
        public static bool BeforeNear(Vector3 a) { return !Bullets.Silent(a); }

        // ---- reloading

        class Job
        {
            public SemiAutoShotgun gun; public GunRig rig; public ActionRig a; public ViewmodelAnimator view; public HunterProfile owner;
            public Transform pouch; public bool[] empty; public int slot; public ShellType type; public float speed;
            public bool More { get { return owner.GunShells < gun.Capacity && owner.Pouch(type) > 0; } }
        }

        const float Enter = 0.28f, Exit = 0.40f, Breech = 0.22f;       // the game's: raising and lowering the gun, opening or shutting a breech
        const float ToPouch = 0.22f, InPouch = 0.06f, ToPort = 0.26f, PushIn = 0.14f;

        public static bool BeforeReload(SemiAutoShotgun __instance, ShellType type, bool change, ref IEnumerator __result)
        {
            if (off) return true;
            GunRig rig = __instance.RigIn((int)MagazineReload.slotGet.Invoke(__instance, null));
            ActionRig a = Of(rig);
            if (a == null || a.Kind == ActionRig.Kinds.Spin || a.port == null) return true;
            __result = MagazineReload.Guarded(__instance, Reload(__instance, rig, a, type, change), true);
            return false;
        }

        static IEnumerator Reload(SemiAutoShotgun gun, GunRig rig, ActionRig a, ShellType type, bool change)
        {
            HunterLook look = (HunterLook)MagazineReload.lookField.GetValue(gun);
            Job j = new Job();
            j.gun = gun; j.rig = rig; j.a = a; j.type = type;
            j.view = (ViewmodelAnimator)MagazineReload.viewField.GetValue(gun);
            j.pouch = (Transform)MagazineReload.pouchField.GetValue(j.view);
            j.empty = (bool[])MagazineReload.chamberEmpty.GetValue(gun);
            j.slot = (int)MagazineReload.slotGet.Invoke(gun, null);
            j.owner = HuntEconomy.Instance.Player;
            a.Drop(); a.Anchors();
            look.AimBlocked = true;
            j.view.ReloadSpeed = HuntEconomy.Instance.ReloadSpeedOf(j.owner);
            if (Online.Plain)
            {
                // as fast as the game loads as many rounds into the base gun
                int rounds = Mathf.Max(1, Mathf.Min(gun.Capacity - (change ? 0 : j.owner.GunShells), j.owner.Pouch(type)));
                int trips = Mathf.CeilToInt(rounds / (float)Mathf.Max(1, HunterProfile.ShellsPerTrip(j.slot)));
                float usual = rig.action == GunRig.Action.Break ? 1.36f + 0.86f * trips + 0.05f * (rounds - trips) : 0.68f + 0.8f * rounds + (j.empty[j.slot] ? 0.44f : 0f);
                float ours = Seconds(a, rounds, j.empty[j.slot]);
                if (a.Kind == ActionRig.Kinds.Crossbow && a.StringHeld) ours -= 0.24f + Pull + 0.05f;       // the string is drawn already
                j.view.ReloadSpeed *= ours / usual;
            }
            j.speed = Mathf.Max(0.1f, j.view.ReloadSpeed);
            j.view.SetHandShell(type);
            yield return j.view.EnterReload();
            if (change && j.owner.Changeable(type) > 0) MagazineReload.takeOut.Invoke(gun, new object[] { type });
            switch (a.Kind)
            {
                case ActionRig.Kinds.Lever: yield return LoadTube(j); break;
                case ActionRig.Kinds.Bolt: yield return LoadClip(j); break;
                case ActionRig.Kinds.Revolver: yield return LoadCylinder(j); break;
                case ActionRig.Kinds.Crossbow: yield return LoadCrossbow(j); break;
                case ActionRig.Kinds.Muzzle: yield return LoadMuzzle(j); break;
            }
            yield return j.view.ExitReload();
            look.AimBlocked = false;
            MagazineReload.reloadField.SetValue(gun, null);
        }

        // what a reload takes, the whole gun empty unless said otherwise
        public static float Seconds(ActionRig a, int rounds, bool empty)
        {
            ActionInfo w = a.Info.work;
            const float one = ToPouch + InPouch + ToPort + PushIn;
            switch (a.Kind)
            {
                case ActionRig.Kinds.Lever: return Enter + one * rounds + (empty ? a.CycleTime : 0f) + Exit;
                case ActionRig.Kinds.Bolt:
                    bool clip = w.clip > 1 && empty && rounds >= w.clip;
                    return Enter + w.reach + w.open + (clip ? one + 0.12f + one * (rounds - w.clip) : one * rounds) + w.reach + w.close + Exit;
                case ActionRig.Kinds.Revolver: return Enter + Breech + 0.18f + 0.10f + one + 0.02f + 0.06f + 0.18f + Breech + Exit;
                case ActionRig.Kinds.Crossbow: return Enter + 0.24f + Pull + 0.05f + one + 0.02f + Exit;
                case ActionRig.Kinds.Muzzle: return Enter + 2f * (one + 0.16f + Pour) + 0.25f + 0.40f + w.strokes * Ram + 0.40f + 0.20f + Exit;
                default: return 1f;
            }
        }

        public static void AfterFullReloadTime(GunRig gun, ref float __result)
        {
            ActionRig a = gun != null && !off ? gun.GetComponent<ActionRig>() : null;
            if (a != null && a.Kind != ActionRig.Kinds.Spin && a.port != null && Alone) __result = Seconds(a, gun.capacity, true);
        }

        static IEnumerator Hand(Job j, Transform to, float seconds, float arc) { return MagazineReload.Hand(j.view, to, seconds / j.speed, arc); }
        static WaitForSeconds Wait(Job j, float seconds) { return new WaitForSeconds(seconds / j.speed); }

        // the circle that shrinks on the screen while a round goes in
        static void Stroke(Job j, float seconds)
        {
            Action<float> stroke = (Action<float>)MagazineReload.loadStroke.GetValue(null);
            if (stroke != null) stroke(seconds / j.speed);
        }

        // Down to the pouch and up again with something in the hand.
        static IEnumerator Fetch(Job j, Transform thing, Transform to, Vector3 at, Quaternion turn, float up)
        {
            yield return Hand(j, j.pouch, ToPouch, 0.04f);
            j.a.Anchors();
            j.a.Carry(thing, to, at, turn);
            yield return Wait(j, InPouch);
            yield return Hand(j, to, up, 0.05f);
        }

        // the hand moves with its anchor, by so much and tipped by so much (rig space)
        static IEnumerator Move(Job j, Transform anchor, Vector3 by, Quaternion tip, float seconds)
        {
            Vector3 from = anchor.localPosition;
            Quaternion was = anchor.localRotation;
            for (float t = 0f; t < 1f; t += Time.deltaTime * j.speed / seconds)
            {
                float s = Mathf.SmoothStep(0f, 1f, t);
                anchor.localPosition = from + by * s;
                anchor.localRotation = Quaternion.Slerp(Quaternion.identity, tip, s) * was;
                yield return null;
            }
            anchor.localPosition = from + by;
            anchor.localRotation = tip * was;
        }

        static IEnumerator OneRound(Job j)
        {
            Stroke(j, ToPouch + InPouch + ToPort + PushIn);
            yield return Fetch(j, j.a.Thing("round"), j.a.port, j.a.RoundAt, Quaternion.identity, ToPort);
            Sounds.Hands(j.gun, "round_in", PushIn * 0.8f / j.speed);
            yield return Move(j, j.a.port, j.a.Push, Quaternion.identity, PushIn);
            j.a.Drop();
            j.owner.LoadShell(j.type);
        }

        // Round after round into the tube. Aiming or firing stops it with what is in by then.
        static IEnumerator LoadTube(Job j)
        {
            while (j.More) yield return OneRound(j);
            if (!j.empty[j.slot] || j.owner.GunShells == 0) yield break;
            yield return Hand(j, j.rig.foreEndGrip, 0.18f, 0.02f);
            yield return j.view.Rack(null, j.speed);
            j.empty[j.slot] = false;
        }

        // The bolt stays back while the left hand loads: a whole clip into an empty rifle, else round by round.
        static IEnumerator LoadClip(Job j)
        {
            ActionRig a = j.a;
            int clip = a.Info.work.clip;
            yield return Open(j.gun, j.view, a, j.speed);
            a.HandTo(false, j.speed);
            if (clip > 1 && j.owner.GunShells == 0 && j.owner.Pouch(j.type) >= clip && j.gun.Capacity >= clip)
            {
                Stroke(j, ToPouch + InPouch + ToPort + PushIn + 0.12f);
                yield return Fetch(j, a.Thing("clip"), a.port, a.RoundAt, Quaternion.identity, ToPort);
                Sounds.Hands(j.gun, "clip_in", (PushIn + 0.12f) * 0.7f / j.speed);
                yield return Move(j, a.port, a.Push * clip * 0.8f, Quaternion.identity, PushIn + 0.12f);
                a.Drop();
                for (int i = 0; i < clip; i++) j.owner.LoadShell(j.type);
                Jolt(j.view, 0.3f);
                j.empty[j.slot] = true;          // until the bolt is home
            }
            while (j.More) yield return OneRound(j);
            yield return Close(j.gun, j.view, a, j.speed);
            if (j.owner.GunShells > 0) j.empty[j.slot] = false;
        }

        static IEnumerator LoadCylinder(Job j)
        {
            ActionRig a = j.a;
            List<ShellType> spent = ((List<ShellType>[])spentField.GetValue(j.gun))[j.slot];
            a.Fill(j.owner.GunShells + spent.Count > 0);
            Sounds.Hands(j.gun, "cylinder_open", 0.08f);
            yield return j.view.OpenBreak();
            // the rod throws the empty cases out
            if (a.second != null) yield return Hand(j, a.second, 0.18f, 0.03f);
            Sounds.Hands(j.gun, "cylinder_eject", 0.02f);
            Jolt(j.view, 0.5f);
            for (int i = 0; i < spent.Count; i++) Rounds.Drop(j.gun, j.rig, a.Cylinder, i);
            spent.Clear();
            a.Fill(false);
            yield return Wait(j, 0.10f);

            // six at once
            Stroke(j, ToPouch + InPouch + ToPort + PushIn + 0.02f);
            yield return Hand(j, j.pouch, ToPouch, 0.04f);
            a.Anchors();
            Transform c = a.Cylinder;
            Vector3 push = j.rig.transform.TransformDirection(a.Push);
            float rear = a.Info.work.ring != null && a.Info.work.ring.Length == 2 ? a.Info.work.ring[1] - a.RestOf(c).z : 0f;
            a.Carry(a.Thing("loader"), a.port, c.position + c.forward * rear - push, c.rotation, true);
            yield return Wait(j, InPouch);
            yield return Hand(j, a.port, ToPort + 0.02f, 0.05f);
            Sounds.Hands(j.gun, "cylinder_load", PushIn * 0.8f / j.speed);
            yield return Move(j, a.port, a.Push, Quaternion.identity, PushIn);
            a.Drop();
            a.Fill(true);
            MagazineReload.Fill(j.gun, j.owner, j.type);
            yield return Wait(j, 0.06f);
            Sounds.Hands(j.gun, "cylinder_close", (0.18f + Breech) / j.speed);
            yield return j.view.CloseBreak();
            a.Cock();
        }

        const float Pull = 0.55f;

        // Both hands draw the string, then the bolt is laid on. Once drawn it stays drawn, also when the rest is put off.
        static IEnumerator LoadCrossbow(Job j)
        {
            ActionRig a = j.a;
            if (!a.StringHeld && a.second != null)
            {
                a.Draw(0f);
                a.HandTo(true, j.speed);
                yield return Hand(j, a.second, 0.24f, 0.03f);
                Sounds.Hands(j.gun, "string_draw", Pull / j.speed);
                for (float t = 0f; t < 1f; t += Time.deltaTime * j.speed / Pull) { a.Draw(t * t * (3f - 2f * t)); yield return null; }
                a.Draw(1f);
                a.HoldString();
                Jolt(j.view, 0.5f);
                yield return Wait(j, 0.05f);
                a.HandTo(false, j.speed);
            }
            else a.HoldString();
            ((List<ShellType>[])spentField.GetValue(j.gun))[j.slot].Clear();
            Stroke(j, ToPouch + InPouch + ToPort + PushIn);
            yield return Fetch(j, a.Thing("bolt"), a.port, a.RoundAt, Quaternion.identity, ToPort + 0.02f);
            Sounds.Hands(j.gun, "arrow_in", PushIn * 0.9f / j.speed);
            yield return Move(j, a.port, a.Push, Quaternion.identity, PushIn);
            a.Drop();
            a.Lay();
            MagazineReload.Fill(j.gun, j.owner, j.type);
        }

        const float Pour = 0.45f, Ram = 0.34f;

        // Powder, shot, and the ramrod. Nothing is in the gun before the last stroke.
        static IEnumerator LoadMuzzle(Job j)
        {
            ActionRig a = j.a;
            ActionInfo w = a.Info.work;
            ((List<ShellType>[])spentField.GetValue(j.gun))[j.slot].Clear();
            Vector3 mouth = j.rig.transform.InverseTransformPoint(j.rig.muzzle.position);
            foreach (string what in new string[] { "powder", "shot" })
            {
                Stroke(j, ToPouch + InPouch + ToPort + 0.16f + Pour);
                // held beside the mouth, then tipped over it
                yield return Fetch(j, a.Thing(what), a.port, a.RoundAt, Quaternion.Euler(35f, 0f, 0f), ToPort + 0.16f);
                Sounds.Hands(j.gun, what == "powder" ? "pour" : "shot_in", 0.18f / j.speed);
                yield return Move(j, a.port, a.Push, Quaternion.Euler(-25f, 0f, 0f), PushIn);
                yield return Wait(j, Pour);
                a.Drop();
            }
            if (w.strokes > 0 && a.second != null && a.rod != null)
            {
                a.Anchors();
                Vector3 home = a.rodRest, outside = new Vector3(mouth.x, mouth.y, mouth.z + w.rodLength * 0.92f), inside = new Vector3(mouth.x, mouth.y, mouth.z + w.rodLength * 0.14f);
                yield return Hand(j, a.second, 0.25f, 0.03f);
                Sounds.Hands(j.gun, "rod_out", 0.10f / j.speed);
                yield return Rod(j, home, home + new Vector3(0f, 0f, w.rodLength), 0.20f);
                yield return Rod(j, home + new Vector3(0f, 0f, w.rodLength), outside, 0.20f);
                for (int i = 0; i < w.strokes; i++)
                {
                    Stroke(j, Ram);
                    Sounds.Hands(j.gun, "ram", Ram * 0.5f / j.speed);
                    yield return Rod(j, outside, inside, Ram * 0.5f);
                    Jolt(j.view, 0.35f);
                    yield return Rod(j, inside, i + 1 < w.strokes ? outside : Vector3.Lerp(inside, outside, 0.5f), Ram * 0.5f);
                }
                yield return Rod(j, Vector3.Lerp(inside, outside, 0.5f), home + new Vector3(0f, 0f, w.rodLength), 0.20f);
                yield return Rod(j, home + new Vector3(0f, 0f, w.rodLength), home, 0.20f);
                if (a.ownRod) a.rod.gameObject.SetActive(false);
            }
            a.Cock();
            Sounds.Hands(j.gun, "hammer", 0.10f / j.speed);
            yield return Wait(j, 0.20f);
            MagazineReload.Fill(j.gun, j.owner, j.type);
        }

        static IEnumerator Rod(Job j, Vector3 from, Vector3 to, float seconds)
        {
            for (float t = 0f; t < 1f; t += Time.deltaTime * j.speed / seconds) { j.a.Tip = Vector3.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t)); yield return null; }
            j.a.Tip = to;
        }
    }

    // The crossbow's bolt on its way, and where it landed. The flight itself is a pellet of the game; this only shows it.
    public class FlyingBolt : MonoBehaviour
    {
        const int Most = 12;
        static readonly List<FlyingBolt> all = new List<FlyingBolt>();
        static int next;
        int shot = -1;
        float seen;
        bool stuck;
        Vector3 way;

        public static void Launch(int shotId, GunVisual from, Vector3 at, Vector3 direction)
        {
            all.RemoveAll(delegate(FlyingBolt b) { return b == null; });       // gone with their map
            FlyingBolt f;
            if (all.Count < Most)
            {
                GameObject go = PropModel.Make("bolt", null, 0);
                if (go == null)
                {
                    ActionRig a = from.GetComponent<ActionRig>();
                    if (a == null || a.arrow == null) return;
                    go = Instantiate(a.arrow.gameObject);
                    foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = 0;
                }
                go.name = "Crossbow Bolt";
                f = go.AddComponent<FlyingBolt>();
                all.Add(f);
            }
            else f = all[next = (next + 1) % all.Count];
            f.shot = shotId; f.stuck = false; f.seen = Time.time; f.way = direction.normalized;
            f.transform.SetPositionAndRotation(at, Quaternion.LookRotation(f.way));
            f.gameObject.SetActive(true);
        }

        static FlyingBolt Of(int shotId)
        {
            foreach (FlyingBolt b in all) if (b != null && b.shot == shotId && !b.stuck && b.gameObject.activeSelf) return b;
            return null;
        }

        public static void Fly(int shotId, Vector3 a, Vector3 b)
        {
            FlyingBolt f = Of(shotId);
            if (f == null) return;
            f.seen = Time.time;
            if ((b - a).sqrMagnitude > 1e-8f) f.way = (b - a).normalized;
            f.transform.SetPositionAndRotation(b, Quaternion.LookRotation(f.way));
        }

        // in water it is gone; in a decoy, which bobs about, too
        public static void Land(int shotId, Vector3 point, bool sticks)
        {
            FlyingBolt f = Of(shotId);
            if (f == null) return;
            f.stuck = true;
            f.shot = -1;
            if (!sticks) { f.gameObject.SetActive(false); return; }
            f.transform.SetPositionAndRotation(point - f.way * 0.14f, Quaternion.LookRotation(f.way));
        }

        // not heard of any more: it hit a bird or flew too far
        void LateUpdate() { if (!stuck && Time.time > seen + 0.1f) gameObject.SetActive(false); }
    }
}
