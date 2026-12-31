using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // Guns that take magazines throw brass cases and are described in rounds, not shotgun shells.
    static class Rounds
    {
        static readonly Dictionary<string, Mesh> cases = new Dictionary<string, Mesh>();
        static readonly Dictionary<string, Texture2D> pictures = new Dictionary<string, Texture2D>();
        static Material brass;
        static MagazineRig described;            // the gun whose page is being drawn, when it takes magazines
        static FieldInfo stageShells, stageFlying, stageShown, stageShellModel, shellBody, modelRig;

        public static void Install(Harmony h)
        {
            Type me = typeof(Rounds), stage = typeof(GunStage);
            stageShells = AccessTools.Field(stage, "shells"); stageFlying = AccessTools.Field(stage, "flying"); stageShown = AccessTools.Field(stage, "shown"); stageShellModel = AccessTools.Field(stage, "shellModel");
            shellBody = AccessTools.Field(AccessTools.Inner(stage, "Shell"), "body"); modelRig = AccessTools.Field(AccessTools.Inner(stage, "Model"), "rig");
            h.Patch(AccessTools.Method(typeof(SemiAutoShotgun), "EjectShell"), new HarmonyMethod(me.GetMethod("BeforeEject")));
            h.Patch(AccessTools.Method(stage, "Throw"), null, new HarmonyMethod(me.GetMethod("AfterStageThrow")));
            h.Patch(AccessTools.Method(typeof(GunShop), "DrawFacts"), new HarmonyMethod(me.GetMethod("BeforeFacts")), null, null, new HarmonyMethod(me.GetMethod("AfterFacts")), null);
            h.Patch(AccessTools.Method(typeof(GunShop), "DrawShell"), new HarmonyMethod(me.GetMethod("BeforeDrawShell")));
            h.Patch(AccessTools.Method(typeof(Loc), "T", new Type[] { typeof(string) }), new HarmonyMethod(me.GetMethod("BeforeText")));
        }

        // the size of its brass, or null when it fires shotgun shells
        static float[] Brass(GunRig rig) { return Brass(rig != null ? rig.GetComponent<MagazineRig>() : null); }
        static float[] Brass(MagazineRig m) { return m != null && m.cartridge != null && m.cartridge.Length == 6 && brass != null ? m.cartridge : null; }
        static string Key(float[] c) { return c[0] + "/" + c[1] + "/" + c[2] + "/" + c[3] + "/" + c[4] + "/" + c[5]; }

        // brass made from the game's own gun material, so it is lit like everything else
        public static void UseMaterial(Material original)
        {
            if (brass != null || original == null) return;
            brass = new Material(original);
            brass.name = "HuntGuns Brass";
            brass.SetTexture("_BaseMap", Dot(new Color(0.80f, 0.60f, 0.27f, 1f), false));
            Texture2D mask = Dot(new Color(1f, 1f, 0f, 0.72f), true);
            brass.SetTexture("_MetallicGlossMap", mask);
            brass.SetTexture("_OcclusionMap", mask);
            brass.SetTexture("_BumpMap", Dot(new Color(1f, 0.5f, 1f, 0.5f), true));
            brass.SetColor("_BaseColor", Color.white);
            brass.hideFlags = HideFlags.DontUnloadUnusedAsset;
        }

        static Texture2D Dot(Color c, bool linear)
        {
            Texture2D t = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear);
            t.SetPixels(new Color[] { c, c, c, c });
            t.Apply(false, true);
            t.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return t;
        }

        // an empty case, mouth towards +Z, open end
        static Mesh Case(float[] c)
        {
            Mesh caseMesh;
            if (cases.TryGetValue(Key(c), out caseMesh)) return caseMesh;
            float rim = c[0], shoulder = c[1], neck = c[2], mouth = c[3], length = c[4], m = length * 0.5f, body = Mathf.Lerp(rim, mouth, 0.35f);
            float[] z = { 0f, 0f, 1.4f, 1.4f, 2.5f, 2.9f, shoulder, neck, length, length, length * 0.8f };
            float[] r = { 0f, rim, rim, rim * 0.86f, rim * 0.86f, rim, body, mouth, mouth, mouth * 0.9f, mouth * 0.9f };
            for (int i = 0; i < z.Length; i++) z[i] -= m;
            const int around = 16;
            List<Vector3> v = new List<Vector3>();
            List<int> t = new List<int>();
            for (int s = 0; s + 1 < z.Length; s++)
            {
                int start = v.Count;
                for (int a = 0; a <= around; a++)
                {
                    float w = a * Mathf.PI * 2f / around, x = Mathf.Cos(w), y = Mathf.Sin(w);
                    v.Add(new Vector3(x * r[s], y * r[s], z[s]) * 0.001f);
                    v.Add(new Vector3(x * r[s + 1], y * r[s + 1], z[s + 1]) * 0.001f);
                }
                for (int a = 0; a < around; a++)
                {
                    int i = start + a * 2;
                    t.Add(i); t.Add(i + 2); t.Add(i + 1);
                    t.Add(i + 1); t.Add(i + 2); t.Add(i + 3);
                }
            }
            caseMesh = new Mesh();
            caseMesh.name = "HuntGuns Case";
            caseMesh.SetVertices(v);
            caseMesh.uv = new Vector2[v.Count];
            caseMesh.SetTriangles(t, 0);
            caseMesh.RecalculateNormals();
            Vector4[] tan = new Vector4[v.Count];
            for (int i = 0; i < tan.Length; i++) tan[i] = new Vector4(0f, 0f, 1f, 1f);
            caseMesh.tangents = tan;
            caseMesh.RecalculateBounds();
            caseMesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            cases[Key(c)] = caseMesh;
            return caseMesh;
        }

        static void Dress(GameObject shell, float[] cartridge)
        {
            shell.GetComponent<MeshFilter>().sharedMesh = Case(cartridge);
            MeshRenderer r = shell.GetComponent<MeshRenderer>();
            Material[] own = new Material[1];
            own[0] = brass;
            r.sharedMaterials = own;
        }

        public static bool BeforeEject(SemiAutoShotgun __instance, float delay, ref IEnumerator __result)
        {
            GunRig rig = __instance.RigIn(__instance.EquippedSlot);
            if (Brass(rig) == null || __instance.ShellPrefab == null) return true;
            __result = Eject(__instance, rig, delay);
            return false;
        }

        static IEnumerator Eject(SemiAutoShotgun gun, GunRig rig, float delay)
        {
            if (delay > 0f) yield return new WaitForSeconds(delay);
            Rigidbody b = UnityEngine.Object.Instantiate(gun.ShellPrefab, rig.ejectionPort.position, rig.ejectionPort.rotation);
            float[] size = Brass(rig);
            Dress(b.gameObject, size);
            CapsuleCollider c = b.GetComponent<CapsuleCollider>();
            if (c != null) { c.radius *= size[0] / 10.2f; c.height *= size[4] / 64f; c.center = Vector3.zero; }
            Transform eye = Camera.main != null ? Camera.main.transform : rig.transform;
            GunVisual v = rig.GetComponent<GunVisual>();
            Vector3 way = PackGun.V(v != null && v.Gun != null ? v.Gun.Info.brassThrow : null, new Vector3(3.1f, 1.6f, 0.4f));
            b.linearVelocity = eye.TransformDirection(way + UnityEngine.Random.insideUnitSphere * 0.35f) * UnityEngine.Random.Range(0.87f, 1.13f);
            b.angularVelocity = UnityEngine.Random.insideUnitSphere * 30f;
        }

        public static void AfterStageThrow(GunStage __instance)
        {
            try
            {
                IList shells = (IList)stageShells.GetValue(__instance);
                int last = (int)stageFlying.GetValue(__instance) - 1;
                if (last < 0 || last >= shells.Count) return;
                Transform body = (Transform)shellBody.GetValue(shells[last]);
                float[] size = Brass((GunRig)modelRig.GetValue(stageShown.GetValue(__instance)));
                if (size != null) { Dress(body.gameObject, size); body.localScale = Vector3.one * 1.25f; return; }
                Rigidbody model = (Rigidbody)stageShellModel.GetValue(__instance);
                body.GetComponent<MeshFilter>().sharedMesh = model.GetComponent<MeshFilter>().sharedMesh;
                body.GetComponent<MeshRenderer>().sharedMaterials = model.GetComponent<MeshRenderer>().sharedMaterials;
            }
            catch (Exception e) { Plugin.Once("shop shell", e); }
        }

        public static void BeforeFacts(GunRig rig) { described = rig != null ? rig.GetComponent<MagazineRig>() : null; }
        public static void AfterFacts() { described = null; }

        public static bool BeforeText(string english, ref string __result)
        {
            if (described == null) return true;
            if (english == "Shells") { __result = "Magazine"; return false; }
            if (english == "Loads one shell at a time") { __result = "Swaps the whole magazine"; return false; }
            return true;
        }

        public static bool BeforeDrawShell(Rect __0, float __1)
        {
            float[] size = Brass(described);
            if (size == null) return true;
            if (Event.current.type == EventType.Repaint && __1 > 0.01f)
            {
                float h = __0.height * __1 * Mathf.Lerp(0.55f, 1f, Mathf.InverseLerp(28f, 56f, size[5])), w = h * 2f * size[0] / size[5];
                GUI.DrawTexture(new Rect(__0.center.x - w * 0.5f, __0.yMax - h, w, h), Picture(size), ScaleMode.StretchToFill, true);
            }
            return false;
        }

        // a small standing cartridge for the shop page
        static Texture2D Picture(float[] c)
        {
            Texture2D picture;
            if (pictures.TryGetValue(Key(c), out picture)) return picture;
            float rim = c[0], shoulder = c[1], neck = c[2], mouth = c[3], length = c[4], all = c[5], body = Mathf.Lerp(rim, mouth, 0.35f);
            const int W = 48;
            int H = Mathf.RoundToInt(W * all / (2f * rim));
            picture = new Texture2D(W, H, TextureFormat.RGBA32, false);
            Color[] px = new Color[W * H];
            for (int y = 0; y < H; y++)
            {
                float mm = (y + 0.5f) * all / H, half;
                bool bullet = mm > length;
                if (mm < 1.4f) half = rim;
                else if (mm < 2.8f) half = rim * 0.86f;
                else if (mm < shoulder) half = Mathf.Lerp(rim, body, (mm - 2.8f) / (shoulder - 2.8f));
                else if (mm < neck) half = Mathf.Lerp(body, mouth, (mm - shoulder) / (neck - shoulder));
                else if (!bullet) half = mouth;
                else half = mouth * 0.92f * Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow((mm - length) / (all - length), 2.2f)));
                float pixels = half / rim * (W * 0.5f - 1f);
                for (int x = 0; x < W; x++)
                {
                    float dx = x + 0.5f - W * 0.5f, side = pixels > 0f ? dx / pixels : 2f;
                    float light = 0.45f + 0.75f * Mathf.Exp(-Mathf.Pow((side + 0.35f) / 0.45f, 2f));
                    Color paint = (bullet ? new Color(0.78f, 0.44f, 0.28f) : new Color(0.90f, 0.70f, 0.32f)) * light;
                    paint.a = Mathf.Clamp01(pixels - Mathf.Abs(dx) + 0.5f);
                    px[y * W + x] = paint;
                }
            }
            picture.SetPixels(px);
            picture.filterMode = FilterMode.Bilinear;
            picture.wrapMode = TextureWrapMode.Clamp;
            picture.Apply(false, true);
            picture.hideFlags = HideFlags.DontUnloadUnusedAsset;
            pictures[Key(c)] = picture;
            return picture;
        }
    }
}
