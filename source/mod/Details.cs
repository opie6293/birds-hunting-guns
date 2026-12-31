using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // Extra lines in gun.json for the small moving parts. Read here, so GunInfo does not need them. Rig space, metres, degrees.
    [Serializable]
    public class DetailInfo
    {
        public float[] hammerPush;               // hammer angle about X (0 = cocked, as exported): [0] = down, then how far forward the slide still lets it go for every 2 mm it is back; ends with 0
        public float[] hammerPin;                // only for a hammer whose .gun part does not have its pivot on the pin
        public float[] barrelTilt;               // z of the slide's nose that holds the barrel, z of the barrel's rear end, how far the rear end drops, how far slide and barrel run back together first
    }

    // Sits on our guns, and on the shop's copy of them. Public fields go along when the shop copies the gun; private ones start afresh.
    public class GunDetails : MonoBehaviour
    {
        const float Step = 0.002f, Bore = 0.004f, Unlock = 0.005f;

        public Transform hammer, exit;
        public Vector3 hammerAt, pin;
        public float[] push = new float[0];
        public Transform[] barrel = new Transform[0];
        public Vector3[] barrelAt = new Vector3[0];
        public float nose, breech, drop, locked, travel;
        public Renderer[] rounds = new Renderer[0], followers = new Renderer[0];

        bool live, ask, cocked, shot, fresh, full = true;
        int before;
        float back, last, shownAngle, shownBack;

        static bool Role(string name, string role) { return name == role || name.StartsWith(role + "_", StringComparison.Ordinal); }

        // after the parts were put on, all of them at their resting place
        public void Fit(GunVisual v, Dictionary<string, GameObject> nodes, DetailInfo info)
        {
            List<Transform> tips = new List<Transform>();
            List<Vector3> at = new List<Vector3>();
            List<Renderer> brass = new List<Renderer>(), plates = new List<Renderer>();
            hammer = null;
            push = info.hammerPush ?? new float[0];
            bool tilts = info.barrelTilt != null && info.barrelTilt.Length == 4;
            foreach (PackGun.Piece p in v.Gun.Shown())
            {
                GameObject go;
                if (!nodes.TryGetValue(p.Key, out go) || go == null) continue;
                Transform t = go.transform;
                string name = p.Part.Name;
                if (push.Length > 1 && Role(name, "Hammer")) { hammer = t; hammerAt = t.localPosition; pin = PackGun.V(info.hammerPin, p.Part.Pivot); }
                else if (tilts && !p.WithBolt && (p.Slot == "Barrel" || p.Slot == "Muzzle" || Role(name, "Barrel"))) { tips.Add(t); at.Add(t.localPosition); }
                else if (Role(name, "Cartridge")) brass.Add(go.GetComponent<Renderer>());
                else if (p.Slot == "Magazine" && Role(name, "Follower")) plates.Add(go.GetComponent<Renderer>());
            }
            if (tilts) { nose = info.barrelTilt[0]; breech = info.barrelTilt[1]; drop = info.barrelTilt[2]; locked = info.barrelTilt[3]; }
            barrel = tips.ToArray(); barrelAt = at.ToArray(); rounds = brass.ToArray(); followers = plates.ToArray();
            travel = v.Rig.actionTravel.magnitude;
            MagazineRig m = GetComponent<MagazineRig>();
            exit = m != null ? m.atExit : null;
            Rest();
            if (isActiveAndEnabled) Place();
        }

        // everything as it was exported
        public void Rest()
        {
            if (hammer != null) { hammer.localPosition = hammerAt; hammer.localRotation = Quaternion.identity; }
            for (int i = 0; i < barrel.Length; i++) if (barrel[i] != null) { barrel[i].localPosition = barrelAt[i]; barrel[i].localRotation = Quaternion.identity; }
            shownAngle = 0f;
            shownBack = -1f;
            Show(true);
        }

        void OnEnable()
        {
            if (Details.Off) return;
            try
            {
                GunVisual v = GetComponent<GunVisual>();
                live = v != null && v.Gun != null;       // a copy does not know its gun
                cocked = live;                           // the shop shows a gun that was never cocked, until its slide is worked
                ask = live;                              // whether the held one is loaded is known when it is first moved
                shot = fresh = false;
                back = last = 0f;
                Rest();
                Place();
            }
            catch (Exception e) { Details.Fail(e); }
        }

        void OnDisable()
        {
            if (Details.Off) return;
            try { Rest(); }
            catch (Exception e) { Details.Fail(e); }
        }

        // the slide or bolt was moved: 0 closed, 1 fully back
        public void Move(float amount)
        {
            back = amount * travel;
            if (ask) { ask = false; cocked = Loaded() > 0; }
            Place();
        }

        void Place()
        {
            if (hammer != null) PlaceHammer();
            if (barrel.Length > 0) PlaceBarrel();
            if (live && rounds.Length > 0) PlaceRounds();
        }

        // A shot: the hammer is down, and the slide pushes it back on its way.
        public void Fired() { ask = cocked = false; shot = true; last = 0f; }

        // The trigger alone drops a cocked hammer when the slide is closed.
        public void Pulled() { if (back < 0.001f) cocked = false; }

        public void Cock() { cocked = true; Place(); }

        // The rounds in the magazine are the new ones from the moment the hand comes up with it.
        public void Fresh() { fresh = true; before = Loaded(); }

        void PlaceHammer()
        {
            float free = Free();
            // when a picture took so long that the slide is on its way home already, it has cocked the hammer unseen
            if (!cocked && (free <= 0.01f || shot && back <= last)) cocked = true;
            if (cocked) shot = false;
            last = back;
            float angle = cocked ? 0f : free;
            if (angle == shownAngle) return;
            shownAngle = angle;
            Quaternion turn = Quaternion.Euler(angle, 0f, 0f);
            hammer.localPosition = pin + turn * (hammerAt - pin);
            hammer.localRotation = turn;
        }

        float Free()
        {
            float k = back / Step;
            int i = (int)k;
            return i >= push.Length - 1 ? push[push.Length - 1] : Mathf.Lerp(push[i], push[i + 1], k - i);
        }

        // Browning's way: barrel and slide run back together, then the barrel's rear end drops free while the slide's nose still carries its front.
        void PlaceBarrel()
        {
            if (back == shownBack) return;
            shownBack = back;
            float run = Mathf.Min(back, locked), down = drop * Mathf.SmoothStep(0f, 1f, (back - locked) / Unlock);
            Vector3 about = new Vector3(0f, Bore, nose - back + run);
            Quaternion turn = Quaternion.Euler(-Mathf.Rad2Deg * down / Mathf.Max(0.02f, about.z - breech), 0f, 0f);
            for (int i = 0; i < barrel.Length; i++)
            {
                Vector3 at = about + turn * (barrelAt[i] - about);
                at.z -= run;
                barrel[i].localPosition = at;
                barrel[i].localRotation = turn;
            }
        }

        // One round is in the chamber, the others are in the magazine.
        void PlaceRounds()
        {
            int n = Loaded();
            if (fresh && (n != before || !Details.Reloading)) fresh = false;
            bool loaded = fresh || n > 1;
            if (loaded != full) Show(loaded);
        }

        void Show(bool loaded)
        {
            full = loaded;
            for (int i = 0; i < rounds.Length; i++) if (rounds[i] != null) rounds[i].enabled = loaded;
            for (int i = 0; i < followers.Length; i++) if (followers[i] != null) followers[i].enabled = !loaded;
        }

        static int Loaded()
        {
            HunterProfile hunter = HuntEconomy.Instance != null ? HuntEconomy.Instance.Player : null;
            return hunter != null ? hunter.GunShells : 0;
        }
    }

    // Hammer, tipping barrel and the rounds in the magazine of our guns.
    public static class Details
    {
        public static bool Off { get; private set; }
        public static bool Reloading { get { return view != null && view.IsReloading; } }

        static readonly Dictionary<PackGun, DetailInfo> infos = new Dictionary<PackGun, DetailInfo>();
        static ViewmodelAnimator view;
        static FieldInfo nodesField, stageShown, modelRig;
        static GunRig seen;                      // the gun asked for last, and what was found on it
        static GunDetails found, onStage, wasOnStage;

        // Never throws: without it the guns are as they were.
        public static void Install(Harmony h)
        {
            try
            {
                // comes first: a magazine whose cartridges are a part of their own needs it even when the rest is off
                h.Patch(Need(typeof(PackGun), "Shown"), null, Mine("AfterShown"));
                nodesField = Need(AccessTools.Field(typeof(GunVisual), "nodes"), "GunVisual.nodes");
                stageShown = Need(AccessTools.Field(typeof(GunStage), "shown"), "GunStage.shown");
                modelRig = Need(AccessTools.Field(AccessTools.Inner(typeof(GunStage), "Model"), "rig"), "GunStage.Model.rig");
                h.Patch(Need(typeof(GunVisual), "Dress"), null, Mine("AfterDress"));
                h.Patch(Need(typeof(GunRig), "SetAction"), null, Mine("AfterAction"));
                h.Patch(Need(typeof(ViewmodelAnimator), "Fire"), null, Mine("AfterFire"));
                h.Patch(Need(typeof(ViewmodelAnimator), "PullTrigger"), null, Mine("AfterTrigger"));
                h.Patch(Need(typeof(ViewmodelAnimator), "StartHandMove"), null, Mine("AfterHandMove"));
                h.Patch(Need(typeof(GunStage), "Show"), null, Mine("AfterStage"));
                h.Patch(Need(typeof(Cards), "Redraw"), Mine("BeforeRedraw"), Mine("AfterRedraw"));
            }
            catch (Exception e) { Fail(e); }
        }

        static HarmonyMethod Mine(string name) { return new HarmonyMethod(typeof(Details).GetMethod(name)); }
        static MethodInfo Need(Type type, string name) { return Need(AccessTools.Method(type, name), type.Name + "." + name); }
        static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("there is no longer a " + name);
            return member;
        }

        // The first error is told, everything goes back to its place and stays there.
        public static void Fail(Exception e)
        {
            if (Off) return;
            Off = true;
            Plugin.Once("moving details", e);
            foreach (GunDetails d in UnityEngine.Object.FindObjectsByType<GunDetails>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                try { d.Rest(); }
                catch (Exception again) { Plugin.Once("moving details, putting back", again); }
            }
        }

        static GunDetails Of(GunRig rig)
        {
            if (!ReferenceEquals(rig, seen))
            {
                seen = rig;
                found = rig != null ? rig.GetComponent<GunDetails>() : null;
            }
            return found;
        }

        // The rule for split magazines: with "Magazine_x" come "Cartridge_x" and "Follower_x" of the same file, if it has them.
        public static void AfterShown(List<PackGun.Piece> __result)
        {
            try
            {
                for (int i = __result.Count - 1; i >= 0; i--)
                {
                    PackGun.Piece p = __result[i];
                    if (p.Slot != "Magazine" || !p.Part.Name.StartsWith("Magazine", StringComparison.Ordinal)) continue;
                    Along(__result, p, "Cartridge");
                    if (!Off) Along(__result, p, "Follower");
                }
            }
            catch (Exception e) { Plugin.Once("rounds in the magazine", e); }
        }

        static void Along(List<PackGun.Piece> shown, PackGun.Piece p, string role)
        {
            string old = p.Part.Name, name = role + old.Substring(8);
            GunPart part = p.Model.Find(name);
            if (part == null) return;
            foreach (PackGun.Piece q in shown) if (q.Part == part) return;       // options.json lists it already
            p.Key = p.Key.Substring(0, p.Key.Length - old.Length) + name;
            p.Part = part;
            shown.Add(p);
        }

        public static void AfterDress(GunVisual __instance)
        {
            if (Off) return;
            try
            {
                DetailInfo info;
                if (!infos.TryGetValue(__instance.Gun, out info)) infos[__instance.Gun] = info = Json.Read<DetailInfo>(Path.Combine(__instance.Gun.Folder, "gun.json"));
                GunDetails d = __instance.GetComponent<GunDetails>();
                if (d == null) d = __instance.gameObject.AddComponent<GunDetails>();
                seen = null; found = null;
                d.Fit(__instance, (Dictionary<string, GameObject>)nodesField.GetValue(__instance), info);
            }
            catch (Exception e) { Fail(e); }
        }

        // Every picture, for the gun in the hands and for the one in the shop.
        public static void AfterAction(GunRig __instance, float amount)
        {
            if (Off) return;
            try
            {
                GunDetails d = Of(__instance);
                if (d != null) d.Move(amount);
            }
            catch (Exception e) { Fail(e); }
        }

        // Fire pulls the trigger first, so a shot has the last word
        public static void AfterFire(ViewmodelAnimator __instance)
        {
            GunDetails d = Off ? null : Of(__instance.Rig);
            if (d != null) d.Fired();
        }

        public static void AfterTrigger(ViewmodelAnimator __instance)
        {
            GunDetails d = Off ? null : Of(__instance.Rig);
            if (d != null) d.Pulled();
        }

        // the hand comes up from the pouch with the new magazine
        public static void AfterHandMove(ViewmodelAnimator __instance, Transform to)
        {
            if (Off) return;
            view = __instance;
            GunDetails d = Of(__instance.Rig);
            if (d != null && to != null && to == d.exit) d.Fresh();
        }

        public static void AfterStage(GunStage __instance)
        {
            if (Off) return;
            try
            {
                object shown = stageShown.GetValue(__instance);
                GunRig rig = shown != null ? (GunRig)modelRig.GetValue(shown) : null;
                onStage = rig != null ? rig.GetComponent<GunDetails>() : null;
            }
            catch (Exception e) { Fail(e); }
        }

        // After a part was swapped the shop does not work the slide again: the new copy is as cocked as the old one was.
        public static void BeforeRedraw() { wasOnStage = onStage; }
        public static void AfterRedraw()
        {
            if (Off || ReferenceEquals(onStage, wasOnStage) || onStage == null) return;
            try { onStage.Cock(); }
            catch (Exception e) { Fail(e); }
        }
    }
}
