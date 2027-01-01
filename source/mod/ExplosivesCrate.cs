using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // On something for sale at the dynamite crate that goes into the pouch and not into a gun. Number: see BoomGrenades.kinds.
    public class CrateItem : MonoBehaviour { public int Number; }

    // The dynamite crates: a counter on two crates, near every gun shop, with rockets, 40 mm grenades and grenades to throw. Wood, signs and
    // white rims are those of the shell board in the same camp. Rockets and 40 mm grenades are sold by the game itself (see Ammo), the grenades here.
    public static class BoomCrate
    {
        const Interactable.Use Ours = (Interactable.Use)99;      // a use the game does not know: it leaves it alone
        const float Apart = 0.42f, Counter = 0.80f, Deep = 0.46f;

        // what stands on the counter, from the viewer's left
        class Ware
        {
            public string Prop, Spare;           // Spare: the model to show when the first is missing
            public int Shells = -1, Thrown = -1; // number of the ammunition (see AmmoShelf) or of the grenade
            public int Count;
            public float Size;                   // larger than life, like the boxes on the board
            public string Title, About;
            public string[] Signs;
            public int Price;
        }

        static FieldInfo use, title, about, outline;
        static ConfigFile file;
        static readonly Dictionary<GunPart, Mesh> rims = new Dictionary<GunPart, Mesh>();
        static bool ready, warm;
        static GameObject last;

        // is there one on this map?
        internal static bool Here;

        static T Need<T>(T member, string name) where T : class { return Explosives.Need(member, name); }
        static HarmonyMethod Mine(string name) { return new HarmonyMethod(typeof(BoomCrate).GetMethod(name)); }

        internal static void Install(Harmony h, ConfigFile config)
        {
            file = config;
            Type t = typeof(Interactable);
            use = Need(AccessTools.Field(t, "use"), "Interactable.use");
            title = Need(AccessTools.Field(t, "title"), "Interactable.title");
            about = Need(AccessTools.Field(t, "description"), "Interactable.description");
            outline = Need(AccessTools.Field(t, "hoverOutline"), "Interactable.hoverOutline");
            h.Patch(Need(AccessTools.Method(typeof(HunterInteraction), "Perform"), "HunterInteraction.Perform"), Mine("BeforePerform"));
            h.Patch(Need(AccessTools.Method(typeof(HuntHud), "DrawTooltip"), "HuntHud.DrawTooltip"), Mine("BeforeTooltip"));
            ready = true;
        }

        static int PriceOf(string key, int usual)
        {
            ConfigEntry<int> e;
            return file.TryGetEntry<int>("Explosives", key, out e) ? e.Value : usual;
        }

        static bool Wanted(string key)
        {
            ConfigEntry<bool> e;
            return !file.TryGetEntry<bool>("Explosives", key, out e) || e.Value;
        }

        static List<Ware> Wares()
        {
            List<Ware> all = new List<Ware>();
            if (Wanted("Rockets") && GunCatalog.Packs.Exists(delegate(PackGun g) { return g.Info.ammo == "rocket"; }))
                all.Add(new Ware { Prop = "rocket_rpg7", Spare = "rocket_bazooka", Shells = 4, Count = 2, Size = 0.85f, Title = "Rocket", About = "One rocket for the RPG-7 or the bazooka. Mind your feet.", Price = PriceOf("RocketPrice", 50), Signs = new string[] { "${0}", "1 ROCKET" } });
            if (Wanted("Grenades40") && GunCatalog.Packs.Exists(delegate(PackGun g) { return g.Info.ammo == "grenade40"; }))
                all.Add(new Ware { Prop = "grenade40", Shells = 5, Count = 3, Size = 2f, Title = "40 mm grenades", About = "3 grenades for the M79. They fly in an arc.", Price = PriceOf("Grenade40Price", 60), Signs = new string[] { "${0}", "3 40 MM" } });
            if (BoomGrenades.On)
                for (int i = 0; i < BoomGrenades.kinds.Length; i++)
                {
                    BoomGrenades.Kind k = BoomGrenades.kinds[i];
                    all.Add(new Ware { Prop = k.Prop, Thrown = i, Count = k.PerBox, Size = k.Place == Ammo.Stick ? 1.25f : 1.9f, Title = k.Title, About = k.About, Price = k.Price.Value, Signs = k.Signs });
                }
            return all;
        }

        // The rims are made from the models before these go to the graphics card, so this comes before anything else that shows one.
        static void Warm()
        {
            if (warm) return;
            warm = true;
            foreach (string id in new string[] { "rocket_rpg7", "rocket_bazooka", "grenade40", "m67", "m24", "m18" })
            {
                GunModel m = PropModel.Load(id);
                if (m == null) continue;
                foreach (GunPart p in m.Parts) { Mesh s = p.Smooth(); if (s != null) rims[p] = s; }
            }
        }

        internal static void Build()
        {
            if (last != null) return;            // they stand there already
            Here = false;
            if (!ready) return;
            Warm();
            if (!Explosives.Solo || MapRules.DoubleAndRedOnly) return;
            List<Ware> wares = Wares();
            if (wares.Count == 0) return;
            List<Interactable> shops = new List<Interactable>(), boards = new List<Interactable>();
            foreach (Interactable i in UnityEngine.Object.FindObjectsByType<Interactable>(FindObjectsSortMode.None))
            {
                if (i.Kind == Interactable.Use.GunShop) shops.Add(i);
                else if (i.Kind == Interactable.Use.BuyShells && i.GetComponent<AmmoShelf>() == null) boards.Add(i);
            }
            if (shops.Count == 0 || boards.Count == 0) return;
            Physics.SyncTransforms();            // the ammunition shelves were put up a moment ago
            MeshRenderer[] things = UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            int built = 0;
            foreach (Interactable shop in shops)
            {
                Interactable board = null;
                foreach (Interactable b in boards) if (board == null || Near(b, shop) < Near(board, shop)) board = b;
                if (Near(board, shop) > 12f) continue;
                Vector3 at;
                float yaw;
                if (!Place(shop.transform, board.transform.position.y, wares.Count, things, out at, out yaw)) { Plugin.Log.LogInfo("No room for the dynamite crates at " + shop.transform.position + ":" + why); continue; }
                if (!Stall(shop, board, wares, at, yaw)) continue;
                Plugin.Log.LogInfo("Dynamite crates at " + at.ToString("F1"));
                built++;
            }
            Here = built > 0;
        }

        static string why;
        static bool No(string reason) { why += " " + reason; return false; }

        static float Near(Interactable a, Interactable b) { return Vector3.Distance(a.transform.position, b.transform.position); }

        // ---- a place on the ground, out of the way

        // x and z as seen from the gun shop (+X the customer's left, +Z to the customer), and the turn. All camps are laid out alike: the first is
        // free on the maps we know, past the end of the upgrade board; the others are for maps that change.
        static readonly float[] places = { -5.95f, 0.6f, 28f, -6.4f, 1.6f, 45f, 8.2f, 1.2f, -35f, -5.6f, 3.5f, 70f, 5.6f, 4f, -80f, 7.6f, 3.2f, -60f, -6.6f, -1.2f, 20f };

        static bool Place(Transform shop, float level, int wares, MeshRenderer[] things, out Vector3 at, out float yaw)
        {
            at = Vector3.zero; yaw = 0f; why = "";
            Vector3 f = Vector3.ProjectOnPlane(shop.forward, Vector3.up).normalized, x = Vector3.Cross(Vector3.up, f);
            float ahead = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i + 2 < places.Length; i += 3)
                {
                    at = shop.position + x * places[i] + f * places[i + 1];
                    yaw = ahead + places[i + 2];
                    if (Fits(ref at, yaw, level, wares * Apart * 0.5f + 0.15f, pass == 0 ? things : null)) return true;
                }
            return false;
        }

        static bool Fits(ref Vector3 at, float yaw, float level, float half, MeshRenderer[] things)
        {
            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            float low = float.MaxValue, high = float.MinValue;
            int ground = Explosives.Ground & ~(1 << 4);
            for (int a = -1; a <= 1; a++)
                for (int b = -1; b <= 2; b++)            // and a step in front of it
                {
                    Vector3 p = at + turn * new Vector3(a * half, 0f, b * 0.4f);
                    RaycastHit hit;
                    if (!Physics.Raycast(new Vector3(p.x, level + 2.5f, p.z), Vector3.down, out hit, 5f, ground, QueryTriggerInteraction.Ignore)) return No("no ground");
                    if (b < 2) { low = Mathf.Min(low, hit.point.y); high = Mathf.Max(high, hit.point.y); }
                    if (Mathf.Abs(hit.point.y - level) > 0.9f) return No("height");
                    if (Pond.Instance != null && Pond.Instance.Contains(hit.point, 0.5f) && Pond.Instance.SurfaceHeight(hit.point) > hit.point.y - 0.1f) return No("water");
                }
            if (high - low > 0.24f) return No("slope");
            at.y = low;
            // room for the counter, and for somebody in front of it
            Vector3 middle = at + turn * new Vector3(0f, 0f, 0.35f) + Vector3.up * (high - low + 1.15f), size = new Vector3(half + 0.1f, 0.85f, 0.85f);
            foreach (Collider c in Physics.OverlapBox(middle, size, turn, ~(1 << 2 | 1 << 4 | 1 << 9 | 1 << 10), QueryTriggerInteraction.Collide))
                if (!c.isTrigger || c.GetComponentInParent<Interactable>() != null) return No(c.name);
            if (things == null) return true;
            // things without a collider
            Bounds box = new Bounds(middle, new Vector3(half * 1.7f, 1.5f, half * 1.7f));
            foreach (MeshRenderer r in things)
            {
                if (r == null || !r.enabled) continue;
                Bounds b = r.bounds;
                if (b.size.x < 5f && b.size.z < 5f && b.max.y > high + 0.4f && b.Intersects(box)) return No("(" + r.name + ")");
            }
            return true;
        }

        // ---- the counter. +X the viewer's left, +Y up, +Z to the viewer, as on the shell board

        static bool Stall(Interactable shop, Interactable box, List<Ware> wares, Vector3 at, float yaw)
        {
            Transform board = box.transform, plank = board.Find("Power Plank");
            MeshRenderer wood = plank != null ? plank.GetComponent<MeshRenderer>() : null;
            GameObject[] rim = outline.GetValue(box) as GameObject[];
            if (wood == null || rim == null || rim.Length == 0 || rim[0] == null) { Plugin.Log.LogWarning("Another kind of shell board, no dynamite crates here: " + board.name); return false; }
            GameObject go = new GameObject("Dynamite Crates");
            go.SetActive(false);
            go.layer = box.gameObject.layer;
            go.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, yaw, 0f));
            if (shop.transform.parent != null) go.transform.SetParent(shop.transform.parent, true);
            Transform on = go.transform;
            float wide = wares.Count * Apart + 0.10f, back = -0.27f;

            Wood(on, wood, new Vector3(0f, Counter - 0.02f, 0.02f), new Vector3(wide, 0.045f, Deep + 0.08f));
            for (int i = 0; i < 4; i++)
            {
                MeshRenderer r = Wood(on, wood, new Vector3(0f, Counter + 0.16f + 0.295f * i, back), new Vector3(wide, 0.285f, 0.04f));
                if (i < 3) continue;
                // the signs are white: the plank behind them is painted dark, like the board's
                MaterialPropertyBlock dark = new MaterialPropertyBlock();
                dark.SetColor("_BaseColor", new Color(0.16f, 0.15f, 0.14f, 1f));
                r.SetPropertyBlock(dark);
            }
            for (int s = -1; s <= 1; s += 2) Wood(on, wood, new Vector3(s * (wide * 0.5f + 0.035f), 0.83f, back), new Vector3(0.085f, 2.5f, 0.085f));
            if (!Crates(on, wide))
                for (int i = 0; i < 2; i++) Wood(on, wood, new Vector3(0f, 0.19f + 0.38f * i, 0.18f), new Vector3(wide - 0.06f, 0.37f, 0.05f));
            BoxCollider solid = new GameObject("Solid").AddComponent<BoxCollider>();
            solid.transform.SetParent(on, false);
            solid.gameObject.layer = go.layer;
            solid.center = new Vector3(0f, 0.42f, 0f);
            solid.size = new Vector3(wide, 0.84f, Deep + 0.06f);
            BoxCollider wall = solid.gameObject.AddComponent<BoxCollider>();
            wall.center = new Vector3(0f, 1.25f, back);
            wall.size = new Vector3(wide, 1.5f, 0.06f);

            Material[] rimMaterial = rim[0].GetComponent<Renderer>().sharedMaterials;
            for (int i = 0; i < wares.Count; i++) Goods(on, board, wares[i], (0.5f * (wares.Count - 1) - i) * Apart, back, rimMaterial, rim[0].layer);
            go.SetActive(true);
            last = go;
            return true;
        }

        // two of them carry the counter, whatever size the model has
        static bool Crates(Transform on, float wide)
        {
            GunModel m = PropModel.Load("dynamite_crate");
            if (m == null) return false;
            Bounds all = Extent(m);
            bool across = all.size.z > all.size.x * 1.1f;                        // the long side to the front
            float length = across ? all.size.z : all.size.x, depth = across ? all.size.x : all.size.z;
            // stacked up to the counter, at about their real size
            float room = Counter - 0.045f;
            int high = Mathf.Clamp(Mathf.RoundToInt(room / all.size.y), 1, 3);
            float s = Mathf.Min(room / (all.size.y * high), (wide * 0.5f - 0.03f) / length, (Deep + 0.22f) / depth);
            for (int k = 0; k < 2 * high; k++)
            {
                GameObject c = PropModel.Make("dynamite_crate", on, on.gameObject.layer);
                if (c == null) return false;
                Quaternion turn = Quaternion.Euler(0f, (across ? 90f : 0f) + (k % 2 == 0 ? 2f : -3f), 0f);
                c.transform.localScale = Vector3.one * s;
                c.transform.localRotation = turn;
                Vector3 off = turn * new Vector3(all.center.x, all.min.y, all.center.z) * s;
                c.transform.localPosition = new Vector3((k % 2 == 0 ? 1f : -1f) * wide * 0.25f, k / 2 * all.size.y * s, 0.03f) - off;
            }
            return true;
        }

        static Bounds Extent(GunModel m)
        {
            Bounds all = new Bounds();
            for (int i = 0; i < m.Parts.Count; i++)
            {
                Bounds b = new Bounds();
                b.SetMinMax(m.Parts[i].Low, m.Parts[i].High);
                if (i == 0) all = b; else all.Encapsulate(b);
            }
            return all;
        }

        static void Goods(Transform on, Transform board, Ware w, float x, float back, Material[] rimMaterial, int rimLayer)
        {
            Sign(board, on, "Price Red", string.Format(w.Signs[0], w.Price), new Vector3(x, Counter + 1.11f, back + 0.03f), 1.25f);
            Sign(board, on, "Power Red", string.Format(w.Signs[1], w.Price), new Vector3(x, Counter + 0.985f, back + 0.03f), 1.05f);

            GameObject sale = new GameObject(w.Title);
            sale.transform.SetParent(on, false);
            sale.layer = on.gameObject.layer;
            BoxCollider reach = sale.AddComponent<BoxCollider>();
            reach.isTrigger = true;
            reach.center = new Vector3(x, 1.05f, 0.14f);
            reach.size = new Vector3(Apart, 2.1f, 0.84f);
            List<GameObject> edges = new List<GameObject>();
            GunModel m = PropModel.Load(w.Prop);
            string id = w.Prop;
            if (m == null && w.Spare != null) { id = w.Spare; m = PropModel.Load(id); }
            for (int i = 0; m != null && i < w.Count; i++)
            {
                // two in front, one behind, or two leaning on the wall
                Vector3 at = w.Count == 2 ? new Vector3(x + (i == 0 ? 0.09f : -0.09f), Counter, -0.10f) : i < 2 ? new Vector3(x + (i == 0 ? 0.095f : -0.095f), Counter, 0.13f) : new Vector3(x, Counter, -0.05f);
                edges.Add(One(sale.transform, id, m, at, i * 47f - 20f, w.Size, rimMaterial, rimLayer));
            }
            edges.RemoveAll(delegate(GameObject e) { return e == null; });

            Interactable item = sale.AddComponent<Interactable>();
            use.SetValue(item, w.Shells >= 0 ? Interactable.Use.BuyShells : Ours);
            title.SetValue(item, w.Title);
            about.SetValue(item, w.About);
            outline.SetValue(item, edges.ToArray());
            if (w.Shells >= 0) sale.AddComponent<AmmoShelf>().Kind = w.Shells;
            else sale.AddComponent<CrateItem>().Number = w.Thrown;
        }

        // One of them upright on the counter. Returns its white rim.
        static GameObject One(Transform on, string id, GunModel m, Vector3 at, float turn, float size, Material[] rimMaterial, int rimLayer)
        {
            Bounds all = Extent(m);
            bool lying = all.size.z > all.size.y * 1.3f;
            GameObject go = new GameObject(id);
            go.layer = on.gameObject.layer;
            go.transform.SetParent(on, false);
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.Euler(0f, turn, 0f);
            go.transform.localScale = Vector3.one * size;
            GameObject model = PropModel.Make(id, go.transform, go.layer);
            if (model == null) { UnityEngine.Object.Destroy(go); return null; }
            Quaternion up = lying ? Quaternion.Euler(-90f, 0f, 0f) : Quaternion.identity;
            Vector3 foot = lying ? new Vector3(all.center.x, all.center.y, all.min.z) : new Vector3(all.center.x, all.min.y, all.center.z);
            model.transform.localRotation = up;
            model.transform.localPosition = -(up * foot);
            GameObject rim = new GameObject("Hover Outline");
            rim.layer = rimLayer;
            rim.transform.SetParent(go.transform, false);
            rim.transform.localRotation = up;
            rim.transform.localPosition = -(up * foot);
            rim.SetActive(false);
            foreach (GunPart p in m.Parts)
            {
                Mesh edge;
                if (!rims.TryGetValue(p, out edge) || edge == null) edge = p.Mesh;
                GameObject part = new GameObject(p.Name);
                part.layer = rimLayer;
                part.transform.SetParent(rim.transform, false);
                part.transform.localPosition = p.Pivot;
                part.AddComponent<MeshFilter>().sharedMesh = edge;
                MeshRenderer r = part.AddComponent<MeshRenderer>();
                r.sharedMaterials = rimMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            return rim;
        }

        static Mesh cube;
        static MeshRenderer Wood(Transform on, MeshRenderer like, Vector3 at, Vector3 size)
        {
            if (cube == null)
            {
                // not the plank's own mesh: some maps have baked it into one with the whole camp
                GameObject c = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube = c.GetComponent<MeshFilter>().sharedMesh;
                c.SetActive(false);
                UnityEngine.Object.Destroy(c);
            }
            GameObject go = new GameObject("Wood");
            go.layer = like.gameObject.layer;
            go.transform.SetParent(on, false);
            go.transform.localPosition = at;
            go.transform.localScale = size;
            go.AddComponent<MeshFilter>().sharedMesh = cube;
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = like.sharedMaterials;
            r.shadowCastingMode = like.shadowCastingMode;
            r.receiveShadows = like.receiveShadows;
            return r;
        }

        static void Sign(Transform board, Transform on, string like, string text, Vector3 at, float scale)
        {
            Transform from = board.Find(like);
            if (from == null) return;
            GameObject go = UnityEngine.Object.Instantiate(from.gameObject, on, false);
            foreach (MonoBehaviour b in go.GetComponents<MonoBehaviour>()) UnityEngine.Object.DestroyImmediate(b);
            go.name = text;
            go.transform.localPosition = at;
            go.transform.localRotation = from.localRotation;
            go.transform.localScale = from.localScale * scale;
            TextMesh t = go.GetComponent<TextMesh>();
            if (t != null) t.text = text;
        }

        // ---- the sale of grenades, in the game's own manner

        static BoomGrenades.Kind Of(Interactable item)
        {
            if (item == null || item.Kind != Ours) return null;
            CrateItem c = item.GetComponent<CrateItem>();
            return c != null && c.Number >= 0 && c.Number < BoomGrenades.kinds.Length ? BoomGrenades.kinds[c.Number] : null;
        }

        public static bool BeforePerform(Interactable item)
        {
            if (item == null || item.Kind != Ours) return true;
            try
            {
                BoomGrenades.Kind k = Of(item);
                HuntEconomy money = HuntEconomy.Instance;
                if (k == null || money == null) return false;
                // the seller's help is for shells: with grenades for it a hunter would count as broke again and again
                HunterProfile me = Explosives.Me;
                if (me != null && me.PouchShells == 0 && me.LoadedShells == 0 && money.Money >= k.Price.Value && money.Money - k.Price.Value < money.ShellBoxPrice)
                {
                    HudToasts.Refuse(Loc.T("Buy shells first"));
                    if (HuntAudio.Instance != null) HuntAudio.Instance.Deny();
                    return false;
                }
                if (!money.TrySpend(k.Price.Value))
                {
                    HudToasts.Refuse(Loc.F("Not enough money - {0} {1} cost ${2}", k.PerBox, Loc.T(k.Names), k.Price.Value));
                    if (HuntAudio.Instance != null) HuntAudio.Instance.Deny();
                    return false;
                }
                bool first = BoomGrenades.Owned == 0;
                Ammo.Add(k.Place, k.PerBox);
                if (first) BoomGrenades.chosen = Array.IndexOf(BoomGrenades.kinds, k);
                HudToasts.Add("+" + k.PerBox + " " + Loc.T(k.Names), BoomGrenades.Picture(k), Color.Lerp(k.Tint, Color.white, 0.25f), Color.white);
                ShopEffects.Bought(item);
                BoomGrenades.Flash();
            }
            catch (Exception e) { Plugin.Once("the sale of grenades", e); }
            return false;
        }

        // the game's own sign beside the crosshair, for something it does not know
        public static bool BeforeTooltip(float u, HunterInteraction ___interaction)
        {
            Interactable item = ___interaction != null && ___interaction.enabled ? ___interaction.Focus : null;
            if (item == null || item.Kind != Ours) return true;
            try
            {
                BoomGrenades.Kind k = Of(item);
                HuntEconomy money = HuntEconomy.Instance;
                if (k == null || money == null) return false;
                bool can = money.Money >= k.Price.Value;
                string name = Loc.Upper(Loc.T(k.Title)), price = Loc.F("{0} {1} for ${2}  -  you have {3}", k.PerBox, Loc.T(k.Names), k.Price.Value, Ammo.Count(k.Place)), buy = Loc.T("Buy");
                float wide = Mathf.Max(520f * u, HudStyle.TextWidth(name, 34f) + 44f * u), line = HudStyle.TextWidth(price, 24f);
                if (line < (wide - 44f * u) * 1.3f) wide = Mathf.Max(wide, line + 48f * u);
                List<string> text = HudStyle.WrapLines(Loc.T(k.About), 21f, wide - 44f * u), cost = HudStyle.WrapLines(price, 24f, wide - 44f * u);
                float high = 120f * u + text.Count * 30f * u + 8f * u + Mathf.Max(1, cost.Count) * 32f * u;
                Rect r = new Rect(Screen.width * 0.5f + 70f * u, Screen.height * 0.5f - high * 0.5f, wide, high);
                Color tint = Color.Lerp(k.Tint, Color.white, 0.25f);
                HudStyle.Box(r, HudStyle.PanelFill, 4f, 14f, tint);
                float x = r.x + 22f * u, y = r.y + 16f * u, w = r.width - 44f * u;
                HudStyle.Text(new Rect(x, y, w, 40f * u), name, 34f, Color.Lerp(tint, Color.white, 0.6f), TextAnchor.MiddleLeft);
                y += 44f * u;
                foreach (string t in text) { HudStyle.Text(new Rect(x, y, w, 30f * u), t, 21f, new Color(1f, 1f, 1f, 0.85f), TextAnchor.MiddleLeft); y += 30f * u; }
                y += 8f * u;
                foreach (string t in cost) { HudStyle.Text(new Rect(x, y, w, 32f * u), t, 24f, HudStyle.Gold, TextAnchor.MiddleLeft); y += 32f * u; }
                float cap = HudStyle.KeyCap(x, y + 8f * u, "E", 34f);
                HudStyle.Text(new Rect(x + cap + 12f * u, y + 8f * u, w - cap - 12f * u, 34f * u), buy, 26f, new Color(1f, 1f, 1f, can ? 1f : 0.45f), TextAnchor.MiddleLeft);
            }
            catch (Exception e) { Plugin.Once("the price of grenades", e); }
            return false;
        }
    }
}
