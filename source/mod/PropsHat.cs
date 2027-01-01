using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace HuntGuns
{
    // props/cowboy_hat/prop.json
    [Serializable]
    public class HatSettings
    {
        public float crown = 0.6f;              // the crown is made this wide, so that it goes over these round heads (metres on the hunter)
        public float most = 1.15f;              // but the brim never wider than this
        public float scale;                     // instead of both: a plain factor
        public float up = 0.02f, back;          // from where the old hat sits
        public float tilt = -4f;                // degrees; below 0 the brim is lifted in front
        public float tint = 0.22f;              // how much of the camp's colour is in it
    }

    // Cowboy hats instead of the camp's caps. The cap is part of the hunter's own body mesh, which the game keeps in graphics memory only. So the body
    // is read once from the game's file and made again without the cap; the hat then hangs on the head bone. In a fall it stays on, as the cap does.
    public static class PropsHat
    {
        const float Metres = 126f;              // from the body mesh's own unit to metres on a hunter of normal size
        static readonly Vector3 Rest = new Vector3(0f, 0.00115f, 0.0134f);       // where the brim of the cap meets the head, in the body's own space: +Z up, -Y to the front
        static HatSettings set;
        static FieldInfo body, looks;
        static Mesh bare;
        static Matrix4x4 toHead;
        static int headBone;
        static bool tried, portraitFailed;
        static float scale;
        static Bounds size;

        public static void Install(Harmony h)
        {
            body = Props.Need(AccessTools.Field(typeof(CampHat), "body"), "CampHat.body");
            h.Patch(Props.Need(AccessTools.Method(typeof(CampHat), "Show", new Type[] { typeof(Component), typeof(HunterCamp) }), "CampHat.Show"), null, Props.Mine(typeof(PropsHat), "AfterShow"));
            if (!Props.OwnHat.Value) return;
            try
            {
                looks = Props.Need(AccessTools.Field(typeof(HunterPortrait), "looks"), "HunterPortrait.looks");
                foreach (string f in new string[] { "camp", "block", "commands" }) Props.Need(AccessTools.Field(typeof(HunterPortrait), f), "HunterPortrait." + f);
                h.Patch(Props.Need(AccessTools.Method(typeof(HunterPortrait), "Put"), "HunterPortrait.Put"), Props.Mine(typeof(PropsHat), "BeforePut"));
            }
            catch (Exception e) { Plugin.Log.LogWarning("The face on the screen keeps its cap: " + e.Message); }
        }

        // Always the same for one hunt: the player by choice, of the computer hunters about every second one, but at least one.
        public static bool Wears(int camp)
        {
            if (NetSession.IsMultiplayer) return false;
            if (camp == 0) return Props.On(Props.OwnHat);
            if (!Props.On(Props.BotHats)) return false;
            long hunt = GameSession.Loaded != null ? GameSession.Loaded.created / 10000000L : 1;
            uint k = (uint)(hunt ^ (hunt >> 17)) * 2654435761u;
            return camp == 1 + (int)(k >> 8) % 3 || (k >> (20 + camp) & 1) != 0;
        }

        static bool Ready()
        {
            if (tried) return bare != null;
            GunModel m = PropModel.Load("cowboy_hat");
            if (m == null || PropModel.Like == null) return false;               // the guns are made a moment later than the first hunters on some maps
            tried = true;
            set = Props.Settings<HatSettings>("cowboy_hat");
            GunModel raw = Props.Raw("cowboy_hat");
            size = Props.Size(raw, null);
            scale = Fit(raw);
            BodyFile.Body b = BodyFile.Read(Path.Combine(Application.dataPath, "resources.assets"), "BirdHunter_Humanoid");
            bare = b.Make();
            headBone = b.Head;
            toHead = b.HeadFromBody;
            Plugin.Log.LogInfo(string.Format("Cowboy hat: {0:0.00} m wide, {1} of {2} triangles of the hunter's body are the old cap", size.size.x * scale, b.Removed, b.All));
            return true;
        }

        // how much larger than the model: the crown decides, it has to go over the head
        static float Fit(GunModel m)
        {
            if (set.scale > 0f) return set.scale;
            float cut = Mathf.Lerp(Mathf.Max(0f, size.min.y), size.max.y, 0.45f), low = 1000f, high = -1000f;
            foreach (GunPart p in m.Parts)
                foreach (Vector3 v in p.pos)
                {
                    Vector3 at = v + p.Pivot;
                    if (at.y < cut) continue;
                    low = Mathf.Min(low, at.x); high = Mathf.Max(high, at.x);
                }
            float crown = high > low ? high - low : size.size.x * 0.5f;
            // brims that are rolled up at the sides reach into that height: then the usual proportion
            if (crown > size.size.x * 0.75f) crown = size.size.x * 0.5f;
            return Mathf.Min(set.crown / crown, set.most / Mathf.Max(0.01f, size.size.x));
        }

        public static void AfterShow(Component hunter, HunterCamp camp)
        {
            if (hunter == null || camp == null || !Wears(camp.Index)) return;
            try { if (!Dress(hunter, camp)) { if (!tried) HatLater.On(hunter, camp); } }
            catch (Exception e) { Plugin.Once("cowboy hat", e); }
        }

        internal static bool Dress(Component hunter, HunterCamp camp)
        {
            if (hunter == null || camp == null || !Ready()) return false;
            CampHat cap = hunter.GetComponentInChildren<CampHat>(true);
            SkinnedMeshRenderer skin = cap != null ? body.GetValue(cap) as SkinnedMeshRenderer : null;
            if (skin == null || skin.sharedMesh == null) return true;
            if (skin.sharedMesh == bare) return true;                            // has one already
            Transform[] bones = skin.bones;
            if (skin.sharedMesh.vertexCount != bare.vertexCount || headBone >= bones.Length || bones[headBone] == null || bones[headBone].name != "Head")
            {
                Plugin.Log.LogWarning("Another kind of hunter, he keeps his cap");
                return true;
            }
            GameObject hat = PropModel.Make("cowboy_hat", bones[headBone], skin.gameObject.layer);
            if (hat == null) return true;
            Transform t = hat.transform;
            // from the body's space (+Z up, -Y to the front) into the head bone's
            Vector3 up = toHead.MultiplyVector(Vector3.forward), front = toHead.MultiplyVector(Vector3.down);
            t.localRotation = Quaternion.LookRotation(front, up) * Quaternion.Euler(set.tilt, 0f, 0f);
            t.localPosition = toHead.MultiplyPoint3x4(Rest + new Vector3(0f, set.back, set.up) / Metres);
            t.localScale = Vector3.one * (scale / Metres);
            MaterialPropertyBlock tint = new MaterialPropertyBlock();
            tint.SetColor("_BaseColor", Color.Lerp(Color.white, camp.Color, set.tint));
            foreach (MeshRenderer r in hat.GetComponentsInChildren<MeshRenderer>())
            {
                r.shadowCastingMode = skin.shadowCastingMode;
                r.receiveShadows = skin.receiveShadows;
                r.SetPropertyBlock(tint);
            }
            skin.sharedMesh = bare;
            return true;
        }

        // ---- the face on the screen: it is drawn piece by piece, the cap is one of them

        static Mesh face;
        static Texture[] facePictures;
        static readonly int ModelId = Shader.PropertyToID("_FaceModel"), MapId = Shader.PropertyToID("_FaceUseMap"), TintId = Shader.PropertyToID("_FaceTint"), GlossId = Shader.PropertyToID("_FaceGloss"), MainId = Shader.PropertyToID("_MainTex");

        public static bool BeforePut(HunterPortrait __instance, string piece, Matrix4x4 at, MaterialPropertyBlock ___block, CommandBuffer ___commands, int ___camp)
        {
            if (portraitFailed || piece != "Hat" || !Wears(___camp)) return true;
            try
            {
                if (face == null && !MakeFace()) return true;
                Material look = ((Material[])looks.GetValue(null))[___camp];
                ___block.SetFloat(GlossId, 0.05f);
                ___block.SetMatrix(ModelId, at);
                ___block.SetFloat(MapId, 1f);
                HunterCamp c = HunterCamp.ByIndex(___camp);
                ___block.SetColor(TintId, c != null ? Color.Lerp(Color.white, c.Color, set.tint) : Color.white);
                for (int i = 0; i < facePictures.Length; i++)
                {
                    if (facePictures[i] != null) ___block.SetTexture(MainId, facePictures[i]);
                    ___commands.DrawMesh(face, Matrix4x4.identity, look, i, 0, ___block);
                }
                // the other pieces share the block
                ___block.SetTexture(MainId, look.GetTexture(MainId));
                ___block.SetColor(TintId, Color.white);
                return false;
            }
            catch (Exception e) { portraitFailed = true; Plugin.Once("cowboy hat on the screen", e); return true; }
        }

        // The hat in the face's own measure: one unit is 1.26 m, +Y up, -Z to the front, turned the other way round like all its pieces.
        static bool MakeFace()
        {
            if (!Ready()) { if (tried) portraitFailed = true; return false; }
            GunModel raw = Props.Raw("cowboy_hat"), shown = PropModel.Load("cowboy_hat");
            List<Vector3> pos = new List<Vector3>(), nor = new List<Vector3>();
            List<Vector2> uv = new List<Vector2>();
            List<Color> colour = new List<Color>();
            List<int[]> subs = new List<int[]>();
            List<Texture> pictures = new List<Texture>();
            float k = scale / (Metres * 0.01f);
            Quaternion turn = Quaternion.Euler(set.tilt, 0f, 0f);
            foreach (GunPart p in raw.Parts)
            {
                int first = pos.Count;
                for (int i = 0; i < p.pos.Length; i++)
                {
                    Vector3 v = turn * (p.pos[i] + p.Pivot) * k, n = turn * p.nor[i];
                    pos.Add(new Vector3(v.x, v.y + Rest.z * 100f + set.up / 1.26f, -v.z + Rest.y * 100f + set.back / 1.26f));
                    nor.Add(new Vector3(n.x, n.y, -n.z));
                    uv.Add(p.uv[i]);
                    colour.Add(new Color(1f, 1f, 1f, 0f));
                }
                for (int s = 0; s < p.tris.Length; s++)
                {
                    int[] t = new int[p.tris[s].Length];
                    for (int i = 0; i + 2 < t.Length; i += 3) { t[i] = first + p.tris[s][i]; t[i + 1] = first + p.tris[s][i + 2]; t[i + 2] = first + p.tris[s][i + 1]; }
                    subs.Add(t);
                    pictures.Add(shown.MaterialFor(p.MaterialIds[s], PropModel.Like).GetTexture("_BaseMap"));
                }
            }
            Mesh m = new Mesh();
            m.name = "Face Cowboy hat";
            m.hideFlags = HideFlags.HideAndDontSave;
            if (pos.Count > 65535) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(pos); m.SetNormals(nor); m.SetUVs(0, uv); m.SetColors(colour);
            m.subMeshCount = subs.Count;
            for (int i = 0; i < subs.Count; i++) m.SetTriangles(subs[i], i);
            m.RecalculateBounds();
            // the little picture ends 0.42 to the sides and at 1.57: a big hat is drawn smaller there
            float foot = Rest.z * 100f, side = Mathf.Min(1f, 0.8f / m.bounds.size.x), high = Mathf.Min(1f, (1.55f - foot) / Mathf.Max(0.01f, m.bounds.max.y - foot));
            for (int i = 0; i < pos.Count; i++) pos[i] = new Vector3(pos[i].x * side, foot + (pos[i].y - foot) * high, pos[i].z * side);
            m.SetVertices(pos);
            m.RecalculateBounds();
            facePictures = pictures.ToArray();
            face = m;
            return true;
        }
    }

    // Hunters can be dressed before the guns are made, whose material the hat borrows.
    class HatLater : MonoBehaviour
    {
        Component hunter;
        HunterCamp camp;
        float until;

        public static void On(Component hunter, HunterCamp camp)
        {
            HatLater h = hunter.gameObject.AddComponent<HatLater>();
            h.hunter = hunter;
            h.camp = camp;
            h.until = Time.realtimeSinceStartup + 20f;
        }

        void Update()
        {
            bool done = true;
            try { done = PropsHat.Dress(hunter, camp) || Time.realtimeSinceStartup > until; }
            catch (Exception e) { Plugin.Once("cowboy hat", e); }
            if (done) Destroy(this);
        }
    }

    // Reads one skinned mesh from a Unity file of this game's version (22). Anything unexpected is an error, and the hunters keep their caps.
    static class BodyFile
    {
        public class Body
        {
            public Vector3[] Pos, Nor;
            public Vector4[] Tan;
            public Vector2[] Uv;
            public float[] Weights;
            public int[] Bones, Tris;
            public Matrix4x4[] Bind;
            public int Head, Removed, All;
            public Matrix4x4 HeadFromBody { get { return Bind[Head]; } }

            public Mesh Make()
            {
                Mesh m = new Mesh();
                m.name = "BirdHunter without cap";
                m.vertices = Pos;
                if (Nor != null) m.normals = Nor;
                if (Tan != null) m.tangents = Tan;
                if (Uv != null) m.uv = Uv;
                BoneWeight[] w = new BoneWeight[Pos.Length];
                for (int i = 0; i < w.Length; i++)
                {
                    w[i].weight0 = Weights[4 * i]; w[i].weight1 = Weights[4 * i + 1]; w[i].weight2 = Weights[4 * i + 2]; w[i].weight3 = Weights[4 * i + 3];
                    w[i].boneIndex0 = Bones[4 * i]; w[i].boneIndex1 = Bones[4 * i + 1]; w[i].boneIndex2 = Bones[4 * i + 2]; w[i].boneIndex3 = Bones[4 * i + 3];
                }
                m.boneWeights = w;
                m.bindposes = Bind;
                m.triangles = Tris;
                m.RecalculateBounds();
                m.UploadMeshData(true);
                m.hideFlags = HideFlags.DontUnloadUnusedAsset;
                return m;
            }
        }

        class Reader
        {
            public byte[] B;
            public int P;
            public bool Big;
            public byte U8() { return B[P++]; }
            ulong Num(int n)
            {
                ulong v = 0;
                for (int i = 0; i < n; i++) v |= (ulong)B[P + i] << (8 * (Big ? n - 1 - i : i));
                P += n;
                return v;
            }
            public int I16() { return (short)Num(2); }
            public int I32() { return (int)Num(4); }
            public long I64() { return (long)Num(8); }
            public float F32() { float f = BitConverter.ToSingle(B, P); P += 4; return f; }
            public void Align() { P = (P + 3) & ~3; }
            public void Zero() { while (B[P++] != 0) { } }
            public int Count(int each) { int n = I32(); if (n < 0 || (long)n * each > B.Length - P) throw Bad("list of " + n); return n; }
            public void Skip(int each) { int n = Count(each); P += n * each; }
            public string Text() { int n = Count(1); string s = Encoding.UTF8.GetString(B, P, n); P += n; Align(); return s; }
        }

        static Exception Bad(string what) { return new InvalidDataException("the game's body mesh is stored another way now: " + what); }

        static byte[] Part(FileStream f, long from, int n)
        {
            byte[] b = new byte[n];
            f.Position = from;
            int at = 0, got;
            while (at < n && (got = f.Read(b, at, n - at)) > 0) at += got;
            if (at < n) throw Bad("too short");
            return b;
        }

        public static Body Read(string file, string name)
        {
            using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                Reader r = new Reader();
                r.B = Part(f, 0, 48);
                r.Big = true;
                r.P = 8;
                int version = r.I32();
                r.P = 16;
                bool big = r.U8() != 0;
                r.P = 20;
                int meta = r.I32();
                r.I64();
                long data = r.I64();
                if (version != 22 || big || meta <= 0 || meta > 50000000) throw Bad("file version " + version);

                r.B = Part(f, 48, meta);
                r.P = 0;
                r.Big = false;
                r.Zero();
                r.I32();
                if (r.U8() != 0) throw Bad("type trees");
                int types = r.Count(23);
                int[] kinds = new int[types];
                for (int i = 0; i < types; i++)
                {
                    kinds[i] = r.I32();
                    r.U8();
                    r.I16();
                    if (kinds[i] == 114) r.P += 16;
                    r.P += 16;
                }
                int objects = r.Count(20);
                for (int i = 0; i < objects; i++)
                {
                    // the list is aligned to the file, which begins 48 bytes earlier: the same thing
                    r.Align();
                    r.I64();
                    long from = r.I64();
                    int length = r.I32(), type = r.I32();
                    if (type < 0 || type >= types || kinds[type] != 43 || length < 200) continue;
                    Reader head = new Reader();
                    head.B = Part(f, data + from, 4 + Math.Min(length - 4, 64));
                    int n = head.I32();
                    if (n != name.Length || Encoding.UTF8.GetString(head.B, 4, n) != name) continue;
                    return Body1(Part(f, data + from, length));
                }
                throw Bad("no " + name);
            }
        }

        static Body Body1(byte[] raw)
        {
            Reader r = new Reader();
            r.B = raw;
            r.Text();
            int subs = r.Count(48);
            if (subs != 1) throw Bad(subs + " pieces");
            r.P += 48 * subs;
            // faces that move would be lost
            if (r.Count(40) != 0 || r.Count(8) != 0 || r.Count(16) != 0 || r.Count(4) != 0) throw Bad("blend shapes");
            Body b = new Body();
            b.Bind = new Matrix4x4[r.Count(64)];
            for (int i = 0; i < b.Bind.Length; i++)
                for (int k = 0; k < 16; k++) b.Bind[i][k / 4, k % 4] = r.F32();
            r.Skip(4);
            r.I32();
            r.Skip(24);
            r.Skip(4);
            if (r.U8() != 0) throw Bad("compressed");
            r.P += 3;
            bool wide = r.I32() != 0;
            int bytes = r.Count(1), each = wide ? 4 : 2;
            b.Tris = new int[bytes / each];
            for (int i = 0; i < b.Tris.Length; i++) b.Tris[i] = wide ? BitConverter.ToInt32(raw, r.P + 4 * i) : BitConverter.ToUInt16(raw, r.P + 2 * i);
            r.P += bytes;
            r.Align();
            int corners = r.I32(), channels = r.Count(4);
            if (corners <= 0 || corners > 100000 || channels < 14) throw Bad("corners");
            byte[][] c = new byte[channels][];
            for (int i = 0; i < channels; i++) c[i] = new byte[] { r.U8(), r.U8(), r.U8(), (byte)(r.U8() & 15) };
            int size = r.Count(1), start = r.P;
            if (size == 0) throw Bad("corners in another file");
            // stream after stream, each begins on 16 bytes
            int[] stride = new int[4], at = new int[4];
            foreach (byte[] k in c) if (k[3] != 0) { if (k[0] > 3) throw Bad("stream"); stride[k[0]] = Math.Max(stride[k[0]], k[1] + Width(k[2]) * k[3]); }
            int offset = 0;
            for (int i = 0; i < 4; i++) { stride[i] = (stride[i] + 3) & ~3; at[i] = offset; offset = (offset + stride[i] * corners + 15) & ~15; }
            if (at[3] + stride[3] * corners > size) throw Bad("corner data");
            Func<int, int, float[]> floats = delegate(int channel, int want)
            {
                byte[] k = c[channel];
                if (k[3] == 0) return null;
                if (k[3] < want || (k[2] != 0 && k[2] != 1)) throw Bad("channel " + channel);
                float[] o = new float[corners * want];
                for (int i = 0; i < corners; i++)
                    for (int j = 0; j < want; j++)
                    {
                        int p = start + at[k[0]] + stride[k[0]] * i + k[1] + j * Width(k[2]);
                        o[i * want + j] = k[2] == 0 ? BitConverter.ToSingle(raw, p) : Half(BitConverter.ToUInt16(raw, p));
                    }
                return o;
            };
            float[] pos = floats(0, 3), nor = floats(1, 3), tan = floats(2, 4), uv = floats(4, 2);
            b.Weights = floats(12, 4);
            byte[] bi = c[13];
            if (pos == null || b.Weights == null || bi[3] < 4 || (bi[2] != 10 && bi[2] != 11)) throw Bad("weights");
            b.Bones = new int[corners * 4];
            b.Pos = new Vector3[corners];
            if (nor != null) b.Nor = new Vector3[corners];
            if (tan != null) b.Tan = new Vector4[corners];
            if (uv != null) b.Uv = new Vector2[corners];
            for (int i = 0; i < corners; i++)
            {
                b.Pos[i] = new Vector3(pos[3 * i], pos[3 * i + 1], pos[3 * i + 2]);
                if (nor != null) b.Nor[i] = new Vector3(nor[3 * i], nor[3 * i + 1], nor[3 * i + 2]);
                if (tan != null) b.Tan[i] = new Vector4(tan[4 * i], tan[4 * i + 1], tan[4 * i + 2], tan[4 * i + 3]);
                if (uv != null) b.Uv[i] = new Vector2(uv[2 * i], uv[2 * i + 1]);
                for (int j = 0; j < 4; j++)
                {
                    int k = BitConverter.ToInt32(raw, start + at[bi[0]] + stride[bi[0]] * i + bi[1] + 4 * j);
                    if (k < 0 || k >= b.Bind.Length) throw Bad("bone " + k);
                    b.Bones[4 * i + j] = k;
                }
            }
            TakeOffCap(b);
            return b;
        }

        static int Width(int format) { return format == 1 || format == 4 || format == 5 || format == 8 || format == 9 ? 2 : format == 2 || format == 3 || format == 6 || format == 7 ? 1 : 4; }

        static float Half(ushort h)
        {
            int e = h >> 10 & 31, m = h & 1023;
            float v = e == 0 ? m / 16777216f : e == 31 ? 0f : (1f + m / 1024f) * Mathf.Pow(2f, e - 15);
            return (h & 0x8000) != 0 ? -v : v;
        }

        // The cap: the loose pieces that lie wholly above the forehead and hang on one bone only, the head.
        static void TakeOffCap(Body b)
        {
            int n = b.Pos.Length;
            int[] root = new int[n];
            Dictionary<Vector3, int> same = new Dictionary<Vector3, int>();
            for (int i = 0; i < n; i++) { int k; if (same.TryGetValue(b.Pos[i], out k)) root[i] = k; else { root[i] = i; same[b.Pos[i]] = i; } }
            for (int i = 0; i < b.Tris.Length; i += 3) { Join(root, b.Tris[i], b.Tris[i + 1]); Join(root, b.Tris[i], b.Tris[i + 2]); }
            Dictionary<int, bool> cap = new Dictionary<int, bool>();
            int head = -1;
            float low = 1000f, high = -1000f;
            for (int i = 0; i < n; i++)
            {
                int k = Find(root, i);
                bool ok = b.Pos[i].z > 0.0132f && b.Weights[4 * i] > 0.99f, was;
                cap[k] = ok && (!cap.TryGetValue(k, out was) || was);
            }
            for (int i = 0; i < n; i++)
            {
                if (!cap[Find(root, i)]) continue;
                if (head < 0) head = b.Bones[4 * i]; else if (head != b.Bones[4 * i]) throw Bad("cap on two bones");
                low = Mathf.Min(low, b.Pos[i].x); high = Mathf.Max(high, b.Pos[i].x);
            }
            List<int> left = new List<int>(b.Tris.Length);
            for (int i = 0; i < b.Tris.Length; i += 3)
            {
                if (cap[Find(root, b.Tris[i])]) { b.Removed++; continue; }
                left.Add(b.Tris[i]); left.Add(b.Tris[i + 1]); left.Add(b.Tris[i + 2]);
            }
            b.All = b.Tris.Length / 3;
            b.Head = head;
            if (head < 0 || b.Removed < 50 || b.Removed > b.All / 8 || high - low < 0.005f || high - low > 0.009f) throw Bad("cap of " + b.Removed + " triangles, " + (high - low));
            b.Tris = left.ToArray();
        }

        static int Find(int[] root, int i) { while (root[i] != i) { root[i] = root[root[i]]; i = root[i]; } return i; }
        static void Join(int[] root, int a, int b) { a = Find(root, a); b = Find(root, b); if (a != b) root[b] = a; }
    }
}
