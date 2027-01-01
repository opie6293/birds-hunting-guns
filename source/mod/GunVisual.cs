using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // Sits on one of our guns in the player's hands: a copy of a game gun wearing a PackGun's parts.
    public class GunVisual : MonoBehaviour
    {
        public PackGun Gun;
        public GunRig Rig, Base;
        public float triggerSlide;
        public Vector3 triggerRest;
        Transform visual, magazine;
        MeshRenderer like;                       // the base gun's body: material, layer and shadow settings
        bool dressed;
        public Material Material { get { return like != null ? like.sharedMaterial : null; } }
        Vector3 actionRest, leverRest;
        ActionRig work;                          // only on guns with an "action" of their own
        static readonly System.Reflection.FieldInfo rested = AccessTools.Field(typeof(GunRig), "rested");
        readonly Dictionary<string, GameObject> nodes = new Dictionary<string, GameObject>();

        public static GunVisual Make(GunRig original, PackGun gun)
        {
            Transform oldVisual = original.actionPart.parent;
            Transform named = oldVisual.Find("Body");
            MeshRenderer body = named != null ? named.GetComponent<MeshRenderer>() : null;
            if (body == null) body = oldVisual.GetComponentInChildren<MeshRenderer>(true);
            GameObject go = UnityEngine.Object.Instantiate(original.gameObject, original.transform.parent, false);
            go.SetActive(false);
            go.name = "Weapon_" + gun.Info.id;
            GunRig rig = go.GetComponent<GunRig>();
            rig.CloseLike(original);
            foreach (ParticleSystem p in go.GetComponentsInChildren<ParticleSystem>(true)) if (p != null) DestroyImmediate(p.gameObject);
            foreach (Light l in go.GetComponentsInChildren<Light>(true)) if (l != null) DestroyImmediate(l.gameObject);
            Transform visual = rig.actionPart.parent;
            Transform bead = visual.Find("FibreOpticBead");
            foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (bead != null && r.transform == bead && PackGun.Has(gun.Info.bead)) continue;
                MeshFilter f = r.GetComponent<MeshFilter>();
                DestroyImmediate(r);
                if (f != null) DestroyImmediate(f);
            }
            if (bead != null && PackGun.Has(gun.Info.bead))
            {
                bead.localPosition = PackGun.V(gun.Info.bead);
                bead.localScale = PackGun.V(gun.Info.beadSize, new Vector3(0.45f, 0.45f, 0.3f));
            }
            GunVisual g = go.AddComponent<GunVisual>();
            Rounds.UseMaterial(body.sharedMaterial);
            g.Gun = gun; g.Rig = rig; g.Base = original; g.visual = visual; g.like = body;
            g.Hinge();
            g.work = ActionRig.Add(rig, visual, gun.Info);
            g.actionRest = rig.actionPart.localPosition;
            g.magazine = new GameObject("Magazine Holder").transform;
            g.magazine.SetParent(visual, false);
            rig.gunName = gun.Info.name;
            rig.properName = true;
            if (gun.Icon != null) rig.icon = gun.Icon;
            g.Stats();
            g.Fit();
            GunInfo i = gun.Info;
            if (i.magazine)
            {
                MagazineFit fit = new MagazineFit();
                fit.Hinge = PackGun.V(i.hinge, Vector3.zero); fit.TipDegrees = i.tipDegrees; fit.Out = PackGun.V(i.magazineOut, new Vector3(0f, -0.13f, 0f));
                fit.HandAt = PackGun.V(i.magazineHand, HandAt); fit.HandForward = PackGun.V(i.magazineHandForward, HandForward); fit.HandPalm = PackGun.V(i.magazineHandPalm, HandPalm);
                fit.ChargeAt = PackGun.V(i.chargeHand, new Vector3(0.046f, -0.070f, 0.128f));
                fit.ChargeForward = PackGun.V(i.chargeHandForward, new Vector3(0.40f, 0.85f, 0.15f)); fit.ChargePalm = PackGun.V(i.chargeHandPalm, new Vector3(-0.85f, 0.40f, -0.30f));
                fit.BoltStaysOpenWhenEmpty = i.boltStaysOpen;
                MagazineRig m = MagazineRig.Add(rig, g.magazine, fit);
                m.cartridge = i.cartridge;
                m.noCharging = i.noCharging;
                m.slower = Mathf.Max(0.5f, i.magazineTime);
            }
            return g;
        }

        // The base gun's barrels turn about the new gun's own hinge. A gun that does not break open stays shut when the base gun would open.
        bool Breaks { get { return Rig.action == GunRig.Action.Break && string.IsNullOrEmpty(Gun.Info.action); } }

        void Hinge()
        {
            GunInfo i = Gun.Info;
            if (Rig.action != GunRig.Action.Break)
            {
                // the left hand does not go along with a lever or a bolt as it does with a pump
                if (!string.IsNullOrEmpty(i.action) && Rig.foreEndGrip != null && Rig.foreEndGrip.IsChildOf(Rig.actionPart)) Rig.foreEndGrip.SetParent(visual, true);
                return;
            }
            if (!Breaks)
            {
                Rig.openEuler = Rig.leverEuler = Vector3.zero;
                Rig.chambers = new Transform[0];
            }
            else
            {
                if (PackGun.Has(i.breakHinge)) Rig.actionPart.localPosition = PackGun.V(i.breakHinge);
                if (i.breakDegrees > 0f) Rig.openEuler = new Vector3(i.breakDegrees, 0f, 0f);
                if (i.leverTurn != 0f) Rig.leverEuler = new Vector3(0f, i.leverTurn, 0f);
            }
            if (i.shellScale > 0f) Rig.shellScale = i.shellScale;
            if (rested != null) rested.SetValue(Rig, false);       // else it goes back to where the base gun had its hinge
            Rig.SetAction(0f);
        }

        // Real numbers when playing alone; online every gun plays like the game's own gun it is built on.
        public void Stats()
        {
            GunInfo i = Gun.Info;
            bool own = !NetSession.IsMultiplayer;
            int rounds = i.capacity;
            PartData mag = Gun.Part("Magazine");
            if (mag != null && mag.capacity > 0) rounds = mag.capacity;
            Rig.capacity = own && rounds > 0 && Plugin.RealMagazines.Value ? rounds : Base.capacity;
            Rig.cycleTime = own && i.cycleTime > 0f ? i.cycleTime : Base.cycleTime;
            Rig.velocityScale = own && i.velocityScale > 0f ? i.velocityScale : Base.velocityScale;
            Rig.spreadScale = own && i.spreadScale > 0f ? i.spreadScale : Base.spreadScale;
            Rig.powerScale = own && i.powerScale > 0f ? i.powerScale : Base.powerScale;
            Rig.choke = own && i.choke >= 0 ? (SemiAutoShotgun.Choke)i.choke : Base.choke;
            int same = HuntEconomy.Instance != null ? HuntEconomy.Instance.PriceOfAnother(Base) : Base.price;
            Rig.price = own && i.price >= 0 ? i.price : same;
        }

        // Everything the game measures from: sights, muzzle, hands, ports.
        void Fit()
        {
            GunInfo i = Gun.Info;
            Vector3 shift = Gun.BarrelShift;
            PartData muzzle = Gun.Part("Muzzle"), barrel = Gun.Part("Barrel"), sight = Gun.Part("Sight"), hand = Gun.Part("Handguard"), fore = Gun.Part("Foregrip");
            if (muzzle != null && PackGun.Has(muzzle.muzzle)) Put(Rig.muzzle, PackGun.V(muzzle.muzzle) + shift);
            else if (barrel != null && PackGun.Has(barrel.muzzle)) Put(Rig.muzzle, PackGun.V(barrel.muzzle));
            else if (PackGun.Has(i.muzzle)) Put(Rig.muzzle, PackGun.V(i.muzzle) + shift);
            Put(Rig.rearSight, sight != null && PackGun.Has(sight.rearSight) ? sight.rearSight : i.rearSight);
            Put(Rig.frontSight, sight != null && PackGun.Has(sight.frontSight) ? sight.frontSight : i.frontSight);
            Put(Rig.ejectionPort, i.ejectionPort);
            Put(Rig.loadingPort, i.loadingPort);
            // one place for two cartridges when the base gun has two and this one has one: online it takes two
            if (Breaks && i.chambers != null && i.chambers.Length > 0)
                for (int k = 0; k < Rig.chambers.Length; k++) Put(Rig.chambers[k], i.chambers[Mathf.Min(k, i.chambers.Length - 1)]);
            // the right hand: some stocks and grips are held elsewhere
            PartData held = Gun.Part("Stock");
            if (held == null || !PackGun.Has(held.rightHand)) held = Gun.Part("Grip");
            bool elsewhere = held != null && PackGun.Has(held.rightHand);
            Put(Rig.rightHandTarget, elsewhere ? held.rightHand : i.rightHand);
            float[] turn = elsewhere && PackGun.Has(held.rightHandTurn) ? held.rightHandTurn : i.rightHandTurn;
            if (PackGun.Has(turn)) Rig.rightHandTarget.rotation = Rig.transform.rotation * Quaternion.Euler(PackGun.V(turn));
            if (work != null) work.Grip();
            // the left hand: below the handguard, or on the grip under it
            float[] at = fore != null && PackGun.Has(fore.foreEndGrip) ? fore.foreEndGrip : hand != null && PackGun.Has(hand.foreEndGrip) ? hand.foreEndGrip : i.foreEndGrip;
            Vector3 lower = fore != null && PackGun.Has(fore.foreEndGrip) && hand != null && PackGun.Has(hand.foregripShift) && hand.path != fore.path ? PackGun.V(hand.foregripShift) : Vector3.zero;
            if (PackGun.Has(at)) Put(Rig.foreEndGrip, PackGun.V(at) + lower + PackGun.V(fore != null && PackGun.Has(fore.leftHandOff) ? fore.leftHandOff : i.leftHandOff, Vector3.zero));
            // around a vertical grip the hand is turned another way
            bool other = fore != null && PackGun.Has(fore.leftHandForward) && PackGun.Has(fore.leftHandPalm);
            Turn(Rig.foreEndGrip, other ? fore.leftHandForward : i.leftHandForward, other ? fore.leftHandPalm : i.leftHandPalm);
            MagazineRig swap = GetComponent<MagazineRig>();
            PartData box = Gun.Part("Magazine");
            if (swap != null && box != null)
                swap.HandOn(Rig, PackGun.V(PackGun.Has(box.magazineHand) ? box.magazineHand : i.magazineHand, HandAt), PackGun.V(PackGun.Has(box.magazineHandForward) ? box.magazineHandForward : i.magazineHandForward, HandForward),
                    PackGun.V(PackGun.Has(box.magazineHandPalm) ? box.magazineHandPalm : i.magazineHandPalm, HandPalm));
            if (Rig.boltRelease != Rig.foreEndGrip) { Put(Rig.boltRelease, i.boltRelease); Turn(Rig.boltRelease, i.boltReleaseForward, i.boltReleasePalm); }
            if (PackGun.Has(i.portMouth)) Rig.portMouth = PackGun.V(i.portMouth);
            if (PackGun.Has(i.actionTravel)) Rig.actionTravel = PackGun.V(i.actionTravel);
            if (i.triggerPull > -99f) Rig.triggerPull = i.triggerPull;
            Rig.eyeRelief = sight != null && sight.eyeRelief > 0f ? sight.eyeRelief : i.eyeRelief > 0f ? i.eyeRelief : Base.eyeRelief;
            Rig.hipPosition = PackGun.V(i.hip, Base.hipPosition) + (sight != null ? PackGun.V(sight.hipShift, Vector3.zero) : Vector3.zero); Rig.hipEuler = PackGun.V(i.hipTurn, Base.hipEuler);
            Rig.reloadPosition = PackGun.V(i.reload, Base.reloadPosition); Rig.reloadEuler = PackGun.V(i.reloadTurn, Base.reloadEuler);
            Rig.sprintPosition = PackGun.V(i.sprint, Base.sprintPosition); Rig.sprintEuler = PackGun.V(i.sprintTurn, Base.sprintEuler);
        }

        void Put(Transform t, float[] at) { if (PackGun.Has(at)) Put(t, PackGun.V(at)); }
        void Put(Transform t, Vector3 at) { if (t != null) t.position = Rig.transform.TransformPoint(at); }
        void Turn(Transform t, float[] forward, float[] palm)
        {
            if (t != null && PackGun.Has(forward) && PackGun.Has(palm)) t.rotation = Rig.transform.rotation * Quaternion.LookRotation(PackGun.V(forward), PackGun.V(palm));
        }

        static readonly Vector3 HandAt = new Vector3(-0.038f, -0.125f, 0.045f), HandForward = new Vector3(0.10f, 0.35f, 0.93f), HandPalm = new Vector3(1f, 0.15f, 0f);

        // Parts go on when the gun is first held or looked at in the shop.
        public void Ready() { if (!dressed) Dress(); }

        public void Dress()
        {
            dressed = true;
            Fit();
            List<PackGun.Piece> shown = Gun.Shown();
            HashSet<string> keys = new HashSet<string>();
            foreach (PackGun.Piece p in shown)
            {
                keys.Add(p.Key);
                GameObject go;
                if (!nodes.TryGetValue(p.Key, out go) || go == null) nodes[p.Key] = go = Node(p);
                go.GetComponent<MeshRenderer>().sharedMaterials = Gun.MaterialsOf(p, like.sharedMaterial);     // the finish may have changed
                Transform on = go.transform.parent;
                Vector3 origin = on == Rig.actionPart ? actionRest : on == Rig.trigger ? p.Part.Pivot : on == Rig.lever && on != null ? leverRest : work != null ? work.RestOf(on) : Vector3.zero;
                go.transform.localPosition = p.Part.Pivot + p.Shift - origin;
                if (!go.activeSelf) go.SetActive(true);
            }
            foreach (KeyValuePair<string, GameObject> n in nodes) if (n.Value != null && !keys.Contains(n.Key) && n.Value.activeSelf) n.Value.SetActive(false);
            if (work != null) work.Dressed(like.gameObject.layer);
            Reticle.On(this, visual);
            Icons.Refresh(this);
        }

        GameObject Node(PackGun.Piece p)
        {
            string name = p.Part.Name;
            GameObject go = new GameObject(Gun.Info.id + " " + name);
            go.layer = like.gameObject.layer;
            Transform parent = visual, own = work != null && p.Slot != "Magazine" ? work.ParentOf(p.Part) : null;
            if (p.Slot == "Magazine") parent = magazine;
            else if (own != null) parent = own;
            else if (Breaks && (p.Slot == "Barrel" || p.Slot == "Muzzle" || Role(name, "Barrels") || Role(name, "Barrel") || Role(name, "Forend"))) parent = Rig.actionPart;
            else if (Breaks && Role(name, "Lever") && Rig.lever != null) { parent = Rig.lever; Rig.lever.localPosition = leverRest = p.Part.Pivot; }
            else if (p.WithBolt || Role(name, "Bolt") || Role(name, "Pump")) parent = Rig.actionPart;
            else if (Role(name, "Trigger") && Rig.trigger != null)
            {
                parent = Rig.trigger;
                Rig.trigger.localPosition = triggerRest = p.Part.Pivot;
                triggerSlide = Gun.Info.triggerSlide;
            }
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = p.Part.Mesh;
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            r.shadowCastingMode = like.shadowCastingMode;
            r.receiveShadows = like.receiveShadows;
            r.renderingLayerMask = like.renderingLayerMask;
            r.lightProbeUsage = like.lightProbeUsage;
            r.reflectionProbeUsage = like.reflectionProbeUsage;
            return go;
        }

        // The eye at a scope: 0 away from it, 1 at it. See Scope.
        float through;
        public void Through(float near, float squash)
        {
            if (!dressed || near < 0.001f && through == 0f) return;
            if (near < 0.001f) near = 0f;
            through = near;
            float scale = Mathf.Lerp(1f, squash, Mathf.SmoothStep(0f, 1f, near)), rear = 100f;
            List<PackGun.Piece> shown = Gun.Shown();
            foreach (PackGun.Piece p in shown) if (p.Slot == "Sight") rear = Mathf.Min(rear, p.Part.Low.z + p.Shift.z);
            foreach (PackGun.Piece p in shown)
            {
                GameObject go;
                if (!nodes.TryGetValue(p.Key, out go) || go == null) continue;
                if (p.Slot == "Sight")
                {
                    Vector3 at = p.Part.Pivot + p.Shift;
                    go.transform.localScale = new Vector3(1f, 1f, scale);
                    go.transform.localPosition = new Vector3(at.x, at.y, rear - scale * (rear - at.z));
                }
                else
                {
                    MeshRenderer r = go.GetComponent<MeshRenderer>();
                    bool see = near < 0.9f;
                    if (r.enabled != see) r.enabled = see;
                }
            }
        }

        static bool Role(string name, string role) { return PackGun.Role(name, role); }

        public float Length
        {
            get
            {
                float low = 100f, high = -100f;
                foreach (PackGun.Piece p in Gun.Shown()) { low = Mathf.Min(low, p.Part.Low.z + p.Shift.z); high = Mathf.Max(high, p.Part.High.z + p.Shift.z); }
                return high - low;
            }
        }
    }

    // The glowing dot of a red dot or holographic sight. It stays on the line of aim wherever the eye is, and shows only through the glass.
    public class Reticle : MonoBehaviour
    {
        static Material glow;
        static Mesh disc;
        public Transform rig, dot;
        public Vector3 centre;
        public Vector2 half;
        public float size = 0.0040f;             // of the dot, for an eye one metre away
        static Material hair;
        static Mesh hairs;

        public static void On(GunVisual g, Transform visual)
        {
            PartData sight = g.Gun.Part("Sight");
            float[] at = sight != null ? (PackGun.Has(sight.reticle) ? sight.reticle : null) : g.Gun.Info.reticle;
            Reticle r = visual.GetComponent<Reticle>();
            if (!PackGun.Has(at)) { if (r != null) { r.dot.gameObject.SetActive(false); r.enabled = false; } return; }
            if (r == null)
            {
                r = visual.gameObject.AddComponent<Reticle>();
                GameObject go = new GameObject("Red Dot");
                go.layer = visual.gameObject.layer;
                go.transform.SetParent(visual, false);
                go.AddComponent<MeshFilter>().sharedMesh = Disc();
                MeshRenderer m = go.AddComponent<MeshRenderer>();
                m.sharedMaterial = Glow();
                m.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                m.receiveShadows = false;
                r.dot = go.transform;
                go.SetActive(false);
            }
            r.enabled = true;
            r.rig = g.Rig.transform;
            r.centre = PackGun.V(at);
            r.half = sight != null && sight.reticleSize != null && sight.reticleSize.Length >= 2 ? new Vector2(sight.reticleSize[0], sight.reticleSize[1]) : new Vector2(0.011f, 0.010f);
            bool cross = sight != null && sight.cross;
            r.dot.GetComponent<MeshFilter>().sharedMesh = cross ? Hairs() : Disc();
            r.dot.GetComponent<MeshRenderer>().sharedMaterial = cross ? Hair() : Glow();
            r.size = cross ? 1f : 0.0040f;
        }

        // placed just before the picture is drawn, when the gun and the eye have both finished moving
        void OnEnable() { UnityEngine.Rendering.RenderPipelineManager.beginContextRendering += Place; }
        void OnDisable() { UnityEngine.Rendering.RenderPipelineManager.beginContextRendering -= Place; }

        void Place(UnityEngine.Rendering.ScriptableRenderContext context, List<Camera> cameras)
        {
            if (rig == null || dot == null) return;
            Camera c = Camera.main;
            bool on = false;
            if (c != null)
            {
                // the eye looks along the gun: where that line passes the glass is where the dot appears
                Vector3 eye = rig.InverseTransformPoint(c.transform.position);
                if (eye.z < centre.z && Mathf.Abs(eye.x - centre.x) < half.x && Mathf.Abs(eye.y - centre.y) < half.y)
                {
                    on = true;
                    float far = centre.z - eye.z;
                    dot.localPosition = new Vector3(eye.x, eye.y, centre.z);
                    dot.localScale = Vector3.one * far * size;
                }
            }
            if (dot.gameObject.activeSelf != on) dot.gameObject.SetActive(on);
        }

        static Material Hair()
        {
            if (hair != null) return hair;
            hair = new Material(Glow());
            hair.color = new Color(0.01f, 0.01f, 0.012f, 1f);
            if (hair.HasProperty("_BaseColor")) hair.SetColor("_BaseColor", new Color(0.01f, 0.01f, 0.012f, 1f));
            hair.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return hair;
        }

        // Cross hairs: thin in the middle, thick further out. Lengths are for an eye one metre away; the tube cuts them off.
        static Mesh Hairs()
        {
            if (hairs != null) return hairs;
            const float thin = 0.0007f, thick = 0.0022f, turn = 0.055f, end = 0.24f, gap = 0.0032f;
            List<Vector3> v = new List<Vector3>();
            List<int> t = new List<int>();
            for (int i = 0; i < 4; i++)
            {
                Quaternion q = Quaternion.Euler(0f, 0f, 90f * i);
                Bar(v, t, q, gap, turn, thin);
                Bar(v, t, q, turn, end, thick);
            }
            Bar(v, t, Quaternion.identity, -thin, thin, thin);       // a point in the middle
            hairs = new Mesh();
            hairs.name = "HuntGuns Cross Hairs";
            hairs.SetVertices(v); hairs.SetTriangles(t, 0);
            Color[] white = new Color[v.Count];
            for (int i = 0; i < white.Length; i++) white[i] = Color.white;
            hairs.colors = white;
            hairs.RecalculateNormals();
            hairs.RecalculateBounds();
            hairs.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return hairs;
        }

        static void Bar(List<Vector3> v, List<int> t, Quaternion q, float from, float to, float half)
        {
            int n = v.Count;
            v.Add(q * new Vector3(from, -half, 0f)); v.Add(q * new Vector3(from, half, 0f)); v.Add(q * new Vector3(to, half, 0f)); v.Add(q * new Vector3(to, -half, 0f));
            t.AddRange(new int[] { n, n + 1, n + 2, n, n + 2, n + 3, n, n + 2, n + 1, n, n + 3, n + 2 });
        }

        static Material Glow()
        {
            if (glow != null) return glow;
            Shader s = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default") ?? Shader.Find("UI/Default");
            Plugin.Log.LogInfo("Red dot shader: " + (s != null ? s.name : "none"));
            glow = new Material(s);
            glow.color = new Color(3f, 0.10f, 0.06f, 1f);
            if (glow.HasProperty("_BaseColor")) glow.SetColor("_BaseColor", new Color(3f, 0.10f, 0.06f, 1f));
            glow.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return glow;
        }

        static Mesh Disc()
        {
            if (disc != null) return disc;
            const int n = 20;
            Vector3[] v = new Vector3[n + 1];
            int[] t = new int[n * 6];
            for (int i = 0; i < n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                v[i + 1] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                int next = (i + 1) % n + 1;
                t[i * 6] = 0; t[i * 6 + 1] = i + 1; t[i * 6 + 2] = next;
                t[i * 6 + 3] = 0; t[i * 6 + 4] = next; t[i * 6 + 5] = i + 1;
            }
            disc = new Mesh();
            disc.name = "HuntGuns Dot";
            disc.vertices = v; disc.triangles = t;
            Color[] white = new Color[n + 1];
            for (int i = 0; i < white.Length; i++) white[i] = Color.white;
            disc.colors = white;
            disc.RecalculateNormals();
            disc.RecalculateBounds();
            disc.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return disc;
        }
    }
}
