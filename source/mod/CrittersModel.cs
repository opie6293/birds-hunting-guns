using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace HuntGuns
{
    // Our bird model as one mesh that bends with the game's six bird bones, in the units of the game's bird.
    // The model has its wings spread flat to both sides, beak towards +Z. Parts named WingLeft... and WingRight... are wings, the rest is body;
    // a model in one piece works too: then everything far enough from the middle is wing.
    public sealed class BirdSkin
    {
        const int Trunk = 0, Head = 1, InnerL = 2, OuterL = 3, InnerR = 4, OuterR = 5;

        public Vector3[] Points, Normals;
        public Vector2[] Uv;
        public int[] Materials;                     // one for each list of triangles
        public int[][] Triangles;
        public Vector3 Shoulder, Elbow, Tip, Neck, Skull, Bill, Body;       // right side
        public float HeadRadius, BodyRadius, PerchHeight;
        BoneWeight[] weights;

        public BirdSkin(GunModel model, BirdLook look, float span)
        {
            List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            List<Vector2> t = new List<Vector2>();
            List<int> side = new List<int>();       // -1 left wing, 1 right wing, 0 body, 2 hangs on the body but says nothing about its shape
            SortedDictionary<int, List<int>> tris = new SortedDictionary<int, List<int>>();
            Vector3 pivot = new Vector3(float.MaxValue, 0f, 0f);
            bool wings = false;
            foreach (GunPart p in model.Parts)
            {
                if (p.pos == null) throw new InvalidOperationException("the model was already given away");
                int s = Starts(p.Name, "WingLeft") ? -1 : Starts(p.Name, "WingRight") ? 1 : Starts(p.Name, "Tail") || Starts(p.Name, "Leg") || Starts(p.Name, "Foot") ? 2 : 0;
                if (s == 1 || s == -1)
                {
                    wings = true;
                    Vector3 q = new Vector3(Mathf.Abs(p.Pivot.x), p.Pivot.y, p.Pivot.z);
                    if (q.x < pivot.x) pivot = q;
                }
                int first = v.Count;
                for (int i = 0; i < p.pos.Length; i++) { v.Add(p.pos[i] + p.Pivot); n.Add(p.nor[i]); t.Add(p.uv[i]); side.Add(s); }
                for (int m = 0; m < p.tris.Length; m++)
                {
                    List<int> list;
                    if (!tris.TryGetValue(p.MaterialIds[m], out list)) tris[p.MaterialIds[m]] = list = new List<int>();
                    foreach (int i in p.tris[m]) list.Add(first + i);
                }
            }
            if (v.Count == 0 || tris.Count == 0) throw new InvalidDataException("the bird has no shape");

            float half = 0f;
            for (int i = 0; i < v.Count; i++) half = Mathf.Max(half, Mathf.Abs(v[i].x));
            if (!wings)
            {
                float trunk = look.shoulder != null ? look.shoulder[0] : half * 0.12f;
                for (int i = 0; i < v.Count; i++) if (side[i] == 0 && Mathf.Abs(v[i].x) > trunk) side[i] = v[i].x < 0f ? -1 : 1;
                pivot.x = 0f;
            }

            // ---- where the joints are, in the model's metres
            if (look.shoulder != null) Shoulder = Vec(look.shoulder);
            else if (pivot.x > half * 0.01f && pivot.x < half * 0.5f) Shoulder = pivot;
            else
            {
                float inner = float.MaxValue;
                for (int i = 0; i < v.Count; i++) if (IsWing(side[i])) inner = Mathf.Min(inner, Mathf.Abs(v[i].x));
                inner = Mathf.Max(inner, half * 0.02f);
                Shoulder = Mean(v, side, inner, inner + half * 0.1f, new Vector3(inner, 0f, 0f));
                Shoulder.x = inner + half * 0.02f;
            }
            float reach = half - Shoulder.x;
            if (reach <= half * 0.2f) throw new InvalidDataException("the wings are not spread");

            // wings that do not lie flat are laid flat, for the game moves them from there
            if (look.wingLift != 0f || look.wingSweep != 0f)
                for (int i = 0; i < v.Count; i++)
                {
                    if (!IsWing(side[i])) continue;
                    Vector3 joint = side[i] > 0 ? Shoulder : Flip(Shoulder);
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.04f, 0.06f, (Mathf.Abs(v[i].x) - Shoulder.x) / reach));
                    Quaternion q = Quaternion.Slerp(Quaternion.identity, Quaternion.Euler(0f, -look.wingSweep * side[i], -look.wingLift * side[i]), a);
                    v[i] = joint + q * (v[i] - joint);
                    n[i] = q * n[i];
                }
            Tip = Shoulder;
            for (int i = 0; i < v.Count; i++) if (IsWing(side[i]) && Mathf.Abs(v[i].x) > Tip.x) Tip = new Vector3(Mathf.Abs(v[i].x), v[i].y, v[i].z);
            reach = Tip.x - Shoulder.x;
            if (look.elbow != null) Elbow = Vec(look.elbow);
            else
            {
                float x = Shoulder.x + reach * 0.47f;
                Elbow = Mean(v, side, x - reach * 0.06f, x + reach * 0.06f, Vector3.Lerp(Shoulder, Tip, 0.47f));
                Elbow.x = x;
            }

            float back = float.MaxValue, low = float.MaxValue;
            Bill = new Vector3(0f, 0f, float.MinValue);
            for (int i = 0; i < v.Count; i++)
            {
                if (!IsWing(side[i])) low = Mathf.Min(low, v[i].y);
                if (side[i] != 0) continue;
                back = Mathf.Min(back, v[i].z);
                if (v[i].z > Bill.z) Bill = new Vector3(0f, v[i].y, v[i].z);
            }
            if (back == float.MaxValue) throw new InvalidDataException("the bird has no body");
            float headLong = Mathf.Clamp((Bill.z - back) * 0.24f, half * 0.1f, half * 0.22f);
            if (look.neck != null) { Neck = Vec(look.neck); headLong = Mathf.Max(0.01f, Bill.z - Neck.z); }
            else
            {
                Neck = new Vector3(0f, 0f, Bill.z - headLong);
                Bounds b; if (Box(v, side, Neck.z - headLong * 0.25f, Neck.z + headLong * 0.25f, out b)) Neck.y = b.center.y;
            }
            Bounds head, chest;
            if (!Box(v, side, Neck.z + headLong * 0.15f, Bill.z - headLong * 0.35f, out head)) head = new Bounds(Vector3.Lerp(Neck, Bill, 0.5f), Vector3.one * headLong * 0.5f);
            Skull = new Vector3(0f, head.center.y, head.center.z);
            if (!Box(v, side, Shoulder.z - half * 0.14f, Shoulder.z + half * 0.06f, out chest)) chest = new Bounds(new Vector3(0f, Shoulder.y, Shoulder.z), Vector3.one * half * 0.2f);

            // ---- which bone holds which point
            weights = new BoneWeight[v.Count];
            for (int i = 0; i < v.Count; i++)
            {
                float a = 0f, o = 0f, h = 0f;
                if (IsWing(side[i]))
                {
                    float d = Mathf.Abs(v[i].x) - Shoulder.x, e = Elbow.x - Shoulder.x;
                    a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.04f * reach, 0.06f * reach, d));
                    o = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(e - 0.12f * reach, e + 0.12f * reach, d));
                }
                else if (side[i] == 0) h = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Neck.z - 0.3f * headLong, Neck.z + 0.3f * headLong, v[i].z));
                bool right = side[i] == 1;
                if (o > 0f) weights[i] = Two(right ? InnerR : InnerL, right ? OuterR : OuterL, o);
                else if (a > 0f) weights[i] = Two(Trunk, right ? InnerR : InnerL, a);
                else weights[i] = Two(Trunk, Head, h);
            }

            // ---- from the model's metres to the game's units, its middle where the game's birds have theirs
            float scale = span * 0.5f / Tip.x;               // from the wings as they lie now
            Vector3 middle = new Vector3(0f, chest.center.y, Shoulder.z - 0.04f / scale);
            for (int i = 0; i < v.Count; i++) v[i] = (v[i] - middle) * scale;
            Shoulder = (Shoulder - middle) * scale; Elbow = (Elbow - middle) * scale; Tip = (Tip - middle) * scale;
            Neck = (Neck - middle) * scale; Skull = (Skull - middle) * scale; Bill = (Bill - middle) * scale;
            Body = new Vector3(0f, 0f, Shoulder.z - 0.065f);
            BodyRadius = Mathf.Clamp(chest.extents.y * scale, 0.075f, 0.12f);
            HeadRadius = Mathf.Clamp(Mathf.Max(head.extents.y, head.extents.z) * scale, 0.045f, 0.07f);
            PerchHeight = Mathf.Clamp((middle.y - low) * scale, 0.055f, 0.16f);

            Points = v.ToArray(); Normals = n.ToArray(); Uv = t.ToArray();
            // the white rim round a bird on the ground is drawn round the last list only: the biggest goes there
            List<KeyValuePair<int, List<int>>> lists = new List<KeyValuePair<int, List<int>>>(tris);
            lists.Sort(delegate(KeyValuePair<int, List<int>> l, KeyValuePair<int, List<int>> r) { return l.Value.Count != r.Value.Count ? l.Value.Count.CompareTo(r.Value.Count) : l.Key.CompareTo(r.Key); });
            Materials = new int[lists.Count]; Triangles = new int[lists.Count][];
            for (int i = 0; i < lists.Count; i++) { Materials[i] = lists[i].Key; Triangles[i] = lists[i].Value.ToArray(); }
        }

        static bool Starts(string name, string with) { return name.StartsWith(with, StringComparison.OrdinalIgnoreCase); }
        static bool IsWing(int side) { return side == 1 || side == -1; }
        static Vector3 Vec(float[] f) { return new Vector3(f[0], f[1], f[2]); }
        static Vector3 Flip(Vector3 v) { return new Vector3(-v.x, v.y, v.z); }

        static BoneWeight Two(int a, int b, float ofB)
        {
            BoneWeight w = new BoneWeight();
            bool swap = ofB > 0.5f;                 // the heavier one first, for graphics settings that only look at that one
            w.boneIndex0 = swap ? b : a; w.weight0 = swap ? ofB : 1f - ofB;
            w.boneIndex1 = swap ? a : b; w.weight1 = swap ? 1f - ofB : ofB;
            return w;
        }

        static Vector3 Mean(List<Vector3> v, List<int> side, float from, float to, Vector3 otherwise)
        {
            Vector3 sum = Vector3.zero; int n = 0;
            for (int i = 0; i < v.Count; i++)
            {
                float x = Mathf.Abs(v[i].x);
                if (!IsWing(side[i]) || x < from || x > to) continue;
                sum += new Vector3(x, v[i].y, v[i].z); n++;
            }
            return n == 0 ? otherwise : sum / n;
        }

        static bool Box(List<Vector3> v, List<int> side, float from, float to, out Bounds box)
        {
            box = new Bounds(); bool any = false;
            for (int i = 0; i < v.Count; i++)
            {
                if (side[i] != 0 || v[i].z < from || v[i].z > to) continue;
                if (any) box.Encapsulate(v[i]); else { box = new Bounds(v[i], Vector3.zero); any = true; }
            }
            return any;
        }

        public Mesh Mesh(string name)
        {
            Mesh m = new Mesh();
            m.name = name;
            if (Points.Length > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.vertices = Points; m.normals = Normals; m.uv = Uv;
            bool several = Triangles.Length > 1;
            m.subMeshCount = Triangles.Length + (several ? 1 : 0);
            List<int> all = new List<int>();
            for (int i = 0; i < Triangles.Length; i++) { m.SetTriangles(Triangles[i], i); all.AddRange(Triangles[i]); }
            // The game draws the pale line round a dead bird on the last part only, so a bird of several materials gets a last part that is all of it.
            if (several) m.SetTriangles(all, Triangles.Length);
            m.boneWeights = weights;
            m.RecalculateBounds();
            m.tangents = Outwards(all);
            return m;                               // stays readable: the bag takes its picture of a dead bird from it
        }

        // That line is pushed outwards along the tangents, where the game keeps normals without hard edges.
        Vector4[] Outwards(List<int> all)
        {
            Dictionary<Vector3, Vector3> sum = new Dictionary<Vector3, Vector3>();
            for (int i = 0; i < all.Count; i += 3)
            {
                Vector3 a = Points[all[i]], b = Points[all[i + 1]], c = Points[all[i + 2]], n = Vector3.Cross(b - a, c - a), s;
                for (int k = 0; k < 3; k++) { Vector3 p = Points[all[i + k]]; sum.TryGetValue(p, out s); sum[p] = s + n; }
            }
            Vector4[] t = new Vector4[Points.Length];
            for (int i = 0; i < t.Length; i++)
            {
                Vector3 s;
                sum.TryGetValue(Points[i], out s);
                s = s.sqrMagnitude > 1e-16f ? s / s.magnitude : Normals[i];
                t[i] = new Vector4(s.x, s.y, s.z, 1f);
            }
            return t;
        }

        public string[] MaterialNames(GunModel model)
        {
            string[] s = new string[Materials.Length];
            for (int i = 0; i < s.Length; i++) s[i] = model.MaterialName(Materials[i]);
            return s;
        }

        // The bird with its wings folded as the game folds them, see Duck.ApplyWingPose.
        public Vector3[] Folded()
        {
            Matrix4x4[] m = new Matrix4x4[6];
            m[Trunk] = m[Head] = Matrix4x4.identity;
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 shoulder = s > 0 ? Shoulder : Flip(Shoulder), elbow = s > 0 ? Elbow : Flip(Elbow);
                Matrix4x4 inner = Matrix4x4.TRS(shoulder, Quaternion.Euler(0f, 82f * s, -8f * s), Vector3.one);
                m[s > 0 ? InnerR : InnerL] = inner * Matrix4x4.Translate(-shoulder);
                m[s > 0 ? OuterR : OuterL] = inner * Matrix4x4.TRS(elbow - shoulder, Quaternion.Euler(0f, 12f * s, 0f), Vector3.one * 0.55f) * Matrix4x4.Translate(-elbow);
            }
            Vector3[] v = new Vector3[Points.Length];
            for (int i = 0; i < v.Length; i++)
                v[i] = m[weights[i].boneIndex0].MultiplyPoint3x4(Points[i]) * weights[i].weight0 + m[weights[i].boneIndex1].MultiplyPoint3x4(Points[i]) * weights[i].weight1;
            return v;
        }
    }

    // Draws a model for the messages and the boss bar, in the manner of the game's own bird pictures: from the side, looking right, flat light, pale rim.
    public static class CritterPicture
    {
        const int Wide = 372, High = 256, Fine = 2, Edge = 5;

        public static Texture2D Draw(Vector3[] points, Vector2[] uv, int[][] triangles, string[] materials, string folder, Color plain, Quaternion turned)
        {
            // the eye looks from +x: z runs to the right, y up, the greater x is nearer
            int w = Wide * Fine, h = High * Fine;
            Vector3[] p = new Vector3[points.Length];
            Vector3 low = Vector3.one * float.MaxValue, high = Vector3.one * float.MinValue;
            for (int i = 0; i < p.Length; i++) { p[i] = turned * points[i]; low = Vector3.Min(low, p[i]); high = Vector3.Max(high, p[i]); }
            float room = (Edge + 3) * Fine;
            float scale = Mathf.Min((w - 2f * room) / Mathf.Max(high.z - low.z, 1e-4f), (h - 2f * room) / Mathf.Max(high.y - low.y, 1e-4f));
            Vector3 mid = (low + high) * 0.5f;
            for (int i = 0; i < p.Length; i++) p[i] = new Vector3((p[i].z - mid.z) * scale + w * 0.5f, (p[i].y - mid.y) * scale + h * 0.5f, p[i].x * scale);

            float[] near = new float[w * h];
            Color[] shown = new Color[w * h];
            for (int i = 0; i < near.Length; i++) near[i] = float.MinValue;
            Vector3 lamp = new Vector3(0.3f, 0.75f, 0.6f).normalized;                       // screen: right, up, towards the eye
            for (int m = 0; m < triangles.Length; m++)
            {
                int tw = 0, th = 0;
                Color32[] skin = Skin(folder, materials[m], out tw, out th);
                int[] t = triangles[m];
                for (int k = 0; k + 2 < t.Length; k += 3)
                {
                    Vector3 a = p[t[k]], b = p[t[k + 1]], c = p[t[k + 2]];
                    float area = (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y);
                    if (Mathf.Abs(area) < 1e-6f) continue;
                    Vector3 up = Vector3.Cross(b - a, c - a).normalized;
                    if (up.z < 0f) up = -up;
                    float light = 0.5f + 0.6f * Mathf.Max(0f, Vector3.Dot(up, lamp));
                    int x0 = Mathf.Max(0, Mathf.CeilToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - 0.5f)), x1 = Mathf.Min(w - 1, Mathf.FloorToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - 0.5f));
                    int y0 = Mathf.Max(0, Mathf.CeilToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)) - 0.5f)), y1 = Mathf.Min(h - 1, Mathf.FloorToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y)) - 0.5f));
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float px = x + 0.5f, py = y + 0.5f;
                            float u = ((b.x - px) * (c.y - py) - (c.x - px) * (b.y - py)) / area, v = ((c.x - px) * (a.y - py) - (a.x - px) * (c.y - py)) / area, q = 1f - u - v;
                            if (u < 0f || v < 0f || q < 0f) continue;
                            float depth = a.z * u + b.z * v + c.z * q;
                            int at = y * w + x;
                            if (depth <= near[at]) continue;
                            near[at] = depth;
                            Color colour = plain;
                            if (skin != null)
                            {
                                Vector2 on = uv[t[k]] * u + uv[t[k + 1]] * v + uv[t[k + 2]] * q;
                                colour = skin[Mathf.Min(th - 1, (int)(Mathf.Repeat(on.y, 1f) * th)) * tw + Mathf.Min(tw - 1, (int)(Mathf.Repeat(on.x, 1f) * tw))];
                            }
                            shown[at] = new Color(Mathf.Min(1f, colour.r * light), Mathf.Min(1f, colour.g * light), Mathf.Min(1f, colour.b * light), 1f);
                        }
                }
            }

            // smaller, and the rim round it
            Color[] small = new Color[Wide * High];
            for (int y = 0; y < High; y++)
                for (int x = 0; x < Wide; x++)
                {
                    Color sum = Color.clear;
                    for (int i = 0; i < Fine * Fine; i++) sum += shown[(y * Fine + i / Fine) * w + x * Fine + i % Fine];
                    small[y * Wide + x] = sum / (Fine * Fine);                              // colour times cover
                }
            Color32[] done = new Color32[Wide * High];
            Color rim = new Color(0.88f, 0.9f, 0.91f);
            for (int y = 0; y < High; y++)
                for (int x = 0; x < Wide; x++)
                {
                    Color c = small[y * Wide + x];
                    float edge = 0f;
                    if (c.a < 0.999f)
                        for (int j = -Edge; j <= Edge; j++)
                            for (int i = -Edge; i <= Edge; i++)
                            {
                                int nx = x + i, ny = y + j;
                                if (nx < 0 || ny < 0 || nx >= Wide || ny >= High) continue;
                                edge = Mathf.Max(edge, small[ny * Wide + nx].a * Mathf.Clamp01(Edge + 0.5f - Mathf.Sqrt(i * i + j * j)));
                            }
                    float back = edge * (1f - c.a), all = c.a + back;
                    if (all <= 0f) { done[y * Wide + x] = new Color32(224, 230, 232, 0); continue; }
                    done[y * Wide + x] = new Color((c.r + rim.r * back) / all, (c.g + rim.g * back) / all, (c.b + rim.b * back) / all, all);
                }
            Texture2D made = new Texture2D(Wide, High, TextureFormat.RGBA32, true);
            made.SetPixels32(done);
            made.wrapMode = TextureWrapMode.Clamp;
            made.filterMode = FilterMode.Trilinear;
            made.Apply(true, true);
            made.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return made;
        }

        // the colours of a material, or null: then it is drawn in one colour
        static Color32[] Skin(string folder, string material, out int w, out int h)
        {
            w = h = 0;
            string file = GunModel.Real(Path.Combine(folder, material + "_color")) + ".png";
            if (!File.Exists(file)) return null;
            Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!t.LoadImage(File.ReadAllBytes(file))) return null;
                w = t.width; h = t.height;
                return t.GetPixels32();
            }
            finally { UnityEngine.Object.Destroy(t); }
        }
    }
}
