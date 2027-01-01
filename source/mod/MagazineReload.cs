using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // How one gun's magazine comes out and where the hands go. Positions are rig space: +X right, +Y up, +Z muzzle, metres.
    public class MagazineFit
    {
        public Vector3 Hinge;                    // the magazine tips about this point (front lug on an AK)
        public float TipDegrees;                 // how far it tips before it is free; 0 = straight out
        public Vector3 Out;                      // from free to clear of the gun
        public Vector3 HandAt, HandForward, HandPalm;        // left hand on the magazine
        public Vector3 ChargeAt, ChargeForward, ChargePalm;  // left hand on the charging handle
        public bool BoltStaysOpenWhenEmpty;      // AR-15 and pistols: yes. AK: no, the handle is pulled after reloading.
    }

    // Sits on a player's gun that reloads whole magazines.
    public class MagazineRig : MonoBehaviour
    {
        public Transform magazine, onMagazine, atExit, onCharge;
        public Vector3 homeAt;
        public Quaternion homeTurn;
        public float bolt = -1f;                 // 0..1 while the handle is being pulled, -1 when the game moves the bolt itself
        public bool inHand;                      // the magazine follows the hand
        public bool boltStaysOpen;
        public float[] cartridge;                // throws brass cases instead of shotgun hulls; see GunInfo
        public Vector3 hinge, outBy;
        public float tip;
        public bool noCharging;                  // ready as soon as the magazine is in
        public float slower = 1f;                // a belt box takes longer than a rifle's magazine
        Vector3 heldAt;
        Quaternion heldTurn;

        public static MagazineRig Add(GunRig rig, Transform magazine, MagazineFit fit)
        {
            if (rig == null || magazine == null) return null;
            MagazineRig m = rig.gameObject.GetComponent<MagazineRig>();
            if (m == null) m = rig.gameObject.AddComponent<MagazineRig>();
            m.magazine = magazine;
            m.homeAt = magazine.localPosition;
            m.homeTurn = magazine.localRotation;
            m.hinge = fit.Hinge; m.outBy = fit.Out; m.tip = fit.TipDegrees;
            m.boltStaysOpen = fit.BoltStaysOpenWhenEmpty;
            m.onMagazine = Anchor(rig, magazine, "Hand On Magazine", fit.HandAt, fit.HandForward, fit.HandPalm);
            m.onCharge = Anchor(rig, rig.actionPart != null ? rig.actionPart : rig.transform, "Hand On Charging Handle", fit.ChargeAt, fit.ChargeForward, fit.ChargePalm);
            // where the hand is when the magazine is just clear of the gun
            m.atExit = new GameObject("Hand At Exit").transform;
            m.atExit.SetParent(magazine.parent, false);
            m.Pose(2f);
            m.atExit.SetPositionAndRotation(m.onMagazine.position, m.onMagazine.rotation);
            m.Home();
            return m;
        }

        // a drum or a short magazine is taken elsewhere
        public void HandOn(GunRig rig, Vector3 at, Vector3 forward, Vector3 palm)
        {
            if (inHand || onMagazine == null || magazine.localPosition != homeAt || magazine.localRotation != homeTurn) return;      // not in the middle of a reload
            onMagazine.SetPositionAndRotation(rig.transform.TransformPoint(at), rig.transform.rotation * Quaternion.LookRotation(forward, palm));
            Pose(2f);
            atExit.SetPositionAndRotation(onMagazine.position, onMagazine.rotation);
            Home();
        }

        internal static Transform Anchor(GunRig rig, Transform parent, string name, Vector3 at, Vector3 forward, Vector3 palm)
        {
            Transform t = new GameObject(name).transform;
            t.SetPositionAndRotation(rig.transform.TransformPoint(at), rig.transform.rotation * Quaternion.LookRotation(forward, palm));
            t.SetParent(parent, true);
            return t;
        }

        // 0 = seated, 1 = tipped free, 2 = clear of the gun
        public void Pose(float t)
        {
            Quaternion turn = Quaternion.Euler(-tip * Mathf.Clamp01(t), 0f, 0f);
            Vector3 at = hinge + turn * (homeAt - hinge) + outBy * Mathf.Clamp01(t - 1f);
            magazine.localPosition = at;
            magazine.localRotation = turn * homeTurn;
        }

        public void Hold(Transform hand)
        {
            heldAt = Quaternion.Inverse(hand.rotation) * (magazine.position - hand.position);
            heldTurn = Quaternion.Inverse(hand.rotation) * magazine.rotation;
            inHand = true;
        }

        public void Follow(Transform hand)
        {
            if (inHand && magazine != null && hand != null) magazine.SetPositionAndRotation(hand.position + hand.rotation * heldAt, hand.rotation * heldTurn);
        }

        public void Home()
        {
            inHand = false;
            bolt = -1f;
            if (magazine == null) return;
            magazine.localPosition = homeAt;
            magazine.localRotation = homeTurn;
        }

        public bool AtHome { get { return magazine == null || !inHand && (magazine.localPosition - homeAt).sqrMagnitude < 1e-8f; } }

        void OnDisable() { Home(); }
    }

    static class MagazineReload
    {
        const float Reach = 0.20f, Pull = 0.24f, ToPouch = 0.24f, Swap = 0.10f, Bring = 0.27f, Seat = 0.22f, ToHandle = 0.20f, Rack = 0.11f;

        internal static MethodInfo moveHand, jolt, takeOut, play, slotGet;      // Actions reloads with the same means
        internal static FieldInfo loadStroke, reloadField, chamberEmpty, lookField, viewField, pouchField, handField, rigField;

        public static void Install(Harmony h)
        {
            Type v = typeof(ViewmodelAnimator), s = typeof(SemiAutoShotgun), me = typeof(MagazineReload);
            moveHand = Need(AccessTools.Method(v, "MoveHand"), "MoveHand");
            jolt = Need(AccessTools.Method(v, "Jolt"), "Jolt");
            takeOut = Need(AccessTools.Method(s, "TakeOut"), "TakeOut");
            play = Need(AccessTools.Method(s, "Play"), "Play");
            loadStroke = Need(AccessTools.Field(v, "LoadStroke"), "LoadStroke");
            pouchField = Need(AccessTools.Field(v, "shellPouch"), "shellPouch");
            handField = Need(AccessTools.Field(v, "leftHandTarget"), "leftHandTarget");
            rigField = Need(AccessTools.Field(v, "rig"), "rig");
            reloadField = Need(AccessTools.Field(s, "reload"), "reload");
            chamberEmpty = Need(AccessTools.Field(s, "chamberEmpty"), "chamberEmpty");
            slotGet = Need(AccessTools.PropertyGetter(s, "slot"), "slot");
            lookField = Need(AccessTools.Field(s, "look"), "look");
            viewField = Need(AccessTools.Field(s, "viewmodel"), "viewmodel");

            h.Patch(AccessTools.Method(s, "Reload"), new HarmonyMethod(me.GetMethod("BeforeReload")));
            h.Patch(AccessTools.Method(v, "CancelReload"), null, new HarmonyMethod(me.GetMethod("PutBack")));
            h.Patch(AccessTools.Method(v, "SetRig"), new HarmonyMethod(me.GetMethod("PutBack")));
            h.Patch(AccessTools.Method(v, "UpdateLeftHand"), null, new HarmonyMethod(me.GetMethod("AfterHand")));
            h.Patch(AccessTools.Method(v, "UpdateAction"), null, new HarmonyMethod(me.GetMethod("AfterAction")));
            h.Patch(AccessTools.Method(v, "Fire"), new HarmonyMethod(me.GetMethod("BeforeFire")));
            h.Patch(AccessTools.Method(v, "SetBoltOpen"), new HarmonyMethod(me.GetMethod("BeforeBoltOpen")));
            h.Patch(AccessTools.Method(v, "OpenBolt"), new HarmonyMethod(me.GetMethod("BeforeOpenBolt")));
            h.Patch(AccessTools.Method(v, "FullReloadTime"), null, new HarmonyMethod(me.GetMethod("AfterFullReloadTime")));
        }

        static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("the game no longer has " + name);
            return member;
        }

        static MagazineRig Of(ViewmodelAnimator v)
        {
            GunRig rig = (GunRig)rigField.GetValue(v);
            return rig != null ? rig.GetComponent<MagazineRig>() : null;
        }

        public static bool BeforeReload(SemiAutoShotgun __instance, ShellType type, bool change, ref IEnumerator __result)
        {
            GunRig rig = __instance.RigIn((int)slotGet.Invoke(__instance, null));
            MagazineRig mag = rig != null ? rig.GetComponent<MagazineRig>() : null;
            if (mag == null || mag.magazine == null) return true;
            __result = Guarded(__instance, SwapMagazine(__instance, rig, mag, type, change), true);
            return false;
        }

        // an error must never leave the player unable to shoot or aim
        internal static IEnumerator Guarded(SemiAutoShotgun gun, IEnumerator first, bool reload)
        {
            if (reload) yield return null;       // so that the game knows the reload has begun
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
                    Plugin.Once("magazine reload", e);
                    if (gun != null) gun.Interrupt();
                    yield break;
                }
                yield return step;
            }
        }

        static IEnumerator SwapMagazine(SemiAutoShotgun gun, GunRig rig, MagazineRig mag, ShellType type, bool change)
        {
            HunterLook look = (HunterLook)lookField.GetValue(gun);
            ViewmodelAnimator view = (ViewmodelAnimator)viewField.GetValue(gun);
            Transform pouch = (Transform)pouchField.GetValue(view), hand = (Transform)handField.GetValue(view);
            bool[] empty = (bool[])chamberEmpty.GetValue(gun);
            int slot = (int)slotGet.Invoke(gun, null);
            HunterProfile owner = HuntEconomy.Instance.Player;
            mag.Home();
            look.AimBlocked = true;
            view.ReloadSpeed = HuntEconomy.Instance.ReloadSpeedOf(owner) / (NetSession.IsMultiplayer ? 1f : mag.slower);
            float speed = Mathf.Max(0.1f, view.ReloadSpeed);
            // online, never faster than loading the same rounds one by one
            if (NetSession.IsMultiplayer)
            {
                int rounds = Mathf.Min(gun.Capacity - (change ? 0 : owner.GunShells), owner.Pouch(type));
                view.ReloadSpeed *= Mathf.Min(1f, Seconds(mag) / (0.68f + 0.8f * rounds + (empty[slot] ? 0.26f : 0f)));
                speed = Mathf.Max(0.1f, view.ReloadSpeed);
            }
            view.SetHandShell(type);
            Action<float> stroke = (Action<float>)loadStroke.GetValue(null);
            yield return view.EnterReload();
            if (stroke != null) stroke((Reach + Pull + ToPouch + Swap + Bring + Seat) / speed);

            // old magazine out and down to the pouch
            yield return Hand(view, mag.onMagazine, Reach / speed, 0.03f);
            Sounds.Hands(gun, "mag_release"); Sounds.Hands(gun, "mag_out", 0.04f);
            for (float t = 0f; t < 1f; t += Time.deltaTime * speed / Pull) { mag.Pose(2f * Mathf.SmoothStep(0f, 1f, t)); yield return null; }
            mag.Pose(2f);
            yield return null;
            mag.Hold(hand);
            yield return Hand(view, pouch, ToPouch / speed, 0.03f);
            yield return new WaitForSeconds(Swap / speed);

            // full one up and in
            yield return Hand(view, mag.atExit, Bring / speed, 0.03f);
            mag.inHand = false;
            StartHand(view, mag.onMagazine);
            Sounds.Hands(gun, "mag_in", Seat / speed);
            for (float t = 1f; t > 0f; t -= Time.deltaTime * speed / Seat) { mag.Pose(2f * Mathf.SmoothStep(0f, 1f, t)); yield return null; }
            mag.Home();
            jolt.Invoke(view, new object[] { 0.6f });

            // everything that fits goes in at one moment, so a cancelled reload never costs a round. An empty gun counts it
            // when the bolt closes: aiming cancels a reload as soon as there is a round in the gun
            if (change && owner.Changeable(type) > 0) takeOut.Invoke(gun, new object[] { type });
            if (!empty[slot]) Fill(gun, owner, type);
            yield return new WaitForSeconds(0.06f / speed);

            if (empty[slot] && (owner.GunShells > 0 || owner.Pouch(type) > 0))
            {
                if (mag.noCharging) { }
                else if (mag.boltStaysOpen) { Sounds.Hands(gun, "bolt_forward", 0.16f / speed + 0.05f); yield return view.PressBoltRelease(); }
                else
                {
                    yield return Hand(view, mag.onCharge, ToHandle / speed, 0.03f);
                    Sounds.Hands(gun, "bolt_back", Rack / speed);
                    for (float t = 0f; t < 1f; t += Time.deltaTime * speed / Rack) { mag.bolt = Mathf.SmoothStep(0f, 1f, t); yield return null; }
                    mag.bolt = 1f;
                    yield return new WaitForSeconds(0.03f / speed);
                    StartHand(view, rig.foreEndGrip);
                    Sounds.Hands(gun, "bolt_forward", 0.05f);
                    for (float t = 1f; t > 0f; t -= Time.deltaTime / 0.05f) { mag.bolt = t; yield return null; }
                    mag.bolt = -1f;
                    jolt.Invoke(view, new object[] { 0.5f });
                }
                Fill(gun, owner, type);
                empty[slot] = false;
            }
            yield return view.ExitReload();
            look.AimBlocked = false;
            reloadField.SetValue(gun, null);
        }

        internal static void Fill(SemiAutoShotgun gun, HunterProfile owner, ShellType type)
        {
            while (owner.GunShells < gun.Capacity && owner.Pouch(type) > 0 && owner.LoadShell(type)) { }
        }

        public static float Seconds(MagazineRig mag)
        {
            return (0.28f + Reach + Pull + ToPouch + Swap + Bring + Seat + 0.06f + (mag.noCharging ? 0f : mag.boltStaysOpen ? 0.26f : ToHandle + Rack + 0.08f) + 0.40f) * (NetSession.IsMultiplayer ? 1f : mag.slower);
        }

        internal static IEnumerator Hand(ViewmodelAnimator view, Transform to, float seconds, float arc)
        {
            return (IEnumerator)moveHand.Invoke(view, new object[] { to, seconds, arc });
        }

        static readonly MethodInfo startHandMove = AccessTools.Method(typeof(ViewmodelAnimator), "StartHandMove");
        static void StartHand(ViewmodelAnimator view, Transform to) { startHandMove.Invoke(view, new object[] { to, 0.05f, 0f }); }

        static void Sound(SemiAutoShotgun gun, AudioClip clip, float volume) { play.Invoke(gun, new object[] { clip, volume }); }

        public static void PutBack(ViewmodelAnimator __instance)
        {
            MagazineRig m = Of(__instance);
            if (m != null) m.Home();
        }

        public static void AfterHand(ViewmodelAnimator __instance)
        {
            MagazineRig m = Of(__instance);
            if (m != null && m.inHand) m.Follow((Transform)handField.GetValue(__instance));
        }

        public static void AfterAction(ViewmodelAnimator __instance)
        {
            MagazineRig m = Of(__instance);
            if (m != null && m.bolt >= 0f) ((GunRig)rigField.GetValue(__instance)).SetAction(m.bolt);
        }

        // an AK's bolt closes on an empty magazine
        public static void BeforeFire(ViewmodelAnimator __instance, ref bool lockBack)
        {
            MagazineRig m = Of(__instance);
            if (m != null && !m.boltStaysOpen) lockBack = false;
        }

        public static void BeforeBoltOpen(ViewmodelAnimator __instance, ref bool open)
        {
            MagazineRig m = Of(__instance);
            if (m != null && !m.boltStaysOpen) open = false;
        }

        public static bool BeforeOpenBolt(ViewmodelAnimator __instance)
        {
            MagazineRig m = Of(__instance);
            return m == null || m.boltStaysOpen;
        }

        public static void AfterFullReloadTime(GunRig gun, ref float __result)
        {
            MagazineRig m = gun != null ? gun.GetComponent<MagazineRig>() : null;
            if (m != null && !NetSession.IsMultiplayer) __result = Seconds(m); // online it takes the usual time
        }
    }
}
