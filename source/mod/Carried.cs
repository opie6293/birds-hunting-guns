using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // gun.json "carried": where the game's figure of a hunter holds the gun, where that cannot be worked out. Rig space, metres.
    [Serializable]
    public class CarriedInfo
    {
        public float[] grip, fore;               // middle of the right and of the left hand
        public float[] butt;                     // the point that goes to the shoulder; further up = the gun is held lower
    }

    // One of our guns in the hands of another hunter's figure. By itself the game shows there the gun that ours is built on.
    public class Carried : MonoBehaviour
    {
        static FieldInfo modelsField, shownField, muzzleField, poseField, thingField, gripField, foreField, buttField, bodyField;

        PackGun gun;
        GunVisual like;                          // what it was made from, and with which parts
        Dictionary<string, string> with;
        PackGun next;                            // its pictures are still being read
        List<GunModel.Want> wanted;
        bool loaded, away = true;
        GameObject root;
        Vector3 exit;
        Transform barrels;
        readonly List<GameObject> rounds = new List<GameObject>();      // seen only while it is loaded
        Action<bool> draw;                       // the crossbow: drawn or not
        RemoteHunterAvatar figure;
        HunterGunPose pose;
        Vector3 grip, fore, butt;                // the game's own

        public PackGun Gun { get { return away ? null : gun; } }

        public static void Install(Harmony h)
        {
            Type figure = typeof(RemoteHunterAvatar), hands = typeof(HunterGunPose);
            modelsField = Need(AccessTools.Field(figure, "gunModels"), "gunModels"); shownField = Need(AccessTools.Field(figure, "shownGun"), "shownGun");
            muzzleField = Need(AccessTools.Field(figure, "muzzle"), "muzzle"); poseField = Need(AccessTools.Field(figure, "pose"), "pose"); thingField = Need(AccessTools.Field(figure, "carried"), "carried");
            gripField = Need(AccessTools.Field(hands, "gripLocal"), "gripLocal"); foreField = Need(AccessTools.Field(hands, "foreEndLocal"), "foreEndLocal"); buttField = Need(AccessTools.Field(hands, "buttLocal"), "buttLocal");
            bodyField = Need(AccessTools.Field(typeof(PlayerDeath), "body"), "PlayerDeath.body");
            h.Patch(Need(AccessTools.Method(hands, "HandShells"), "HandShells"), Mine("BeforeShells"));
            h.Patch(Need(AccessTools.Method(figure, "Fire", new Type[] { typeof(Vector3), typeof(bool), typeof(int) }), "RemoteHunterAvatar.Fire"), Mine("BeforeFire"), null, null, Mine("AfterFire"), null);
            h.Patch(Need(AccessTools.Method(figure, "ShowGun"), "ShowGun"), null, Mine("AfterShowGun"));
            h.Patch(Need(AccessTools.Method(typeof(NetHunter), "UpdateRemote"), "NetHunter.UpdateRemote"), null, Mine("AfterRemote"));
            h.Patch(Need(AccessTools.Method(typeof(NetHunter), "UpdateLocal"), "NetHunter.UpdateLocal"), null, Mine("AfterLocal"));
        }

        static HarmonyMethod Mine(string name) { return new HarmonyMethod(typeof(Carried).GetMethod(name)); }
        static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("the game no longer has " + name);
            return member;
        }

        // ---- who has what

        public static void AfterLocal() { Online.TellGun(); }

        public static void AfterRemote(NetHunter __instance)
        {
            RemoteHunterAvatar f = __instance.Avatar;
            if (f == null) return;
            try
            {
                Online.Held has = Online.GunOf(__instance.OwnerClientId);
                GunVisual v = has != null ? Cards.Of(has.Gun) : null;
                Carried c = f.GetComponent<Carried>();
                if (v == null) { if (c != null) c.Leave(); return; }
                if (c == null) c = f.gameObject.AddComponent<Carried>();
                c.Show(v, has.Parts, has.Loaded, false);
            }
            catch (Exception e) { Plugin.Once("the gun of another hunter", e); }
        }

        // the player's own body, seen lying there
        public static void AfterShowGun(RemoteHunterAvatar __instance)
        {
            if (__instance.FollowsHunter || __instance.transform.parent != null) return;
            try
            {
                PlayerDeath d = FindFirstObjectByType<PlayerDeath>();
                HunterProfile me = HuntEconomy.Instance != null ? HuntEconomy.Instance.Player : null;
                if (d == null || me == null || !ReferenceEquals(bodyField.GetValue(d), __instance)) return;
                GunVisual v = Cards.Of(me.Equipped);
                if (v != null) Of(__instance).Show(v, new Dictionary<string, string>(v.Gun.Chosen), me.ShellsIn(me.Equipped).Count > 0, true);
            }
            catch (Exception e) { Plugin.Once("the gun of the fallen", e); }
        }

        static Carried Of(RemoteHunterAvatar f) { Carried c = f.GetComponent<Carried>(); return c != null ? c : f.gameObject.AddComponent<Carried>(); }

        // for looking at it: parts as "Finish=gold,Sight=dot"
        public static void Put(RemoteHunterAvatar f, int gun, string parts, bool loaded)
        {
            GunVisual v = Cards.Of(gun);
            Dictionary<string, string> chosen = new Dictionary<string, string>();
            foreach (string p in parts.Split(',')) { string[] two = p.Split('='); if (two.Length == 2) chosen[two[0]] = two[1]; }
            Of(f).Show(v, chosen, loaded, true);
        }

        // ---- the gun

        void Awake()
        {
            figure = GetComponent<RemoteHunterAvatar>();
            pose = (HunterGunPose)poseField.GetValue(figure);
            if (pose == null) return;
            grip = pose.GripLocal; fore = pose.ForeEndLocal; butt = pose.ButtLocal;
        }

        // every frame; at once: do not wait for its pictures
        void Show(GunVisual v, Dictionary<string, string> parts, bool isLoaded, bool atOnce)
        {
            if (pose == null || pose.Gun == null) return;
            if (!ReferenceEquals(v, like) || !ReferenceEquals(parts, with))
            {
                like = v; with = parts;          // also when it fails: not every frame anew
                next = v.Gun.With(parts);
                if (atOnce) wanted = null; else GunModel.Fetch(wanted = next.Wanted());
            }
            if (next != null && (wanted == null || GunModel.Fetched(wanted)))
            {
                gun = next; next = null;
                Build(v);
                loaded = !isLoaded;
            }
            if (root == null) return;
            if (loaded != isLoaded)
            {
                loaded = isLoaded;
                foreach (GameObject r in rounds) if (r != null) r.SetActive(loaded);
                if (draw != null) draw(loaded);
            }
            away = false;
            GameObject[] models = (GameObject[])modelsField.GetValue(figure);
            foreach (GameObject m in models) if (m != null && m.activeSelf) m.SetActive(false);
            bool free = (Transform)thingField.GetValue(figure) == null;      // else he has a piece of the eagle in his hands
            if (root.activeSelf != free) root.SetActive(free);
            if (pose.BreakBarrels != barrels) pose.BreakBarrels = barrels;
            Transform muzzle = (Transform)muzzleField.GetValue(figure);
            if (muzzle != null && muzzle.localPosition != exit) muzzle.localPosition = exit;
        }

        // one of the game's own guns again
        void Leave()
        {
            like = null; with = null; next = null;       // also one that is still being fetched
            if (away) return;
            away = true;
            if (root != null) { root.SetActive(false); Destroy(root); root = null; }
            gripField.SetValue(pose, grip); foreField.SetValue(pose, fore); buttField.SetValue(pose, butt);
            int kind = (int)shownField.GetValue(figure);
            bool free = (Transform)thingField.GetValue(figure) == null;
            shownField.SetValue(figure, -1);
            figure.ShowGun(kind);
            if (!free) foreach (GameObject m in (GameObject[])modelsField.GetValue(figure)) if (m != null) m.SetActive(false);
        }

        void Build(GunVisual v)
        {
            if (root != null) { root.SetActive(false); Destroy(root); root = null; }
            rounds.Clear();
            draw = null; barrels = null;
            GunInfo i = gun.Info;
            int layer = pose.Gun.gameObject.layer;
            GameObject all = new GameObject("Carried " + i.id);
            all.layer = layer;
            all.transform.SetParent(pose.Gun, false);
            try
            {
                List<PackGun.Piece> pieces = gun.Shown();
                bool breaks = v.Base.action == GunRig.Action.Break && string.IsNullOrEmpty(i.action) && PackGun.Has(i.breakHinge);
                if (breaks)
                {
                    barrels = new GameObject("Barrels").transform;
                    barrels.SetParent(all.transform, false);
                    barrels.localPosition = PackGun.V(i.breakHinge);
                }
                float back = 0f;
                Dictionary<string, Transform> made = new Dictionary<string, Transform>();
                foreach (PackGun.Piece p in pieces)
                {
                    string name = p.Part.Name;
                    GameObject go = new GameObject(name);
                    go.layer = layer;
                    bool hinged = breaks && (p.Slot == "Barrel" || p.Slot == "Muzzle" || PackGun.Role(name, "Barrels") || PackGun.Role(name, "Barrel") || PackGun.Role(name, "Forend"));
                    go.transform.SetParent(hinged ? barrels : all.transform, false);
                    go.transform.localPosition = p.Part.Pivot + p.Shift - (hinged ? barrels.localPosition : Vector3.zero);
                    go.AddComponent<MeshFilter>().sharedMesh = p.Part.Mesh;
                    go.AddComponent<MeshRenderer>().sharedMaterials = gun.MaterialsOf(p, v.Material);
                    back = Mathf.Min(back, p.Part.Low.z + p.Shift.z);
                    if (Visible(name)) rounds.Add(go);
                    made[name] = go.transform;
                }
                if (i.action == "crossbow") String(i.work, made, all.transform, layer);
                Hold(back);
            }
            catch { Destroy(all); throw; }
            root = all;
        }

        // a round that is seen from outside
        static bool Visible(string part) { return part.StartsWith("Rocket", StringComparison.Ordinal) || PackGun.Role(part, "Arrow"); }

        // whether it makes a difference to the eye that this gun is loaded
        internal static bool ShowsRounds(PackGun g)
        {
            foreach (PackGun.Piece p in g.Shown()) if (Visible(p.Part.Name)) return true;
            return false;
        }

        // Where the hands go and what touches the shoulder.
        void Hold(float back)
        {
            GunInfo i = gun.Info;
            PartData held = gun.Part("Stock"), muzzle = gun.Part("Muzzle"), barrel = gun.Part("Barrel"), hand = gun.Part("Handguard"), front = gun.Part("Foregrip"), launcher = gun.Part("Launcher");
            if (held == null || !PackGun.Has(held.rightHand)) held = gun.Part("Grip");
            if (launcher != null && PackGun.Has(launcher.rightHand)) held = launcher;
            // gun.json knows the wrist of the player's own arm; the middle of the fist is further in, up and forward
            Vector3 wrist = PackGun.V(held != null && PackGun.Has(held.rightHand) ? held.rightHand : i.rightHand, new Vector3(0.037f, -0.07f, -0.105f));
            Vector3 right = new Vector3(0f, wrist.y + 0.018f, wrist.z + 0.040f);
            float[] at = front != null && PackGun.Has(front.foreEndGrip) ? front.foreEndGrip : hand != null && PackGun.Has(hand.foreEndGrip) ? hand.foreEndGrip : launcher != null && PackGun.Has(launcher.foreEndGrip) ? launcher.foreEndGrip : i.foreEndGrip;
            Vector3 left = PackGun.V(at, Vector3.zero) + new Vector3(0f, -0.015f, 0f);
            if (PackGun.V(at, Vector3.zero).sqrMagnitude < 1e-6f) left = right + new Vector3(-0.012f, -0.012f, 0.012f);      // a pistol: both hands at the grip
            // without a stock it is held as far out as one with a stock
            Vector3 shoulder = new Vector3(0f, -0.05f, Mathf.Min(back + 0.02f, -0.33f));
            CarriedInfo own = i.carried;
            if (own != null) { right = PackGun.V(own.grip, right); left = PackGun.V(own.fore, left); shoulder = PackGun.V(own.butt, shoulder); }
            gripField.SetValue(pose, right); foreField.SetValue(pose, left); buttField.SetValue(pose, shoulder);

            exit = PackGun.V(i.muzzle, new Vector3(0f, 0.004f, 0.5f)) + gun.BarrelShift;
            if (launcher != null && PackGun.Has(launcher.muzzle)) exit = PackGun.V(launcher.muzzle);
            else if (muzzle != null && PackGun.Has(muzzle.muzzle)) exit = PackGun.V(muzzle.muzzle) + gun.BarrelShift;
            else if (barrel != null && PackGun.Has(barrel.muzzle)) exit = PackGun.V(barrel.muzzle);
        }

        // limbs and string, drawn as long as a bolt lies on it
        void String(ActionInfo w, Dictionary<string, Transform> made, Transform on, int layer)
        {
            if (w == null || !PackGun.Has(w.stringLeft) || !PackGun.Has(w.stringRight) || !PackGun.Has(w.stringRest) || !PackGun.Has(w.stringDrawn)) return;
            Material black = Rounds.Paint("string", new Color(0.05f, 0.05f, 0.06f, 1f), 0f, 0.35f);
            Transform[] line = { Shapes.Thing("String", on, Shapes.Rod(0.5f, 1f), black, layer), Shapes.Thing("String", on, Shapes.Rod(0.5f, 1f), black, layer) };
            Transform[] limb = new Transform[2];
            made.TryGetValue("LimbLeft", out limb[0]); made.TryGetValue("LimbRight", out limb[1]);
            draw = delegate(bool drawn)
            {
                float bend = w.limb != null && w.limb.Length == 2 ? w.limb[drawn ? 0 : 1] : 0f;
                Vector3 middle = PackGun.V(drawn ? w.stringDrawn : w.stringRest);
                for (int k = 0; k < 2; k++)
                {
                    Vector3 end = PackGun.V(k == 0 ? w.stringLeft : w.stringRight);
                    Quaternion q = Quaternion.Euler(0f, k == 0 ? bend : -bend, 0f);
                    if (limb[k] != null) { limb[k].localRotation = q; end = limb[k].localPosition + q * (end - limb[k].localPosition); }
                    Vector3 way = middle - end;
                    line[k].localPosition = (middle + end) * 0.5f;
                    line[k].localRotation = Quaternion.LookRotation(way);
                    line[k].localScale = new Vector3(w.stringWidth, w.stringWidth, way.magnitude);
                }
            };
        }

        // ---- what the figure does with it

        static Carried With(Component c) { return c.GetComponentInParent<Carried>(); }

        // no red shells in the hand, and none out of the barrel, for a gun that takes something else
        public static void BeforeShells(HunterGunPose __instance, ref float load)
        {
            if (load <= 0f) return;
            Carried c = With(__instance);
            if (c != null && c.Gun != null && !Online.Plain && (!string.IsNullOrEmpty(c.Gun.Info.ammo) || c.Gun.Info.action == "muzzle")) load = 0f;
        }

        // his gun sounds like that gun, and a suppressed one does not flash
        public static void BeforeFire(RemoteHunterAvatar __instance) { Carried c = __instance.GetComponent<Carried>(); Feel.Others = c != null ? c.Gun : null; }
        public static void AfterFire() { Feel.Others = null; }
    }
}
