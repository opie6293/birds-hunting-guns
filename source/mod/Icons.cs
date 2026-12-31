using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // The little picture of a gun (shop card, number slots, messages) drawn again from the parts that are on it.
    // Drawn by the processor on a worker thread from the .gun and .bc files, with the light icon.png was made with:
    // no camera, so the time of day, the weather and the graphics settings make no difference, and the game never waits for it.
    // A gun as it comes keeps its icon.png, and so does a gun whose picture cannot be drawn.
    public static class Icons
    {
        const int W = 512, H = 148, Fine = 3, Margin = 7, Edge = 4, Sharpest = 512, Kept = 40;

        // one visible part of the gun, in rig space
        struct Bit { public string File, Part; public Vector3 At; }

        sealed class Job { public int Gun; public string Name, Key; public List<Bit> Bits = new List<Bit>(); public Dictionary<string, string[]> Skins = new Dictionary<string, string[]>(); }

        // all of this is touched by the main thread only
        static readonly Dictionary<string, Texture2D> drawn = new Dictionary<string, Texture2D>();
        static readonly List<string> oldest = new List<string>();
        static readonly HashSet<string> failed = new HashSet<string>();
        static readonly Dictionary<int, Job> waiting = new Dictionary<int, Job>();       // the newest choice of each gun
        static bool working;

        // Every choice in the customize menu ends in GunCatalog.Changed, and every map begins with SemiAutoShotgun.Start.
        public static void Install(Harmony h)
        {
            try
            {
                System.Reflection.MethodInfo start = AccessTools.DeclaredMethod(typeof(SemiAutoShotgun), "Start");
                if (start == null) throw new MissingMethodException("SemiAutoShotgun", "Start");
                h.Patch(start, null, new HarmonyMethod(typeof(Icons).GetMethod("AfterStart")));
                GunCatalog.Changed += AfterChoice;
            }
            catch (Exception e) { Plugin.Once("gun pictures", e); }
        }

        public static void AfterStart() { RefreshAll(); }

        static void AfterChoice(CustomGun gun) { if (gun != null) Refresh(Cards.Of(gun.Kind)); }

        public static void RefreshAll()
        {
            try { foreach (GunVisual v in new List<GunVisual>(Cards.All)) Refresh(v); }
            catch (Exception e) { Plugin.Once("gun pictures", e); }
        }

        // Gives the gun the picture of its parts: at once if it was drawn before, else as soon as it is ready.
        public static void Refresh(GunVisual v)
        {
            if (v == null || v.Rig == null || v.Gun == null) return;
            PackGun g = v.Gun;
            try
            {
                if (g.Icon != null && AsItComes(g)) { v.Rig.icon = g.Icon; waiting.Remove(g.Info.gunId); return; }
                Job j = Describe(g);
                Texture2D t;
                if (drawn.TryGetValue(j.Key, out t) && t != null) { v.Rig.icon = t; waiting.Remove(j.Gun); return; }
                if (failed.Contains(j.Key)) { if (g.Icon != null) v.Rig.icon = g.Icon; return; }
                waiting[j.Gun] = j;
                Next();
            }
            catch (Exception e)
            {
                Plugin.Once("gun pictures", e);
                if (g.Icon != null) v.Rig.icon = g.Icon;
            }
        }

        static bool AsItComes(PackGun g)
        {
            foreach (string slot in g.SlotNames)
            {
                string id;
                if (g.Chosen.TryGetValue(slot, out id) && id != g.DefaultOf(slot)) return false;
            }
            return true;
        }

        static Job Describe(PackGun g)
        {
            Job j = new Job();
            j.Gun = g.Info.gunId; j.Name = g.Info.name;
            StringBuilder key = new StringBuilder(g.Info.id);
            foreach (PackGun.Piece p in g.Shown())
            {
                Bit b = new Bit();
                b.File = p.Key.Substring(0, p.Key.LastIndexOf('|')); b.Part = p.Part.Name; b.At = p.Part.Pivot + p.Shift;
                j.Bits.Add(b);
                key.Append('/').Append(Path.GetFileName(b.File)).Append(':').Append(b.Part);
                if (p.Shift != Vector3.zero) key.Append('@').Append(p.Shift.x.ToString("0.0000")).Append(',').Append(p.Shift.y.ToString("0.0000")).Append(',').Append(p.Shift.z.ToString("0.0000"));
            }
            PartData finish = g.Part("Finish");
            if (finish != null && finish.swaps != null)
            {
                string at = Path.GetDirectoryName(finish.path);
                foreach (SwapData s in finish.swaps) j.Skins[s.material] = new string[] { string.IsNullOrEmpty(s.color) ? null : Path.Combine(at, s.color), string.IsNullOrEmpty(s.mask) ? null : Path.Combine(at, s.mask) };
                key.Append('/').Append(finish.id);
            }
            j.Key = key.ToString();
            return j;
        }

        static void Next()
        {
            if (working || waiting.Count == 0) return;
            Job job = null;
            foreach (Job j in waiting.Values) { job = j; break; }
            waiting.Remove(job.Gun);
            if (drawn.ContainsKey(job.Key)) { Next(); return; }                // drawn while it waited
            working = true;
            SynchronizationContext main = SynchronizationContext.Current;      // Unity's own: runs what is posted on the main thread
            if (main == null || !ThreadPool.QueueUserWorkItem(delegate { Picture p = Try(job); main.Post(delegate { Done(job, p); }, null); })) Done(job, Try(job));
        }

        sealed class Picture { public Color32[] Pixels; public Exception Wrong; }

        static Picture Try(Job job)
        {
            Picture p = new Picture();
            try { p.Pixels = Draw(job.Bits, job.Skins); }
            catch (Exception e) { p.Wrong = e; }
            return p;
        }

        static void Done(Job job, Picture p)
        {
            working = false;
            bool missing = false;
            try
            {
                if (p.Wrong != null) throw p.Wrong;
                Texture2D t = new Texture2D(W, H, TextureFormat.RGBA32, false);
                t.name = "HuntGuns picture of " + job.Name;
                t.hideFlags = HideFlags.DontUnloadUnusedAsset;
                t.wrapMode = TextureWrapMode.Clamp;
                t.filterMode = FilterMode.Bilinear;
                t.SetPixels32(p.Pixels);
                t.Apply(false, true);
                drawn[job.Key] = t;
                oldest.Add(job.Key);
            }
            catch (FileNotFoundException)
            {
                // the .bc files are written when the gun is first put together: until then it keeps the picture it has
                missing = true;
            }
            catch (Exception e)
            {
                failed.Add(job.Key);
                Plugin.Once("picture of the " + job.Name, e);
            }
            GunVisual v = Cards.Of(job.Gun);
            if (v != null && !missing) Refresh(v);           // the choice may have changed again meanwhile
            Forget();
            Next();
        }

        static void Forget()
        {
            for (int i = 0; i < oldest.Count && oldest.Count > Kept; )
            {
                Texture2D t = drawn[oldest[i]];
                bool used = false;
                foreach (GunVisual v in Cards.All) if (v != null && v.Rig != null && v.Rig.icon == t) used = true;
                if (used) { i++; continue; }
                drawn.Remove(oldest[i]);
                oldest.RemoveAt(i);
                if (t != null) UnityEngine.Object.Destroy(t);
            }
        }

        // ---- the drawing. Nothing below touches the game: it runs on another thread.

        sealed class Sheet { public int Size, High; public float[] Colour; public byte[] Metal, Smooth; }

        sealed class Lump { public float[] Pos, Nor, Uv; public int[] Tris; public Sheet Sheet; public Vector3 At; public int First; }

        // Seen from the gun's left, muzzle to the left, as high or as wide as fits, with a white rim. First row = bottom.
        static Color32[] Draw(List<Bit> bits, Dictionary<string, string[]> skins)
        {
            List<Lump> lumps = Read(bits, skins);
            const int w = W * Fine, h = H * Fine;
            float lowY = 1e9f, highY = -1e9f, lowZ = 1e9f, highZ = -1e9f;
            int count = 0;
            foreach (Lump l in lumps)
            {
                l.First = count;
                count += l.Tris.Length / 3;
                foreach (int i in l.Tris)
                {
                    float y = l.Pos[3 * i + 1] + l.At.y, z = l.Pos[3 * i + 2] + l.At.z;
                    if (y < lowY) lowY = y; if (y > highY) highY = y;
                    if (z < lowZ) lowZ = z; if (z > highZ) highZ = z;
                }
            }
            if (count == 0 || !(highY > lowY) || !(highZ > lowZ)) throw new InvalidDataException("no parts to draw");
            float wide = Math.Max((highY - lowY) * (1f + 2f * Margin / H) * W / H, (highZ - lowZ) * (1f + 2f * Margin / W));
            float scale = w / wide, midY = (lowY + highY) * 0.5f, midZ = (lowZ + highZ) * 0.5f;

            // which triangle is in front at each point
            int[] front = new int[w * h];
            float[] depth = new float[w * h];
            for (int i = 0; i < front.Length; i++) { front[i] = -1; depth[i] = 1e9f; }
            foreach (Lump l in lumps)
                for (int t = 0; t < l.Tris.Length; t += 3)
                {
                    float ax, ay, bx, by, cx, cy, az, bz, cz;
                    Place(l, l.Tris[t], scale, midY, midZ, out ax, out ay, out az);
                    Place(l, l.Tris[t + 1], scale, midY, midZ, out bx, out by, out bz);
                    Place(l, l.Tris[t + 2], scale, midY, midZ, out cx, out cy, out cz);
                    float area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
                    if (Math.Abs(area) < 1e-7f) continue;
                    int x0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ax, Math.Min(bx, cx)) - 0.5f)), x1 = Math.Min(w - 1, (int)Math.Floor(Math.Max(ax, Math.Max(bx, cx)) - 0.5f));
                    int y0 = Math.Max(0, (int)Math.Ceiling(Math.Min(ay, Math.Min(by, cy)) - 0.5f)), y1 = Math.Min(h - 1, (int)Math.Floor(Math.Max(ay, Math.Max(by, cy)) - 0.5f));
                    float one = 1f / area;
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float px = x + 0.5f, py = y + 0.5f;
                            float a = ((bx - px) * (cy - py) - (by - py) * (cx - px)) * one, b = ((cx - px) * (ay - py) - (cy - py) * (ax - px)) * one, c = 1f - a - b;
                            if (a < 0f || b < 0f || c < 0f) continue;
                            float d = a * az + b * bz + c * cz;
                            int at = y * w + x;
                            if (d < depth[at]) { depth[at] = d; front[at] = l.First + t / 3; }
                        }
                }

            // colour, already spread over the final pixels
            float[] sum = new float[W * H * 4];
            Lump of = lumps[0];
            float[] rgb = new float[3];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int tri = front[y * w + x];
                    if (tri < 0) continue;
                    if (tri < of.First || tri >= of.First + of.Tris.Length / 3) foreach (Lump l in lumps) if (tri >= l.First && tri < l.First + l.Tris.Length / 3) { of = l; break; }
                    int t = (tri - of.First) * 3, i = of.Tris[t], j = of.Tris[t + 1], k = of.Tris[t + 2];
                    float ax, ay, bx, by, cx, cy, skip;
                    Place(of, i, scale, midY, midZ, out ax, out ay, out skip);
                    Place(of, j, scale, midY, midZ, out bx, out by, out skip);
                    Place(of, k, scale, midY, midZ, out cx, out cy, out skip);
                    float one = 1f / ((bx - ax) * (cy - ay) - (by - ay) * (cx - ax)), px = x + 0.5f, py = y + 0.5f;
                    float a = ((bx - px) * (cy - py) - (by - py) * (cx - px)) * one, b = ((cx - px) * (ay - py) - (cy - py) * (ax - px)) * one, c = 1f - a - b;
                    float nx = a * of.Nor[3 * i] + b * of.Nor[3 * j] + c * of.Nor[3 * k], ny = a * of.Nor[3 * i + 1] + b * of.Nor[3 * j + 1] + c * of.Nor[3 * k + 1], nz = a * of.Nor[3 * i + 2] + b * of.Nor[3 * j + 2] + c * of.Nor[3 * k + 2];
                    Light(of.Sheet, a * of.Uv[2 * i] + b * of.Uv[2 * j] + c * of.Uv[2 * k], a * of.Uv[2 * i + 1] + b * of.Uv[2 * j + 1] + c * of.Uv[2 * k + 1], nx, ny, nz, rgb);
                    int to = (y / Fine * W + x / Fine) * 4;
                    sum[to] += rgb[0]; sum[to + 1] += rgb[1]; sum[to + 2] += rgb[2]; sum[to + 3] += 1f;
                }
            return Rim(sum);
        }

        // screen: x to the right = towards the stock, y up; the eye is on the gun's left (-x)
        static void Place(Lump l, int i, float scale, float midY, float midZ, out float x, out float y, out float depth)
        {
            x = W * Fine * 0.5f - (l.Pos[3 * i + 2] + l.At.z - midZ) * scale;
            y = H * Fine * 0.5f + (l.Pos[3 * i + 1] + l.At.y - midY) * scale;
            depth = l.Pos[3 * i] + l.At.x;
        }

        // The white rim: the gun's outline made 4 pixels fatter, behind the gun.
        static Color32[] Rim(float[] sum)
        {
            const float full = Fine * Fine;
            float[] near = new float[(2 * Edge + 3) * (2 * Edge + 3)];
            for (int dy = -Edge - 1; dy <= Edge + 1; dy++)
                for (int dx = -Edge - 1; dx <= Edge + 1; dx++)
                    near[(dy + Edge + 1) * (2 * Edge + 3) + dx + Edge + 1] = Math.Min(1f, Math.Max(0f, Edge + 0.5f - (float)Math.Sqrt(dx * dx + dy * dy)));
            float[] cover = new float[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    float a = sum[(y * W + x) * 4 + 3] / full;
                    if (a <= 0f) continue;
                    for (int dy = -Edge - 1; dy <= Edge + 1; dy++)
                    {
                        int ty = y + dy;
                        if (ty < 0 || ty >= H) continue;
                        for (int dx = -Edge - 1; dx <= Edge + 1; dx++)
                        {
                            int tx = x + dx;
                            if (tx < 0 || tx >= W) continue;
                            float v = a * near[(dy + Edge + 1) * (2 * Edge + 3) + dx + Edge + 1];
                            if (v > cover[ty * W + tx]) cover[ty * W + tx] = v;
                        }
                    }
                }
            Color32[] o = new Color32[W * H];
            for (int i = 0; i < o.Length; i++)
            {
                float white = 0.93f * (1f - sum[4 * i + 3] / full);
                o[i] = new Color32(Byte(sum[4 * i] / full + white), Byte(sum[4 * i + 1] / full + white), Byte(sum[4 * i + 2] / full + white), Byte(cover[i]));
            }
            return o;
        }

        static byte Byte(float f) { return (byte)Math.Max(0f, Math.Min(255f, f * 255f + 0.5f)); }

        // The studio of icon.png: an even pale sky, a strong lamp at the front left and a weak one at the back.
        static readonly float[] sky = { 0.75f, 0.80f, 0.90f };
        static readonly float[] lampX = { -0.8138f, 0.7198f }, lampY = { 0.5f, 0.6428f }, lampZ = { -0.2962f, -0.2620f }, lampPower = { 5.0f, 1.6f };

        static void Light(Sheet s, float u, float v, float nx, float ny, float nz, float[] rgb)
        {
            float size = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (size < 1e-6f) { nx = -1f; ny = nz = 0f; size = 1f; }
            if (nx > 0f) size = -size;           // the back of a thin plate
            nx /= size; ny /= size; nz /= size;
            u -= (float)Math.Floor(u); v -= (float)Math.Floor(v);
            int at = Math.Min(s.High - 1, (int)(v * s.High)) * s.Size + Math.Min(s.Size - 1, (int)(u * s.Size));
            float metal = s.Metal[at] / 255f, rough = Math.Max(0.08f, 1f - s.Smooth[at] / 255f), towards = Math.Max(0.02f, -nx);

            // how much of the sky the surface mirrors (Karis' fit)
            float r0 = 1f - rough, r1 = 0.0425f - 0.0275f * rough, r2 = 1.04f - 0.572f * rough, r3 = 0.022f * rough - 0.04f;
            float a004 = Math.Min(r0 * r0, (float)Math.Pow(2.0, -9.28 * towards)) * r0 + r1, mirror = -1.04f * a004 + r2, haze = 1.04f * a004 + r3;

            float matt = 0f, shine = 0f, wide = Math.Min(1f, rough * rough + 0.075f), w2 = wide * wide, k = wide * 0.5f;
            for (int i = 0; i < 2; i++)
            {
                float on = nx * lampX[i] + ny * lampY[i] + nz * lampZ[i];
                if (on <= 0f) continue;
                matt += lampPower[i] * on / 3.14159f;
                float hx = lampX[i] - 1f, hy = lampY[i], hz = lampZ[i], hl = (float)Math.Sqrt(hx * hx + hy * hy + hz * hz);
                float nh = Math.Max(0f, (nx * hx + ny * hy + nz * hz) / hl), q = nh * nh * (w2 - 1f) + 1f;
                shine += lampPower[i] * on * w2 / (3.14159f * q * q) * 0.25f / ((on * (1f - k) + k) * (towards * (1f - k) + k));
            }
            for (int c = 0; c < 3; c++)
            {
                float paint = s.Colour[3 * at + c], f0 = 0.04f + (paint - 0.04f) * metal;
                rgb[c] = Screen(paint * (1f - metal) * (sky[c] + matt) + (f0 * mirror + haze) * sky[c] + f0 * shine);
            }
        }

        // to the screen's scale; what is too bright for it (chrome, gold, ivory) fades towards white instead of being cut off
        static float Screen(float f)
        {
            if (f > 0.5f) f = 1f - 0.5f * (float)Math.Exp(1.0 - 2.0 * f);
            return f <= 0f ? 0f : f >= 1f ? 1f : f <= 0.0031308f ? f * 12.92f : 1.055f * (float)Math.Pow(f, 1.0 / 2.4) - 0.055f;
        }

        // ---- files

        static List<Lump> Read(List<Bit> bits, Dictionary<string, string[]> skins)
        {
            List<Lump> lumps = new List<Lump>();
            HashSet<string> files = new HashSet<string>();
            Dictionary<string, Sheet> sheets = new Dictionary<string, Sheet>();
            foreach (Bit b in bits) files.Add(b.File);
            foreach (string file in files)
                using (BinaryReader r = new BinaryReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                {
                    if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "BGUN" || r.ReadInt32() != 1) throw new InvalidDataException("not a gun file: " + file);
                    string[] materials = new string[r.ReadInt32()];
                    for (int i = 0; i < materials.Length; i++) materials[i] = Str(r);
                    int parts = r.ReadInt32();
                    for (int p = 0; p < parts; p++)
                    {
                        string name = Str(r);
                        r.BaseStream.Seek(12, SeekOrigin.Current);
                        int n = r.ReadInt32();
                        List<Bit> mine = bits.FindAll(delegate(Bit b) { return b.File == file && b.Part == name; });
                        float[] pos = null, nor = null, uv = null;
                        if (mine.Count == 0) r.BaseStream.Seek(n * 32L, SeekOrigin.Current);
                        else { pos = Floats(r, 3 * n); nor = Floats(r, 3 * n); uv = Floats(r, 2 * n); }
                        int subs = r.ReadInt32();
                        for (int s = 0; s < subs; s++)
                        {
                            int material = r.ReadInt32(), length = r.ReadInt32();
                            if (mine.Count == 0) { r.BaseStream.Seek(length * 4L, SeekOrigin.Current); continue; }
                            int[] tris = new int[length];
                            Buffer.BlockCopy(Bytes(r, length * 4), 0, tris, 0, length * 4);
                            string sheet = Path.Combine(Path.GetDirectoryName(file), materials[material]);
                            Sheet on;
                            if (!sheets.TryGetValue(sheet, out on)) 
                            {
                                string[] skin;
                                if (!skins.TryGetValue(materials[material], out skin)) skin = new string[2];
                                sheets[sheet] = on = ReadSheet(skin[0] ?? sheet, skin[1] ?? sheet);
                            }
                            foreach (Bit b in mine)
                            {
                                Lump l = new Lump();
                                l.Pos = pos; l.Nor = nor; l.Uv = uv; l.Tris = tris; l.Sheet = on; l.At = b.At;
                                lumps.Add(l);
                            }
                        }
                    }
                }
            return lumps;
        }

        static string Str(BinaryReader r) { return Encoding.UTF8.GetString(Bytes(r, r.ReadInt32())); }

        static byte[] Bytes(BinaryReader r, int n)
        {
            byte[] b = r.ReadBytes(n);
            if (b.Length != n) throw new InvalidDataException("file is cut short");
            return b;
        }

        static float[] Floats(BinaryReader r, int n)
        {
            float[] f = new float[n];
            Buffer.BlockCopy(Bytes(r, n * 4), 0, f, 0, n * 4);
            return f;
        }

        static Sheet ReadSheet(string colour, string mask)
        {
            Sheet s = new Sheet();
            int w, h, mw, mh;
            byte[] c = ReadPicture(GunModel.Real(colour + "_color") + ".bc", out w, out h), m = ReadPicture(GunModel.Real(mask + "_mask") + ".bc", out mw, out mh);
            float[] light = new float[256];
            for (int i = 0; i < 256; i++) { float f = i / 255f; light[i] = f <= 0.04045f ? f / 12.92f : (float)Math.Pow((f + 0.055f) / 1.055f, 2.4); }
            s.Size = w; s.High = h;
            s.Colour = new float[w * h * 3]; s.Metal = new byte[w * h]; s.Smooth = new byte[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x, j = (y * mh / h * mw + x * mw / w) * 4;
                    s.Colour[3 * i] = light[c[4 * i]]; s.Colour[3 * i + 1] = light[c[4 * i + 1]]; s.Colour[3 * i + 2] = light[c[4 * i + 2]];
                    s.Metal[i] = m[j]; s.Smooth[i] = m[j + 3];
                }
            return s;
        }

        // GunModel's ready-made pictures: "BCT1", width, height, number of sizes, Unity's format number, then every size from the largest.
        // Only the first size small enough is read. RGBA, first row = bottom.
        static byte[] ReadPicture(string path, out int w, out int h)
        {
            using (BinaryReader r = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
            {
                if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "BCT1") throw new InvalidDataException("not a picture: " + path);
                w = r.ReadInt32(); h = r.ReadInt32();
                int sizes = r.ReadInt32(), format = r.ReadInt32();
                int block = format == (int)TextureFormat.DXT1 ? 8 : format == (int)TextureFormat.DXT5 ? 16 : 0;
                int point = format == (int)TextureFormat.RGBA32 || format == (int)TextureFormat.ARGB32 ? 4 : format == (int)TextureFormat.RGB24 ? 3 : 0;
                if (block == 0 && point == 0 || w < 1 || h < 1) throw new InvalidDataException("picture format " + format + " in " + path);
                while (Math.Max(w, h) > Sharpest && sizes > 1)
                {
                    r.BaseStream.Seek(block > 0 ? (long)((w + 3) / 4) * ((h + 3) / 4) * block : (long)w * h * point, SeekOrigin.Current);
                    w = Math.Max(1, w / 2); h = Math.Max(1, h / 2); sizes--;
                }
                byte[] o = new byte[w * h * 4];
                if (block == 0)
                {
                    byte[] raw = Bytes(r, w * h * point);
                    int first = format == (int)TextureFormat.ARGB32 ? 1 : 0;
                    for (int i = 0; i < w * h; i++)
                    {
                        for (int c = 0; c < 3; c++) o[4 * i + c] = raw[point * i + first + c];
                        o[4 * i + 3] = point == 3 ? (byte)255 : raw[point * i + (first == 1 ? 0 : 3)];
                    }
                    return o;
                }
                int across = (w + 3) / 4, down = (h + 3) / 4;
                byte[] all = Bytes(r, across * down * block);
                byte[] alpha = new byte[8], colour = new byte[16];
                for (int by = 0; by < down; by++)
                    for (int bx = 0; bx < across; bx++) Unpack(all, (by * across + bx) * block, block == 16, bx * 4, by * 4, w, h, o, alpha, colour);
                return o;
            }
        }

        // One 4 x 4 block of DXT1 or DXT5.
        static void Unpack(byte[] b, int at, bool withAlpha, int x0, int y0, int w, int h, byte[] o, byte[] alpha, byte[] colour)
        {
            ulong which = 0;
            if (withAlpha)
            {
                int a0 = b[at], a1 = b[at + 1];
                alpha[0] = (byte)a0; alpha[1] = (byte)a1;
                for (int i = 1; i < 7; i++) alpha[i + 1] = a0 > a1 ? (byte)(((7 - i) * a0 + i * a1) / 7) : i < 5 ? (byte)(((5 - i) * a0 + i * a1) / 5) : i == 5 ? (byte)0 : (byte)255;
                for (int i = 0; i < 6; i++) which |= (ulong)b[at + 2 + i] << (8 * i);
                at += 8;
            }
            int c0 = b[at] | b[at + 1] << 8, c1 = b[at + 2] | b[at + 3] << 8;
            for (int i = 0; i < 2; i++)
            {
                int c = i == 0 ? c0 : c1;
                colour[4 * i] = (byte)((c >> 11 & 31) * 255 / 31); colour[4 * i + 1] = (byte)((c >> 5 & 63) * 255 / 63); colour[4 * i + 2] = (byte)((c & 31) * 255 / 31); colour[4 * i + 3] = 255;
            }
            bool four = withAlpha || c0 > c1;
            for (int c = 0; c < 3; c++)
            {
                colour[8 + c] = (byte)(four ? (2 * colour[c] + colour[4 + c]) / 3 : (colour[c] + colour[4 + c]) / 2);
                colour[12 + c] = (byte)(four ? (colour[c] + 2 * colour[4 + c]) / 3 : 0);
            }
            colour[11] = 255; colour[15] = (byte)(four ? 255 : 0);
            for (int i = 0; i < 16; i++)
            {
                int x = x0 + (i & 3), y = y0 + (i >> 2);
                if (x >= w || y >= h) continue;
                int pick = b[at + 4 + (i >> 2)] >> 2 * (i & 3) & 3, to = (y * w + x) * 4;
                o[to] = colour[4 * pick]; o[to + 1] = colour[4 * pick + 1]; o[to + 2] = colour[4 * pick + 2];
                o[to + 3] = withAlpha ? alpha[(int)(which >> 3 * i & 7)] : colour[4 * pick + 3];
            }
        }
    }
}
