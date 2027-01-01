using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace HuntGuns
{
    // One movable piece of a gun. The mesh is made when it is first shown.
    public class GunPart
    {
        public string Name;
        public Vector3 Pivot;
        public int[] MaterialIds;
        public Vector3 Low, High;                // extent in rig space
        internal string label;
        internal Vector3[] pos, nor;
        internal Vector2[] uv;
        internal int[][] tris;
        Mesh mesh;

        // The same shape in one piece with rounded normals, for the white rim round something on sale. Only before Mesh is asked for.
        public Mesh Smooth()
        {
            if (pos == null) return null;
            Dictionary<Vector3, int> at = new Dictionary<Vector3, int>();
            List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            int[] now = new int[pos.Length];
            for (int i = 0; i < pos.Length; i++)
            {
                Vector3 key = new Vector3(Mathf.Round(pos[i].x * 20000f), Mathf.Round(pos[i].y * 20000f), Mathf.Round(pos[i].z * 20000f));
                int k;
                if (!at.TryGetValue(key, out k)) { at[key] = k = v.Count; v.Add(pos[i]); n.Add(Vector3.zero); }
                n[k] += nor[i];
                now[i] = k;
            }
            for (int i = 0; i < n.Count; i++) n[i] = n[i].normalized;
            List<int> t = new List<int>();
            foreach (int[] sub in tris) foreach (int i in sub) t.Add(now[i]);
            Mesh m = new Mesh();
            m.name = label + "_Hover";
            m.SetVertices(v); m.SetNormals(n); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            m.UploadMeshData(true);
            m.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return m;
        }

        public Mesh Mesh
        {
            get
            {
                if (mesh != null) return mesh;
                mesh = new Mesh();
                mesh.name = label;
                if (pos.Length > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.vertices = pos; mesh.normals = nor; mesh.uv = uv;
                mesh.subMeshCount = tris.Length;
                for (int i = 0; i < tris.Length; i++) mesh.SetTriangles(tris[i], i);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                mesh.UploadMeshData(true);
                mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
                pos = nor = null; uv = null; tris = null;
                return mesh;
            }
        }
    }

    // A .gun file with its pictures. Pictures are read when a part that needs them is first shown.
    public class GunModel
    {
        public readonly List<GunPart> Parts = new List<GunPart>();
        readonly Dictionary<string, GunPart> byName = new Dictionary<string, GunPart>();
        static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();     // by full path, shared by all guns
        string folder, id;
        string[] materialNames;
        Material[] materials;

        public GunPart Find(string part) { GunPart p; return byName.TryGetValue(part, out p) ? p : null; }

        public static GunModel Load(string folder, string file, string id)
        {
            GunModel g = new GunModel();
            g.folder = folder; g.id = id;
            using (BinaryReader r = new BinaryReader(new MemoryStream(File.ReadAllBytes(Path.Combine(folder, file)))))
            {
                if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "BGUN" || r.ReadInt32() != 1) throw new InvalidDataException("not a gun file: " + file);
                g.materialNames = new string[r.ReadInt32()];
                for (int i = 0; i < g.materialNames.Length; i++) g.materialNames[i] = Str(r);
                g.materials = new Material[g.materialNames.Length];
                int parts = r.ReadInt32();
                for (int p = 0; p < parts; p++)
                {
                    GunPart part = new GunPart();
                    part.Name = Str(r);
                    part.label = id + "_" + part.Name;
                    float[] pivot = Floats(r, 3);
                    part.Pivot = new Vector3(pivot[0], pivot[1], pivot[2]);
                    int n = r.ReadInt32();
                    part.pos = Vectors(Floats(r, 3 * n)); part.nor = Vectors(Floats(r, 3 * n));
                    float[] uv = Floats(r, 2 * n);
                    part.uv = new Vector2[n];
                    for (int i = 0; i < n; i++) part.uv[i] = new Vector2(uv[2 * i], uv[2 * i + 1]);
                    part.Low = Vector3.one * 100f; part.High = Vector3.one * -100f;
                    foreach (Vector3 v in part.pos) { part.Low = Vector3.Min(part.Low, v + part.Pivot); part.High = Vector3.Max(part.High, v + part.Pivot); }
                    int subs = r.ReadInt32();
                    part.MaterialIds = new int[subs];
                    part.tris = new int[subs][];
                    for (int s = 0; s < subs; s++)
                    {
                        part.MaterialIds[s] = r.ReadInt32();
                        int[] idx = new int[r.ReadInt32()];
                        Buffer.BlockCopy(r.ReadBytes(idx.Length * 4), 0, idx, 0, idx.Length * 4);
                        part.tris[s] = idx;
                    }
                    g.Parts.Add(part);
                    g.byName[part.Name] = part;
                }
            }
            return g;
        }

        // One of the game's guns has no such pictures, and its material then does not look at ours either: everything cloned from it would shine like glass.
        public static void UseMaps(Material m)
        {
            if (m.GetTexture("_MetallicGlossMap") != null) m.EnableKeyword("_METALLICSPECGLOSSMAP");
            if (m.GetTexture("_BumpMap") != null) m.EnableKeyword("_NORMALMAP");
            if (m.GetTexture("_OcclusionMap") != null) m.EnableKeyword("_OCCLUSIONMAP");
        }

        // Cloned from the game's own gun material so light, fog and shadows behave the same.
        public Material MaterialFor(int i, Material original)
        {
            if (materials[i] != null) return materials[i];
            Material m = new Material(original);
            string name = materialNames[i];
            m.name = id + "_" + name;
            Texture2D mask = Texture(name + "_mask", true);
            m.SetTexture("_BaseMap", Texture(name + "_color", false));
            m.SetTexture("_BumpMap", Texture(name + "_normal", true));
            m.SetTexture("_MetallicGlossMap", mask);
            m.SetTexture("_OcclusionMap", mask);
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_BumpScale", 1f);
            m.SetFloat("_Smoothness", 1f);
            m.SetFloat("_OcclusionStrength", 1f);
            m.SetTextureScale("_BaseMap", Vector2.one);
            m.SetTextureOffset("_BaseMap", Vector2.zero);
            UseMaps(m);
            m.hideFlags = HideFlags.DontUnloadUnusedAsset;
            materials[i] = m;
            return m;
        }

        public string MaterialName(int i) { return materialNames[i]; }

        // The same material with a finish's pictures, which lie in another folder.
        readonly Dictionary<string, Material> swapped = new Dictionary<string, Material>();
        public Material Swapped(int i, Material original, SwapData s, GunModel from)
        {
            string key = from.folder + "|" + i + "|" + s.color + "|" + s.mask + "|" + s.normal;
            Material m;
            if (swapped.TryGetValue(key, out m) && m != null) return m;
            m = new Material(MaterialFor(i, original));
            m.name = id + "_" + materialNames[i] + "_" + s.color;
            if (!string.IsNullOrEmpty(s.color)) m.SetTexture("_BaseMap", from.Texture(s.color + "_color", false));
            if (!string.IsNullOrEmpty(s.normal)) m.SetTexture("_BumpMap", from.Texture(s.normal + "_normal", true));
            if (!string.IsNullOrEmpty(s.mask))
            {
                Texture2D mask = from.Texture(s.mask + "_mask", true);
                m.SetTexture("_MetallicGlossMap", mask);
                m.SetTexture("_OcclusionMap", mask);
            }
            UseMaps(m);
            m.hideFlags = HideFlags.DontUnloadUnusedAsset;
            swapped[key] = m;
            return m;
        }

        // ---- pictures ahead of time: read on another thread, then made one a frame, so that nothing stops when a gun appears by itself

        public class Want { public string Path; public bool Linear; internal byte[] Data; internal volatile bool Read; }

        void Need(string name, bool linear, List<Want> all)
        {
            string path = Real(Path.Combine(folder, name));
            Texture2D t;
            if (textures.TryGetValue(path, out t) && t != null || all.Exists(delegate(Want w) { return w.Path == path; })) return;
            Want n = new Want();
            n.Path = path; n.Linear = linear;
            all.Add(n);
        }

        // what MaterialFor and Swapped will ask for
        public void Need(int i, SwapData s, GunModel from, List<Want> all)
        {
            string name = materialNames[i];
            Need(name + "_mask", true, all); Need(name + "_color", false, all); Need(name + "_normal", true, all);
            if (s == null || from == null) return;
            if (!string.IsNullOrEmpty(s.color)) from.Need(s.color + "_color", false, all);
            if (!string.IsNullOrEmpty(s.normal)) from.Need(s.normal + "_normal", true, all);
            if (!string.IsNullOrEmpty(s.mask)) from.Need(s.mask + "_mask", true, all);
        }

        public static void Fetch(List<Want> all)
        {
            if (all.Count == 0) return;
            Want[] list = all.ToArray();             // the other one gets shorter meanwhile
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                foreach (Want w in list)
                {
                    try { w.Data = ReadReady(w.Path); } catch (Exception) { }        // then it is read when it is needed, and complains there
                    w.Read = true;
                }
            });
        }

        // Every frame until it says yes.
        public static bool Fetched(List<Want> all)
        {
            while (all.Count > 0)
            {
                Want w = all[0];
                if (!w.Read) return false;
                all.RemoveAt(0);
                Texture2D t;
                if (w.Data == null || textures.TryGetValue(w.Path, out t) && t != null) continue;
                Keep(w.Path, Picture(w.Path, w.Linear, true, w.Data));
                return false;
            }
            return true;
        }

        static Texture2D Keep(string path, Texture2D t)
        {
            t.name = Path.GetFileName(path);
            textures[path] = t;
            return t;
        }

        // ----

        Texture2D Texture(string name, bool linear)
        {
            Texture2D t;
            string path = Real(Path.Combine(folder, name));
            if (textures.TryGetValue(path, out t) && t != null) return t;
            return Keep(path, Picture(path, linear, true, ReadReady(path)));
        }

        // Many parts and finishes wear the same picture. It is stored once; "same.txt" in the folder says which name means which file.
        static readonly Dictionary<string, Dictionary<string, string>> same = new Dictionary<string, Dictionary<string, string>>();
        public static string Real(string path)
        {
            string at = Path.GetDirectoryName(path), other;
            Dictionary<string, string> names;
            lock (same)                              // the gun pictures are drawn on another thread
            {
                if (!same.TryGetValue(at, out names))
                {
                    names = new Dictionary<string, string>();
                    string list = Path.Combine(at, "same.txt");
                    if (File.Exists(list))
                        foreach (string line in File.ReadAllLines(list)) { string[] p = line.Split('='); if (p.Length == 2) names[p[0].Trim()] = p[1].Trim(); }
                    same[at] = names;
                }
            }
            return Path.GetFullPath(names.TryGetValue(Path.GetFileName(path), out other) ? Path.Combine(at, other) : path);
        }

        // Reads <path>.bc, the graphics card's own format. Without it, reads <path>.png and writes the .bc for next time.
        static byte[] ReadReady(string path)
        {
            string ready = path + ".bc", source = path + ".png";
            return File.Exists(ready) && (!File.Exists(source) || File.GetLastWriteTimeUtc(ready) >= File.GetLastWriteTimeUtc(source)) ? File.ReadAllBytes(ready) : null;
        }

        static Texture2D Picture(string path, bool linear, bool repeat, byte[] all)
        {
            Texture2D t;
            string ready = path + ".bc";
            string source = path + ".png";
            if (all != null)
            {
                int w = BitConverter.ToInt32(all, 4), h = BitConverter.ToInt32(all, 8), mips = BitConverter.ToInt32(all, 12), format = BitConverter.ToInt32(all, 16);
                t = new Texture2D(w, h, (TextureFormat)format, mips, linear);
                System.Runtime.InteropServices.GCHandle pin = System.Runtime.InteropServices.GCHandle.Alloc(all, System.Runtime.InteropServices.GCHandleType.Pinned);
                try { t.LoadRawTextureData(new IntPtr(pin.AddrOfPinnedObject().ToInt64() + 20), all.Length - 20); }
                finally { pin.Free(); }
            }
            else
            {
                t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
                if (!t.LoadImage(File.ReadAllBytes(source))) throw new InvalidDataException("bad picture: " + path);
                if (!linear)
                {
                    // colours have nothing in the fourth channel: half the memory
                    Texture2D c = new Texture2D(t.width, t.height, TextureFormat.RGB24, true, false);
                    c.SetPixels32(t.GetPixels32());
                    c.Apply(true);
                    UnityEngine.Object.Destroy(t);
                    t = c;
                }
                t.Compress(true);
                try
                {
                    byte[] raw = t.GetRawTextureData();
                    using (BinaryWriter b = new BinaryWriter(File.Create(ready + ".new")))
                    {
                        b.Write(Encoding.ASCII.GetBytes("BCT1")); b.Write(t.width); b.Write(t.height); b.Write(t.mipmapCount); b.Write((int)t.format); b.Write(raw);
                    }
                    if (File.Exists(ready)) File.Delete(ready);
                    File.Move(ready + ".new", ready);
                }
                catch (Exception e) { Plugin.Once("picture cache", e); }
            }
            t.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            t.anisoLevel = 8;
            t.filterMode = FilterMode.Trilinear;
            t.Apply(false, true);
            t.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return t;
        }

        // Writes the ready-made pictures for a whole folder, so that the game never has to stop for it.
        public static int Bake(string folder)
        {
            int n = 0;
            foreach (string png in Directory.GetFiles(folder, "*.png"))
            {
                string path = png.Substring(0, png.Length - 4);
                if (Path.GetFileName(path) == "icon" || Real(path) != Path.GetFullPath(path)) continue;
                UnityEngine.Object.Destroy(Picture(path, !path.EndsWith("_color"), true, ReadReady(path)));
                n++;
            }
            return n;
        }

        public static Texture2D Icon(string path)
        {
            if (!File.Exists(path)) return null;
            Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            if (!t.LoadImage(File.ReadAllBytes(path))) return null;
            t.wrapMode = TextureWrapMode.Clamp;
            t.filterMode = FilterMode.Trilinear;
            t.ignoreMipmapLimit = true;
            t.Apply(true, true);
            t.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return t;
        }

        static string Str(BinaryReader r) { return Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32())); }

        static float[] Floats(BinaryReader r, int n)
        {
            float[] f = new float[n];
            byte[] b = r.ReadBytes(n * 4);
            if (b.Length != n * 4) throw new InvalidDataException("gun file is cut short");
            Buffer.BlockCopy(b, 0, f, 0, b.Length);
            return f;
        }

        static Vector3[] Vectors(float[] f)
        {
            Vector3[] v = new Vector3[f.Length / 3];
            for (int i = 0; i < v.Length; i++) v[i] = new Vector3(f[3 * i], f[3 * i + 1], f[3 * i + 2]);
            return v;
        }
    }
}
