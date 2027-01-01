using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HuntGuns
{
    // props/watchtower/prop.json. 0 or empty: taken from the model.
    [Serializable]
    public class TowerSettings
    {
        public float scale = 1f;
        public float floor;                     // height of the platform
        public float left, right, back, front;  // its edges, measured from the middle of the tower
        public string ladder = "";              // side it is climbed on: front, back, left or right
        public float ladderAt;                  // how far from the middle of that side, used when the side is given
        public float wall = 1.6f;               // the rail is this high for the hunter, so that nobody jumps off by accident
        public float climb = 2.3f;              // metres a second
    }

    // What matters about the model: where one can stand and where one gets up. Measured from its triangles, so that it holds for any tower.
    public class TowerShape
    {
        public float Floor, MinX, MaxX, MinZ, MaxZ, Roof;
        public int Side;                        // 0 front (+Z), 1 right (+X), 2 back, 3 left
        public float Across;                    // the ladder's middle along that side
        public float Low, High;                 // how far the ladder stands out from the edge at its foot and at its top
        public bool Ladder;                     // the model has one of its own
        public readonly List<Vector4> Legs = new List<Vector4>();            // x, z, half width, height
        public float HalfX, HalfZ;              // of everything

        public Vector3 Out { get { return Side == 0 ? Vector3.forward : Side == 1 ? Vector3.right : Side == 2 ? Vector3.back : Vector3.left; } }
        public Vector3 Along { get { return Side == 0 || Side == 2 ? Vector3.right : Vector3.forward; } }
        public float Edge { get { return Side == 0 ? MaxZ : Side == 1 ? MaxX : Side == 2 ? -MinZ : -MinX; } }

        public static TowerShape Of(GunModel m, TowerSettings s)
        {
            TowerShape t = new TowerShape();
            // level surfaces by height, 10 cm apart
            float[] area = new float[400];
            EachTriangle(m, s.scale, delegate(Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                float big = n.magnitude, y = (a.y + b.y + c.y) / 3f;
                if (big > 1e-7f && Mathf.Abs(n.y) > big * 0.85f && y > 1.6f && y < 39f) area[(int)(y * 10f)] += big * 0.5f;
            });
            float most = 0f;
            for (int i = 1; i < 399; i++) most = Mathf.Max(most, area[i - 1] + area[i] + area[i + 1]);
            if (most < 0.5f && s.floor <= 0f) throw new InvalidOperationException("no platform found on the watchtower");
            // the roof can be as big as the platform: the lowest one counts
            int level = 1;
            while (level < 398 && area[level - 1] + area[level] + area[level + 1] < most * 0.4f) level++;
            while (level < 398 && area[level + 1] > area[level]) level++;
            float low = level * 0.1f - 0.1f, high = level * 0.1f + 0.2f, top = 0f;
            t.MinX = t.MinZ = 1000f; t.MaxX = t.MaxZ = -1000f;
            EachTriangle(m, s.scale, delegate(Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                float y = (a.y + b.y + c.y) / 3f;
                if (Mathf.Abs(n.y) <= n.magnitude * 0.85f || y < low || y > high) return;
                top = Mathf.Max(top, y);
                Vector3 l = Vector3.Min(a, Vector3.Min(b, c)), h = Vector3.Max(a, Vector3.Max(b, c));
                t.MinX = Mathf.Min(t.MinX, l.x); t.MinZ = Mathf.Min(t.MinZ, l.z); t.MaxX = Mathf.Max(t.MaxX, h.x); t.MaxZ = Mathf.Max(t.MaxZ, h.z);
            });
            t.Floor = s.floor > 0f ? s.floor : top;
            if (s.left != 0f) t.MinX = -Mathf.Abs(s.left);
            if (s.right != 0f) t.MaxX = Mathf.Abs(s.right);
            if (s.back != 0f) t.MinZ = -Mathf.Abs(s.back);
            if (s.front != 0f) t.MaxZ = Mathf.Abs(s.front);
            if (t.Floor < 1.5f || t.MaxX - t.MinX < 1f || t.MaxZ - t.MinZ < 1f) throw new InvalidOperationException("the watchtower's platform is too small: " + (t.MaxX - t.MinX) + " by " + (t.MaxZ - t.MinZ) + " at " + t.Floor);

            t.FindLadder(m, s);
            t.FindRest(m, s.scale);
            return t;
        }

        void FindLadder(GunModel m, TowerSettings s)
        {
            Bounds b = new Bounds();
            foreach (GunPart p in m.Parts)
            {
                if (!p.Name.StartsWith("Ladder", StringComparison.OrdinalIgnoreCase)) continue;
                Bounds one = new Bounds();
                one.SetMinMax(p.Low * s.scale, p.High * s.scale);
                if (Ladder) b.Encapsulate(one); else b = one;
                Ladder = true;
            }
            string[] names = { "front", "right", "back", "left" };
            int given = Array.IndexOf(names, s.ladder.ToLowerInvariant());
            if (Ladder)
            {
                float x = (b.center.x - (MinX + MaxX) * 0.5f) / (MaxX - MinX), z = (b.center.z - (MinZ + MaxZ) * 0.5f) / (MaxZ - MinZ);
                Side = Mathf.Abs(x) > Mathf.Abs(z) ? (x > 0f ? 1 : 3) : (z > 0f ? 0 : 2);
                Across = Vector3.Dot(b.center, Along);
            }
            else Side = Gap(m, s.scale, out Across);
            if (given >= 0) { Side = given; if (!Ladder) Across = s.ladderAt; }
            // the hole in the rail has to lie on the platform
            float from = (Side == 0 || Side == 2 ? MinX : MinZ) + 0.45f, to = (Side == 0 || Side == 2 ? MaxX : MaxZ) - 0.45f;
            Across = Mathf.Clamp(Across, from, to);
            Low = High = Ladder ? 0f : 0.12f;
            if (!Ladder) return;
            Low = High = -10f;
            foreach (GunPart p in m.Parts)
            {
                if (!p.Name.StartsWith("Ladder", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (Vector3 v in p.pos)
                {
                    Vector3 at = (v + p.Pivot) * s.scale;
                    float o = Vector3.Dot(at, Out) - Edge;
                    if (at.y < Floor * 0.3f) Low = Mathf.Max(Low, o);
                    if (at.y > Floor * 0.7f && at.y < Floor + 0.1f) High = Mathf.Max(High, o);
                }
            }
            if (Low < -9f) Low = High;
            if (High < -9f) High = Low;
            Low = Mathf.Clamp(Low, 0f, 2f); High = Mathf.Clamp(High, 0f, 1f);
        }

        // the widest opening in the rail
        int Gap(GunModel m, float scale, out float across)
        {
            bool[][] full = new bool[4][];
            for (int i = 0; i < 4; i++) full[i] = new bool[200];
            EachTriangle(m, scale, delegate(Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 l = Vector3.Min(a, Vector3.Min(b, c)), h = Vector3.Max(a, Vector3.Max(b, c));
                if (h.y < Floor + 0.3f || l.y > Floor + 1.1f) return;
                for (int side = 0; side < 4; side++)
                {
                    bool z = side == 0 || side == 2;
                    float edge = side == 0 ? MaxZ : side == 1 ? MaxX : side == 2 ? MinZ : MinX, near = z ? l.z : l.x, far = z ? h.z : h.x;
                    if (near > edge + 0.3f || far < edge - 0.3f) continue;
                    int from = Mathf.Clamp((int)(((z ? l.x : l.z) + 10f) * 10f), 0, 199), to = Mathf.Clamp((int)(((z ? h.x : h.z) + 10f) * 10f), 0, 199);
                    for (int i = from; i <= to; i++) full[side][i] = true;
                }
            });
            int best = 2;
            float widest = 0.55f;
            across = (MinX + MaxX) * 0.5f;
            for (int k = 0; k < 4; k++)
            {
                int side = (k + 2) % 4;                                          // from behind when they are equal
                bool z = side == 0 || side == 2;
                int from = (int)(((z ? MinX : MinZ) + 10f) * 10f), to = (int)(((z ? MaxX : MaxZ) + 10f) * 10f), start = from;
                for (int i = from; i <= to + 1; i++)
                {
                    if (i <= to && !full[side][i]) continue;
                    float wide = (i - start) * 0.1f;
                    if (wide > widest + 0.05f) { widest = wide; best = side; across = (start + i) * 0.05f - 10f; }
                    start = i + 1;
                }
            }
            return best;
        }

        void FindRest(GunModel m, float scale)
        {
            float[] x = new float[4], z = new float[4];
            bool[] any = new bool[4];
            float roof = 1000f;
            float midX = (MinX + MaxX) * 0.5f, midZ = (MinZ + MaxZ) * 0.5f;
            foreach (GunPart p in m.Parts)
            {
                bool ladder = p.Name.StartsWith("Ladder", StringComparison.OrdinalIgnoreCase);
                foreach (Vector3 v in p.pos)
                {
                    Vector3 at = (v + p.Pivot) * scale;
                    HalfX = Mathf.Max(HalfX, Mathf.Abs(at.x)); HalfZ = Mathf.Max(HalfZ, Mathf.Abs(at.z));
                    if (at.y > Floor + 1.5f && Mathf.Abs(at.x - midX) < (MaxX - MinX) * 0.35f && Mathf.Abs(at.z - midZ) < (MaxZ - MinZ) * 0.35f) roof = Mathf.Min(roof, at.y);
                    if (ladder || at.y > 1f) continue;
                    int k = (at.x > midX ? 1 : 0) + (at.z > midZ ? 2 : 0);
                    if (!any[k] || Mathf.Abs(at.x - midX) + Mathf.Abs(at.z - midZ) > Mathf.Abs(x[k] - midX) + Mathf.Abs(z[k] - midZ)) { x[k] = at.x; z[k] = at.z; any[k] = true; }
                }
            }
            if (roof > Floor + 1.95f && roof < Floor + 3.5f) Roof = roof;
            for (int k = 0; k < 4; k++)
                if (any[k]) Legs.Add(new Vector4(x[k] - Mathf.Sign(x[k] - midX) * 0.12f, z[k] - Mathf.Sign(z[k] - midZ) * 0.12f, 0.14f, Mathf.Min(2.2f, Floor - 0.1f)));
        }

        delegate void Triangle(Vector3 a, Vector3 b, Vector3 c);
        static void EachTriangle(GunModel m, float scale, Triangle each)
        {
            foreach (GunPart p in m.Parts)
                foreach (int[] t in p.tris)
                    for (int i = 0; i + 2 < t.Length; i += 3) each((p.pos[t[i]] + p.Pivot) * scale, (p.pos[t[i + 1]] + p.Pivot) * scale, (p.pos[t[i + 2]] + p.Pivot) * scale);
        }
    }

    // The watchtower. It is climbed with the game's own walking: near the ladder, pressing towards it lifts, pressing away lowers, letting go holds.
    // Nothing is remembered from one frame to the next, so the player can never be stuck in it.
    public class PropsTower
    {
        static PropsTower now;
        TowerShape shape;
        TowerSettings settings;
        Transform root;
        Collider looks;                         // the model itself, for pellets only
        float stepY, reach;
        static float freeUntil, blockedSince, lastClimb;
        const int Edge = 10;                    // the game's layer for the edges of the map: hunters stop there, pellets do not

        public static void Install(Harmony h)
        {
            Props.Need(AccessTools.Field(typeof(HunterMovement), "horizontalVelocity"), "HunterMovement.horizontalVelocity");
            Props.Need(AccessTools.Field(typeof(HunterMovement), "verticalVelocity"), "HunterMovement.verticalVelocity");
            Props.Need(AccessTools.Field(typeof(HunterMovement), "controller"), "HunterMovement.controller");
            Props.Need(AccessTools.Field(typeof(HunterMovement), "look"), "HunterMovement.look");
            h.Patch(Props.Need(AccessTools.Method(typeof(HunterMovement), "Update"), "HunterMovement.Update"), Props.Mine(typeof(PropsTower), "BeforeMove"), null, null, Props.Mine(typeof(PropsTower), "AfterMove"), null);
            h.Patch(Props.Need(AccessTools.Method(typeof(HunterMovement), "Footstep"), "HunterMovement.Footstep"), Props.Mine(typeof(PropsTower), "BeforeStep"));
            h.Patch(Props.Need(AccessTools.PropertyGetter(typeof(HunterMovement), "Grounded"), "HunterMovement.Grounded"), null, Props.Mine(typeof(PropsTower), "AfterGrounded"));
            h.Patch(Props.Need(AccessTools.Method(typeof(HunterMovement), "Push"), "HunterMovement.Push"), null, Props.Mine(typeof(PropsTower), "AfterPush"));
        }

        public static PropsTower Build(PropsScene on)
        {
            GunModel raw = Props.Raw("watchtower");
            if (raw == null) return null;
            PropsTower t = new PropsTower();
            t.settings = Props.Settings<TowerSettings>("watchtower");
            TowerShape s = t.shape = TowerShape.Of(raw, t.settings);
            // room for the one who climbs as well
            float extra = Mathf.Max(s.Low, s.High) + 0.9f, x = s.HalfX, z = s.HalfZ;
            if (s.Side == 1 || s.Side == 3) x = Mathf.Max(x, s.Edge + extra); else z = Mathf.Max(z, s.Edge + extra);
            PropsGround.Spot spot = on.Ground.Tower(x, z);
            if (spot == null) { Plugin.Log.LogWarning("No good place for the watchtower on " + on.Map); return null; }
            on.TowerSpot = spot;

            t.root = new GameObject("Watchtower").transform;
            t.root.SetParent(on.transform, false);
            t.root.position = spot.At;
            t.root.rotation = Quaternion.Euler(0f, spot.Yaw, 0f);
            GameObject model = PropModel.Make("watchtower", t.root, 0);
            if (model == null) { UnityEngine.Object.Destroy(t.root.gameObject); return null; }
            model.transform.localScale = Vector3.one * t.settings.scale;
            Props.Shadows(model, true);
            t.Solid(raw);
            if (!s.Ladder) t.OwnLadder();
            t.reach = Mathf.Max(x, z) + 1.5f;
            now = t;
            Plugin.Log.LogInfo(string.Format("Watchtower at {0}, platform {1:0.00} m up, {2:0.0} by {3:0.0} m, ladder {4}{5}", spot.At, s.Floor, s.MaxX - s.MinX, s.MaxZ - s.MinZ, new string[] { "in front", "on the right", "behind", "on the left" }[s.Side], s.Ladder ? "" : " (built by the mod)"));
            return t;
        }

        void Solid(GunModel raw)
        {
            TowerShape s = shape;
            float midX = (s.MinX + s.MaxX) * 0.5f, midZ = (s.MinZ + s.MaxZ) * 0.5f, wide = s.MaxX - s.MinX, deep = s.MaxZ - s.MinZ;
            Box("Platform", 0, new Vector3(midX, s.Floor - 0.15f, midZ), new Vector3(wide, 0.3f, deep));
            for (int side = 0; side < 4; side++)
            {
                bool z = side == 0 || side == 2;
                float edge = side == 0 ? s.MaxZ - 0.05f : side == 1 ? s.MaxX - 0.05f : side == 2 ? s.MinZ + 0.05f : s.MinX + 0.05f;
                float from = z ? s.MinX : s.MinZ, to = z ? s.MaxX : s.MaxZ;
                if (side == s.Side) { Rail(z, edge, from, s.Across - 0.48f); Rail(z, edge, s.Across + 0.48f, to); }
                else Rail(z, edge, from, to);
            }
            if (s.Roof > 0f) Box("Roof", Edge, new Vector3(midX, s.Roof + 0.1f, midZ), new Vector3(wide, 0.2f, deep));
            foreach (Vector4 l in s.Legs)
            {
                // not in the way of the ladder
                Vector3 at = new Vector3(l.x, l.w * 0.5f, l.y);
                if (Mathf.Abs(Vector3.Dot(at, s.Along) - s.Across) < 0.5f && Vector3.Dot(at, s.Out) > s.Edge - 0.2f) continue;
                Box("Leg", Edge, at, new Vector3(l.z * 2f, l.w, l.z * 2f));
            }
            // posts of the roof, which stand on the platform: the foot of each, as high as a hunter
            foreach (GunPart p in raw.Parts)
            {
                if (!p.Name.StartsWith("RoofPost", StringComparison.OrdinalIgnoreCase)) continue;
                for (int half = 0; half < 2; half++)
                {
                    Bounds b = new Bounds();
                    bool any = false;
                    foreach (Vector3 v in p.pos)
                    {
                        Vector3 at = (v + p.Pivot) * settings.scale;
                        if (at.z > midZ != (half == 1) || at.y > s.Floor + 1f) continue;
                        if (any) b.Encapsulate(at); else { b = new Bounds(at, Vector3.zero); any = true; }
                    }
                    if (any) Box("Post", Edge, new Vector3(b.center.x, s.Floor + 1f, b.center.z), new Vector3(b.size.x, 2f, b.size.z));
                }
            }
            // pellets meet what is there to see
            CharacterController player = null;
            HunterMovement who = UnityEngine.Object.FindFirstObjectByType<HunterMovement>();
            if (who != null) player = who.GetComponent<CharacterController>();
            foreach (GunPart p in raw.Parts)
            {
                Mesh m = new Mesh();
                m.name = "Watchtower solid";
                if (p.pos.Length > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.vertices = p.pos;
                int n = 0;
                foreach (int[] k in p.tris) n += k.Length;
                int[] all = new int[n];
                n = 0;
                foreach (int[] k in p.tris) { k.CopyTo(all, n); n += k.Length; }
                m.triangles = all;
                GameObject go = new GameObject("Solid " + p.Name);
                go.layer = 1;
                go.transform.SetParent(root, false);
                go.transform.localPosition = p.Pivot * settings.scale;
                go.transform.localScale = Vector3.one * settings.scale;
                MeshCollider c = go.AddComponent<MeshCollider>();
                c.sharedMesh = m;
                c.excludeLayers = 1 << 9;
                if (player != null) Physics.IgnoreCollision(player, c, true);
                looks = c;
            }
        }

        void Rail(bool alongX, float edge, float from, float to)
        {
            if (to - from < 0.08f) return;
            float y = shape.Floor + settings.wall * 0.5f - 0.1f, mid = (from + to) * 0.5f;
            Box("Rail", Edge, alongX ? new Vector3(mid, y, edge) : new Vector3(edge, y, mid), alongX ? new Vector3(to - from, settings.wall + 0.2f, 0.1f) : new Vector3(0.1f, settings.wall + 0.2f, to - from));
        }

        void Box(string name, int layer, Vector3 at, Vector3 size)
        {
            GameObject go = new GameObject(name);
            go.layer = layer;
            go.transform.SetParent(root, false);
            go.transform.localPosition = at;
            go.AddComponent<BoxCollider>().size = size;
        }

        // a ladder of the game's own planks
        void OwnLadder()
        {
            HunterCamp home = HunterCamp.ByIndex(0);
            MeshRenderer wood = Props.WoodOf(home, "Bench");
            if (wood == null) wood = Props.WoodOf(home, "Power Plank");
            if (wood == null) return;
            GameObject go = new GameObject("Ladder");
            go.transform.SetParent(root, false);
            go.transform.localPosition = shape.Out * (shape.Edge + 0.06f) + shape.Along * shape.Across;
            go.transform.localRotation = Quaternion.LookRotation(shape.Out, Vector3.up);
            float high = shape.Floor + 0.9f;
            Props.Wood(go.transform, wood, new Vector3(-0.27f, high * 0.5f - 0.15f, 0f), new Vector3(0.07f, high + 0.3f, 0.07f));
            Props.Wood(go.transform, wood, new Vector3(0.27f, high * 0.5f - 0.15f, 0f), new Vector3(0.07f, high + 0.3f, 0.07f));
            for (float y = 0.3f; y < shape.Floor - 0.05f; y += 0.33f) Props.Wood(go.transform, wood, new Vector3(0f, y, 0f), new Vector3(0.5f, 0.05f, 0.05f));
        }

        // ---- climbing

        // the hunter in the tower's own space: x across the ladder, y above the ground, z outwards from the platform's edge
        bool Where(Vector3 p, out Vector3 at)
        {
            at = Vector3.zero;
            Vector3 d = p - root.position;
            if (d.x * d.x + d.z * d.z > reach * reach || d.y > shape.Floor + 3f) return false;
            d = Quaternion.Inverse(root.rotation) * d;
            at = new Vector3(Vector3.Dot(d, shape.Along) - shape.Across, d.y, Vector3.Dot(d, shape.Out) - shape.Edge);
            return true;
        }

        public static void BeforeMove(HunterMovement __instance, HunterLook ___look, CharacterController ___controller, ref Vector3 ___horizontalVelocity, ref float ___verticalVelocity, out bool __state)
        {
            __state = false;
            PropsTower t = now;
            if (t == null) return;
            if (t.root == null) { now = null; return; }
            Vector3 at;
            if (!t.Where(__instance.transform.position, out at)) return;
            try { __state = t.Climb(__instance, ___look, ___controller, at, ref ___horizontalVelocity, ref ___verticalVelocity); }
            catch (Exception e) { Plugin.Once("climbing the watchtower", e); now = null; }
            // the keys are ours for this one step; the game puts its own moves on top of it otherwise
            if (__state) HunterMovement.Rooted = true;
        }

        // on the ladder is not in mid-jump, which has a mission of its own
        public static void AfterGrounded(ref bool __result) { if (!__result && now != null && Time.time - lastClimb < 0.1f) __result = true; }

        // a blast, the eagle or the saucer's beam tears the climber off
        public static void AfterPush() { if (now != null) freeUntil = Time.time + 1.3f; }

        public static void AfterMove(bool __state) { if (__state) HunterMovement.Rooted = false; }

        bool Climb(HunterMovement who, HunterLook look, CharacterController body, Vector3 at, ref Vector3 along, ref float up)
        {
            float dt = Time.deltaTime, line = Mathf.Lerp(shape.Low, shape.High, at.y / shape.Floor) + 0.42f;
            if (dt <= 0f || HunterMovement.Rooted || who.Seat != null || body == null || !body.enabled) return false;
            if (at.y < -0.6f || at.y > shape.Floor + 0.4f || Mathf.Abs(at.x) > 0.7f || at.z > line + 0.6f || at.z < -0.45f) return false;
            Vector2 keys = Vector2.zero;
            Keyboard k = Keyboard.current;
            bool listens = look != null && look.InputActive && k != null;
            if (listens)
            {
                if (k.wKey.isPressed) keys.y += 1f;
                if (k.sKey.isPressed) keys.y -= 1f;
                if (k.dKey.isPressed) keys.x += 1f;
                if (k.aKey.isPressed) keys.x -= 1f;
            }
            Vector3 wish = Vector3.ClampMagnitude(who.transform.right * keys.x + who.transform.forward * keys.y, 1f);
            Vector3 outwards = root.rotation * shape.Out, across = root.rotation * shape.Along;
            float towards = -Vector3.Dot(wish, outwards);
            bool grounded = body.isGrounded, above = at.y >= shape.Floor - 0.04f;
            if (listens && k.spaceKey.wasPressedThisFrame && !grounded) freeUntil = Time.time + 1.3f;
            if (Time.time < freeUntil && !grounded) return false;

            float rise, go = Mathf.Clamp((line - at.z) * 8f, -2.5f, 2.5f);
            if (above)
            {
                // standing on the platform, or about to step on it or off it
                if (at.z < 0.1f && (grounded || at.y > shape.Floor)) return false;
                if (towards > 0.2f) { bool over = at.y >= shape.Floor + 0.06f; rise = over ? 0f : settings.climb * 0.6f; go = over ? -2.4f : go; }
                else if (towards < -0.2f) rise = at.z > 0.34f ? -settings.climb : 0f;
                else { rise = 0f; go = at.z < 0.34f ? go : 0f; }
            }
            else if (grounded)
            {
                if (towards < 0.35f || at.y > 1f) return false;
                rise = settings.climb;
            }
            else if (at.y < 1.2f && towards <= 0.2f) return false;      // low enough to drop
            else rise = towards > 0.2f ? settings.climb : towards < -0.2f ? -settings.climb : 0f;

            along = outwards * go + across * Mathf.Clamp(-at.x * 8f, -2f, 2f);
            up = rise - Physics.gravity.y * dt;
            Unblock(rise, body.velocity.y);
            if (Mathf.Abs(at.y - stepY) > 0.5f) { stepY = at.y; Knock(who.transform.position, 0.05f); }
            return true;
        }

        // If something of the model still holds the climber up, pellets may as well fly through it.
        void Unblock(float rise, float real)
        {
            bool fresh = Time.time - lastClimb > 0.1f;
            lastClimb = Time.time;
            if (fresh || rise < 1f || real > rise * 0.3f || looks == null || !looks.enabled) { blockedSince = Time.time; return; }
            if (Time.time - blockedSince < 0.6f) return;
            foreach (MeshCollider c in root.GetComponentsInChildren<MeshCollider>()) c.enabled = false;
            Plugin.Log.LogWarning("The watchtower's model stood in the way of its ladder");
        }

        static void Knock(Vector3 at, float volume)
        {
            HuntAudio a = HuntAudio.Instance;
            if (a != null) a.PlayAt(a.WoodStep, at, volume, UnityEngine.Random.Range(0.92f, 1.08f), 2f);
        }

        // boards sound like boards
        public static bool BeforeStep(HunterMovement __instance, bool run, float loudness, float ___footstepVolume)
        {
            PropsTower t = now;
            Vector3 at;
            if (t == null || t.root == null || !t.Where(__instance.transform.position, out at) || at.y < t.shape.Floor - 0.2f) return true;
            Knock(__instance.transform.position, loudness * ___footstepVolume * (run ? 1.3f : 1f));
            return false;
        }
    }
}
