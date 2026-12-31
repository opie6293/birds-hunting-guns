using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HuntGuns
{
    // Marks a shelf with our rounds, so that it is not taken for a box of red shells.
    public class AmmoShelf : MonoBehaviour { public int Kind; }

    // Rifle and pistol ammunition: a fifth and a sixth kind next to the game's four shells, kept in the same pouch and the same save file, each sold
    // on a shelf of its own beside every shell board. These guns take nothing else and shotguns never take it. And full auto while the trigger is held.
    // Only when playing alone: online such a gun is the game's own gun with another look and takes its shells.
    // The new kinds exist in the pouch, in the magazine and on the screen. The shot itself is a normal one, so nothing else in the game meets them.
    public static class Ammo
    {
        class AmmoKind
        {
            public ShellType Type;                   // also its place in the pouch
            public string Tag;                       // "ammo" in gun.json
            public int PerBox;
            public string Names, Label, Title, About, Refusal, Dry, Picture;
            public string[] Signs;                   // price, amount and two lines; {0}: the price
            public string[][] Shelf;                 // which guns' magazines stand on the upper and the lower shelf
            public float Scale;                      // larger than life, like the boxes beside them
            public Color Colour;
            public ConfigEntry<bool> Wanted;
            public ConfigEntry<int> Price;
            public readonly bool[] Guns = new bool[32];
            public Texture2D Texture;
            public bool On { get { return !off && Wanted.Value && !NetSession.IsMultiplayer; } }
        }

        static readonly AmmoKind[] kinds =
        {
            new AmmoKind
            {
                Type = (ShellType)4, Tag = "rifle", PerBox = 30, Scale = 1.6f, Colour = new Color(0.93f, 0.58f, 0.24f, 1f), Picture = "rifle_rounds.png",
                Names = "rifle rounds", Label = "Rifle rounds", Title = "Rifle magazine", About = "30 rounds for the AKMN or the AR-15. Shotguns can't fire them.",
                Refusal = "Buy an AK or an AR-15 first", Dry = "Out of rifle rounds - buy a magazine beside any shell board",
                Signs = new string[] { "RIFLE ${0}", "30 ROUNDS", "AK AND AR-15", "FULL AUTO" },
                Shelf = new string[][] { new string[] { "ak", "ak" }, new string[] { "ar15", "ar15", "ar15" } }
            },
            new AmmoKind
            {
                Type = (ShellType)5, Tag = "pistol", PerBox = 50, Scale = 2.1f, Colour = new Color(1f, 0.80f, 0.50f, 1f), Picture = "pistol_rounds.png",
                Names = "pistol rounds", Label = "Pistol rounds", Title = "Pistol rounds", About = "50 rounds for the Glock 17, the M1911 or the Desert Eagle. Other guns can't fire them.",
                Refusal = "Buy a handgun first", Dry = "Out of pistol rounds - buy some beside any shell board",
                Signs = new string[] { "PISTOL ${0}", "50 ROUNDS", "GLOCK, M1911", "DESERT EAGLE" },
                Shelf = new string[][] { new string[] { "glock", "glock", "glock" }, new string[] { "m1911", "deagle", "m1911" } }
            }
        };
        const int PouchSize = 6;

        static ConfigEntry<bool> automatic;
        static bool off, wasOurs, strip, burst;
        static AmmoKind selling, asking;                           // only while the game sells or writes about them
        static int burstGun = -1;
        static ShellType shells = ShellType.Standard;            // what the shotguns load, while one of our guns is held
        static readonly HashSet<int> loaded = new HashSet<int>();// our guns that came out of a save file
        static HunterProfile loadedFor;
        static FieldInfo pouch, boxSize, interactionGun, hudGun, hudInteraction, use, title, about, outline;
        static MethodInfo setSelected, setNeverBought;
        static Action<SemiAutoShotgun, bool> tryFire;
        static string folder;
        static readonly Dictionary<string, Mesh> rims = new Dictionary<string, Mesh>();

        // what this gun takes now, or null: the game's shells
        static AmmoKind For(int gun)
        {
            if (gun >= 0 && gun < 32) foreach (AmmoKind k in kinds) if (k.Guns[gun] && k.On) return k;
            return null;
        }

        static AmmoKind Of(ShellType type)
        {
            foreach (AmmoKind k in kinds) if (k.Type == type) return k;
            return null;
        }

        public static void Install(Harmony h, ConfigFile config, string root)
        {
            kinds[0].Wanted = config.Bind("Rifles", "RifleAmmo", true, "The AK and the AR-15 take rifle rounds, sold in magazines beside every shell board. Off: they take shotgun shells like the other guns. Online always off.");
            automatic = config.Bind("Rifles", "FullAuto", true, "The AK and the AR-15 keep firing while the trigger is held. Online always off.");
            kinds[0].Price = config.Bind("Rifles", "MagazinePrice", 30, new ConfigDescription("What 30 rifle rounds cost.", new AcceptableValueRange<int>(1, 1000)));
            kinds[1].Wanted = config.Bind("Handguns", "PistolAmmo", true, "The Glock 17, the M1911 and the Desert Eagle take pistol rounds, sold beside every shell board. Off: they take shotgun shells like the other guns. Online always off.");
            kinds[1].Price = config.Bind("Handguns", "BoxPrice", 30, new ConfigDescription("What 50 pistol rounds cost.", new AcceptableValueRange<int>(1, 1000)));
            folder = root;
            foreach (PackGun p in GunCatalog.Packs) foreach (AmmoKind k in kinds) k.Guns[p.Info.gunId] = p.Info.ammo == k.Tag;
            Type me = typeof(Ammo), gun = typeof(SemiAutoShotgun), hud = typeof(HuntHud), item = typeof(Interactable), hunter = typeof(HunterProfile);
            try
            {
                pouch = Need(AccessTools.Field(hunter, "pouch"), "HunterProfile.pouch");
                boxSize = Need(AccessTools.Field(gun, "boxSize"), "SemiAutoShotgun.boxSize");
                interactionGun = Need(AccessTools.Field(typeof(HunterInteraction), "shotgun"), "HunterInteraction.shotgun");
                hudGun = Need(AccessTools.Field(hud, "shotgun"), "HuntHud.shotgun");
                hudInteraction = Need(AccessTools.Field(hud, "interaction"), "HuntHud.interaction");
                use = Need(AccessTools.Field(item, "use"), "Interactable.use");
                title = Need(AccessTools.Field(item, "title"), "Interactable.title");
                about = Need(AccessTools.Field(item, "description"), "Interactable.description");
                outline = Need(AccessTools.Field(item, "hoverOutline"), "Interactable.hoverOutline");
                setSelected = Need(AccessTools.PropertySetter(gun, "Selected"), "SemiAutoShotgun.Selected");
                setNeverBought = Need(AccessTools.PropertySetter(gun, "NeverBought"), "SemiAutoShotgun.NeverBought");
                tryFire = (Action<SemiAutoShotgun, bool>)Delegate.CreateDelegate(typeof(Action<SemiAutoShotgun, bool>), Need(AccessTools.Method(gun, "TryFire"), "SemiAutoShotgun.TryFire"));

                // the pouch has room for the new kind even when it is not used, so that a save file never loses it
                h.Patch(Need(AccessTools.Constructor(hunter, new Type[] { typeof(string), typeof(bool), typeof(int) }), "HunterProfile()"), null, Mine("AfterNew"));
                h.Patch(Need(AccessTools.Method(hunter, "Restore"), "HunterProfile.Restore"), null, Mine("AfterRestore"));
                h.Patch(Need(AccessTools.PropertyGetter(hunter, "PouchShells"), "HunterProfile.PouchShells"), null, Mine("AfterPouchShells"));
                h.Patch(Need(AccessTools.Method(hunter, "FireShell"), "HunterProfile.FireShell"), null, Mine("AfterFireShell"));
                h.Patch(Need(AccessTools.PropertyGetter(gun, "Reserve"), "SemiAutoShotgun.Reserve"), null, Mine("AfterReserve"));
                h.Patch(Need(AccessTools.PropertyGetter(gun, "Capacity"), "SemiAutoShotgun.Capacity"), null, Mine("AfterCapacity"));
                h.Patch(Need(AccessTools.Method(gun, "Update"), "SemiAutoShotgun.Update"), Mine("BeforeUpdate"), Mine("AfterUpdate"));
                h.Patch(Need(AccessTools.Method(gun, "AddShells"), "SemiAutoShotgun.AddShells"), Mine("BeforeAdd"));
                h.Patch(Need(AccessTools.Method(item, "IsShellBox"), "Interactable.IsShellBox"), Mine("BeforeIsShellBox"));
                h.Patch(Need(AccessTools.Method(item, "ShellName"), "Interactable.ShellName"), Mine("BeforeName"));
                h.Patch(Need(AccessTools.Method(item, "ShellsName"), "Interactable.ShellsName"), Mine("BeforeName"));
                h.Patch(Need(AccessTools.Method(item, "ShellColour"), "Interactable.ShellColour"), Mine("BeforeColour"));
                h.Patch(Need(AccessTools.Method(hud, "HullColor"), "HuntHud.HullColor"), Mine("BeforeColour"));
                h.Patch(Need(AccessTools.Method(typeof(ShopIcons), "Shell"), "ShopIcons.Shell"), Mine("BeforePicture"));
                h.Patch(Need(AccessTools.Method(typeof(HuntEconomy), "BoxPrice"), "HuntEconomy.BoxPrice"), Mine("BeforePrice"));
                h.Patch(Need(AccessTools.Method(typeof(HunterInteraction), "Perform"), "HunterInteraction.Perform"), Mine("BeforePerform"), null, null, Mine("AfterSale"), null);
                h.Patch(Need(AccessTools.Method(hud, "DrawTooltip"), "HuntHud.DrawTooltip"), Mine("BeforeTooltip"), null, null, Mine("AfterSale"), null);
                h.Patch(Need(AccessTools.Method(typeof(Lessons), "BoughtShells"), "Lessons.BoughtShells"), Mine("BeforeLesson"));
                h.Patch(Need(AccessTools.Method(hud, "DrawShellSlots"), "HuntHud.DrawShellSlots"), Mine("BeforeSlots"));
                h.Patch(Need(AccessTools.Method(hud, "DrawTopBars"), "HuntHud.DrawTopBars"), Mine("BeforeBars"), null, null, Mine("AfterBars"), null);
                h.Patch(Need(AccessTools.Method(hud, "DrawPrompt"), "HuntHud.DrawPrompt"), Mine("BeforePrompt"), null, null, Mine("AfterPrompt"), null);
                h.Patch(Need(AccessTools.Method(hud, "DrawChangeHint"), "HuntHud.DrawChangeHint"), Mine("BeforeChangeHint"));
                h.Patch(Need(AccessTools.Method(typeof(Loc), "T", new Type[] { typeof(string) }), "Loc.T"), Mine("BeforeText"));
                h.Patch(Need(AccessTools.Method(typeof(TrainingRange), "KeepArmed"), "TrainingRange.KeepArmed"), null, Mine("AfterArmed"));
            }
            catch (Exception e) { off = true; Plugin.Log.LogError("Rifle and pistol ammunition is switched off, these guns take shells: " + e); }
        }

        static HarmonyMethod Mine(string name) { return new HarmonyMethod(typeof(Ammo).GetMethod(name)); }

        static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("the game no longer has " + name);
            return member;
        }

        static HunterProfile Me { get { return HuntEconomy.Instance != null ? HuntEconomy.Instance.Player : null; } }

        static int seen;
        static SemiAutoShotgun last;

        // ---- the pouch

        static int Left(HunterProfile p, AmmoKind k) { int[] a = (int[])pouch.GetValue(p); return a.Length > (int)k.Type ? a[(int)k.Type] : 0; }

        public static void AfterNew(HunterProfile __instance, bool isPlayer)
        {
            if (!isPlayer) return;
            int[] usual = (int[])pouch.GetValue(__instance);
            if (usual.Length >= PouchSize) return;
            int[] more = new int[PouchSize];
            usual.CopyTo(more, 0);
            pouch.SetValue(__instance, more);
        }

        // The game reads any number above 3 as a blue shell.
        public static void AfterRestore(HunterProfile __instance, ProfileData data)
        {
            if (data == null || data.copies == null || !__instance.IsPlayer) return;
            loaded.Clear();
            loadedFor = __instance;
            foreach (CopyGun c in data.copies)
            {
                if (c == null || c.shells == null || c.gun < 8 || c.gun > 31) continue;
                List<ShellType> now = (List<ShellType>)__instance.ShellsIn(c.gun);
                AmmoKind takes = For(c.gun);
                for (int i = Mathf.Min(now.Count, c.shells.Length) - 1; i >= 0; i--)
                {
                    AmmoKind was = Of((ShellType)c.shells[i]);
                    if (was == null) continue;
                    if (was == takes) now[i] = was.Type;
                    else { now.RemoveAt(i); __instance.AddToPouch(was.Type, 1); }       // online or switched off: kept for later
                }
                if (takes != null) loaded.Add(c.gun);
            }
        }

        public static void AfterPouchShells(HunterProfile __instance, ref int __result)
        {
            if (__instance.IsPlayer) foreach (AmmoKind k in kinds) if (!(k.On && Owns(__instance, k))) __result -= Left(__instance, k);     // else a hunter with nothing to shoot would not count as broke
        }

        // a gun that fires them
        static bool Owns(HunterProfile p, AmmoKind k)
        {
            for (int i = 0; i < k.Guns.Length; i++) if (k.Guns[i] && p.Owns(i)) return true;
            return false;
        }

        // what the gun in the hands can be loaded with
        public static void AfterReserve(SemiAutoShotgun __instance, ref int __result)
        {
            HunterProfile p = Me;
            if (p == null || off) return;
            AmmoKind k = For(__instance.EquippedSlot);
            if (k != null) { __result = Left(p, k); return; }
            __result = 0;
            for (int i = 0; i < 4; i++) __result += p.Pouch((ShellType)i);
        }

        // From here on it is a shot like any other.
        public static void AfterFireShell(ref ShellType fired) { if (Of(fired) != null) fired = ShellType.Standard; }

        // ---- the gun in the hands

        public static void BeforeUpdate(SemiAutoShotgun __instance)
        {
            HunterProfile p = Me;
            if (p == null) return;
            try
            {
                if (last != __instance) { last = __instance; wasOurs = false; shells = ShellType.Standard; }       // another map or save
                AmmoKind now = For(__instance.EquippedSlot);
                bool shell = Of(__instance.Selected) == null;
                if (now != null)
                {
                    if (!wasOurs && shell) shells = __instance.Selected;
                    if (__instance.Selected != now.Type) Select(__instance, now.Type);
                    if (__instance.NeverBought) setNeverBought.Invoke(__instance, new object[] { false });           // no lesson about shells
                    Unload(p, __instance.EquippedSlot, now.Type);
                }
                else if (!shell) Select(__instance, shells);
                else shells = __instance.Selected;
                wasOurs = now != null;
                if (loaded.Count > 0) TopUp(__instance, p);
            }
            catch (Exception e) { off = true; Plugin.Once("rifle and pistol rounds", e); }
        }

        // shells bought with one of our guns in the hands: the shotgun takes them if it has none of the kind it used last
        public static void BeforeAdd(SemiAutoShotgun __instance, ShellType type)
        {
            HunterProfile p = Me;
            if (p != null && Of(type) == null && For(__instance.EquippedSlot) != null && p.Pouch(shells) == 0) shells = type;
        }

        static void Select(SemiAutoShotgun gun, ShellType type) { setSelected.Invoke(gun, new object[] { type }); }

        // shells that were loaded before the gun had rounds of its own, or online, go back to the pouch
        static void Unload(HunterProfile p, int gun, ShellType takes)
        {
            List<ShellType> inside = (List<ShellType>)p.ShellsIn(gun);
            for (int i = inside.Count - 1; i >= 0; i--)
                if (inside[i] != takes) { p.AddToPouch(inside[i], 1); inside.RemoveAt(i); }
        }

        // A save file holds no more rounds in a gun than the game's own gun takes; the rest was put in the pouch. Put it back.
        static void TopUp(SemiAutoShotgun gun, HunterProfile p)
        {
            if (loadedFor == p)
                foreach (int id in loaded)
                {
                    GunRig rig = gun.RigIn(id);
                    AmmoKind k = For(id);
                    List<ShellType> inside = (List<ShellType>)p.ShellsIn(id);
                    if (rig == null || k == null || inside.Count == 0 || inside.Count != Saves.Vanilla(HunterProfile.KindOf(id)) || inside[0] != k.Type) continue;
                    int more = Mathf.Clamp(rig.capacity - inside.Count, 0, Left(p, k));
                    p.AddToPouch(k.Type, -more);
                    for (int i = 0; i < more; i++) inside.Add(k.Type);
                }
            loaded.Clear();
        }

        public static void AfterUpdate(SemiAutoShotgun __instance, HunterLook ___look, bool ___firePending, ref float ___nextShotTime)
        {
            // B chooses among shotgun shells only
            AmmoKind takes = wasOurs ? For(__instance.EquippedSlot) : null;
            if (takes != null && __instance.Selected != takes.Type) Select(__instance, takes.Type);

            if (Time.frameCount != seen + 1) burst = false;          // dead or away meanwhile
            seen = Time.frameCount;
            Mouse m = Mouse.current;
            if (off || !automatic.Value || m == null || !m.leftButton.isPressed || NetSession.IsMultiplayer) { burst = false; return; }
            if (m.leftButton.wasPressedThisFrame) 
            {
                burst = ___look.InputActive && ___look.LockFrame != Time.frameCount && !EaglePieces.Carrying;     // the click that returns to the game is no shot
                burstGun = __instance.EquippedSlot;
                return;
            }
            if (!burst) return;
            HoldTrigger(__instance, ___look, ___firePending, ref ___nextShotTime);
        }

        // The trigger is still down: the next round as soon as the bolt is home. Stops when empty; the next burst needs a new pull.
        static void HoldTrigger(SemiAutoShotgun gun, HunterLook look, bool pending, ref float next)
        {
            GunVisual v = Cards.Of(gun.EquippedSlot);
            HunterProfile p = Me;
            if (v == null || !v.Gun.Info.fullAuto || p == null || gun.EquippedSlot != burstGun || p.GunShells == 0 || gun.IsReloading
                || !look.InputActive || look.LockFrame == Time.frameCount || EaglePieces.Carrying) { burst = false; return; }
            if (pending || Time.time < next) return;
            float due = next, cycle = v.Rig.cycleTime;
            tryFire(gun, false);
            // the same rate of fire at any frame rate
            if (next > Time.time && Time.time - due < cycle) next = due + cycle;
        }

        public static void AfterArmed()
        {
            HunterProfile p = Me;
            if (p == null || !TrainingRange.Active) return;
            foreach (AmmoKind k in kinds)
            {
                int left = k.On ? Left(p, k) : 300;
                if (left < 300) p.AddToPouch(k.Type, 300 - left);
            }
        }

        // ---- the shop

        static AmmoKind OnShelf(Interactable i)
        {
            AmmoShelf s = i != null ? i.GetComponent<AmmoShelf>() : null;
            return s != null ? kinds[s.Kind] : null;
        }

        public static bool BeforeIsShellBox(Interactable.Use use, ref ShellType type, ref bool __result)
        {
            if (selling == null || use != Interactable.Use.BuyShells) return true;
            type = selling.Type;
            __result = true;
            return false;
        }

        public static bool BeforeName(ShellType type, ref string __result) { AmmoKind k = Of(type); if (k == null) return true; __result = k.Names; return false; }
        public static bool BeforeColour(ShellType type, ref Color __result) { AmmoKind k = Of(type); if (k == null) return true; __result = k.Colour; return false; }
        public static bool BeforePrice(ShellType type, ref int __result) { AmmoKind k = Of(type); if (k == null) return true; __result = k.Price.Value; return false; }
        public static bool BeforeLesson(ShellType type) { return Of(type) == null; }

        public static bool BeforePicture(ShellType type, ref Texture2D __result)
        {
            AmmoKind k = Of(type);
            if (k == null) return true;
            __result = Picture(k);
            return false;
        }

        static Texture2D Picture(AmmoKind k)
        {
            if (k.Texture == null) k.Texture = GunModel.Icon(Path.Combine(folder, k.Picture));
            return k.Texture;
        }

        public static bool BeforePerform(HunterInteraction __instance, Interactable item, ref SemiAutoShotgun __state)
        {
            // else the shopkeeper's help for the broke would pay for one magazine after the other
            AmmoKind k = OnShelf(item);
            if (k != null && k.On && Me != null && !Owns(Me, k))
            {
                HuntHud.Notice(k.Refusal);
                if (HuntAudio.Instance != null) HuntAudio.Instance.Deny();
                return false;
            }
            __state = Sell(item, interactionGun.GetValue(__instance) as SemiAutoShotgun);
            return true;
        }

        public static void BeforeTooltip(HuntHud __instance, ref SemiAutoShotgun __state)
        {
            HunterInteraction i = hudInteraction.GetValue(__instance) as HunterInteraction;
            __state = i != null ? Sell(i.Focus, hudGun.GetValue(__instance) as SemiAutoShotgun) : null;
        }

        static int usualBox = 25;

        static SemiAutoShotgun Sell(Interactable item, SemiAutoShotgun gun)
        {
            AmmoKind k = OnShelf(item);
            if (gun == null || k == null) return null;
            selling = k;
            usualBox = (int)boxSize.GetValue(gun);
            boxSize.SetValue(gun, k.PerBox);
            return gun;
        }

        public static void AfterSale(SemiAutoShotgun __state)
        {
            if (__state == null) return;
            selling = null;
            boxSize.SetValue(__state, usualBox);
        }

        // Every shell board is the same. The shelves go on its open side, one beside the other, made of the board's own wood and signs.
        public static void BuildShelves(Material gunMaterial)
        {
            if (MapRules.DoubleAndRedOnly || gunMaterial == null) return;
            try
            {
                List<Interactable> boards = new List<Interactable>();
                foreach (Interactable box in UnityEngine.Object.FindObjectsByType<Interactable>(FindObjectsSortMode.None))
                    if (box.Kind == Interactable.Use.BuyShells && OnShelf(box) == null) boards.Add(box);
                int place = 0;
                foreach (AmmoKind k in kinds)
                {
                    List<PackGun> guns = GunCatalog.Packs.FindAll(delegate(PackGun g) { return g.Info.ammo == k.Tag && g.Slots.ContainsKey("Magazine"); });
                    if (!k.On || guns.Count == 0) continue;
                    int built = 0;
                    foreach (Interactable box in boards) if (box.transform.Find(k.Label) == null && Shelf(box, k, guns, gunMaterial, First + place * Step)) built++;
                    if (built > 0) Plugin.Log.LogInfo(k.Label + " on sale at " + built + " shell boards");
                    place++;
                }
            }
            catch (Exception e) { Plugin.Log.LogError("No rifle or pistol rounds in the shop: " + e); }
        }

        const float First = 1.735f, Wide = 0.68f, Step = 0.74f;      // on the shell board: +X the viewer's left, +Y up, +Z to the viewer

        static bool Shelf(Interactable box, AmmoKind k, List<PackGun> guns, Material gunMaterial, float middle)
        {
            Transform board = box.transform, plank = board.Find("Power Plank");
            MeshRenderer wood = plank != null ? plank.GetComponent<MeshRenderer>() : null;
            GameObject[] rim = outline.GetValue(box) as GameObject[];
            if (wood == null || rim == null || rim.Length == 0 || rim[0] == null) { Plugin.Log.LogWarning("Another kind of shell board, no " + k.Names + " here: " + board.name); return false; }
            GameObject go = new GameObject(k.Label);
            go.transform.SetParent(board, false);
            go.layer = box.gameObject.layer;
            go.SetActive(false);

            for (int i = 0; i < 4; i++) Wood(go.transform, wood, new Vector3(middle, 0.80f + 0.345f * i, 0f), new Vector3(Wide, 0.34f, 0.05f));
            Wood(go.transform, wood, new Vector3(middle + Wide * 0.5f + 0.03f, 0.80f, -0.005f), new Vector3(0.09f, 2.50f, 0.09f));
            Wood(go.transform, wood, new Vector3(middle, 1.125f, 0.14f), new Vector3(Wide, 0.03f, 0.26f));
            Wood(go.transform, wood, new Vector3(middle, 1.505f, 0.14f), new Vector3(Wide, 0.03f, 0.26f));
            BoxCollider solid = new GameObject("Solid").AddComponent<BoxCollider>();
            solid.transform.SetParent(go.transform, false);
            solid.gameObject.layer = go.layer;
            solid.center = new Vector3(middle, 1f, 0f);
            solid.size = new Vector3(Wide, 2f, 0.12f);

            Lamp(board.Find("LED Top Shelf"), go.transform, middle);
            Lamp(board.Find("LED Low Shelf"), go.transform, middle);
            string[] like = { "Price Red", "Power Red", "Spread Red", "Range Red" };
            for (int i = 0; i < like.Length; i++) Sign(board, go.transform, like[i], string.Format(k.Signs[i], k.Price.Value), middle);

            GameObject sale = new GameObject("Magazines");
            sale.transform.SetParent(go.transform, false);
            sale.layer = go.layer;
            BoxCollider reach = sale.AddComponent<BoxCollider>();
            reach.isTrigger = true;
            reach.center = new Vector3(middle, 1f, 0.16f);
            reach.size = new Vector3(Wide + 0.02f, 2f, 0.65f);
            List<GameObject> rims = new List<GameObject>();
            Material[] rimMaterial = rim[0].GetComponent<Renderer>().sharedMaterials;
            for (int row = 0; row < 2; row++)
            {
                string[] names = k.Shelf[row];
                int n = names.Length;
                for (int i = 0; i < n; i++)
                {
                    PackGun g = guns.Find(delegate(PackGun x) { return x.Info.id == names[i]; });
                    if (g == null) g = guns[Mathf.Min(row, guns.Count - 1)];
                    rims.Add(Magazine(sale.transform, g, gunMaterial, rimMaterial, new Vector3(middle + (0.5f * (n - 1) - i) * (Wide - 0.06f) / n, row == 0 ? 1.52f : 1.14f, 0.15f), i % 2 == 0 ? 7f : -5f, rim[0].layer, k.Scale));
                }
            }
            rims.RemoveAll(delegate(GameObject r) { return r == null; });
            Interactable shelf = sale.AddComponent<Interactable>();
            sale.AddComponent<AmmoShelf>().Kind = Array.IndexOf(kinds, k);
            use.SetValue(shelf, Interactable.Use.BuyShells);
            title.SetValue(shelf, k.Title);
            about.SetValue(shelf, k.About);
            outline.SetValue(shelf, rims.ToArray());
            go.SetActive(true);
            return true;
        }

        // not the plank's own mesh: some maps have baked it into one mesh with the whole camp
        static Mesh cube;
        static Mesh Cube()
        {
            if (cube != null) return cube;
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube = go.GetComponent<MeshFilter>().sharedMesh;
            go.SetActive(false);
            UnityEngine.Object.Destroy(go);
            return cube;
        }

        static void Wood(Transform on, MeshRenderer like, Vector3 at, Vector3 size)
        {
            GameObject go = new GameObject("Wood");
            go.layer = like.gameObject.layer;
            go.transform.SetParent(on, false);
            go.transform.localPosition = at;
            go.transform.localScale = size;
            go.AddComponent<MeshFilter>().sharedMesh = Cube();
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = like.sharedMaterials;
            r.shadowCastingMode = like.shadowCastingMode;
            r.receiveShadows = like.receiveShadows;
        }

        // the lamps over the column beside it once more, and a short piece of the light strip
        static void Lamp(Transform strip, Transform on, float middle)
        {
            if (strip == null) return;
            Light nearest = null;
            foreach (Light l in strip.GetComponentsInChildren<Light>(true))
                if (nearest == null || l.transform.localPosition.x > nearest.transform.localPosition.x + 0.01f) nearest = l;
            foreach (Transform t in strip)
            {
                bool lamp = nearest != null && t.GetComponent<Light>() != null && Mathf.Abs(t.localPosition.x - nearest.transform.localPosition.x) < 0.01f, bar = t.name == "Channel" || t.name == "Diffuser";
                if (!lamp && !bar) continue;
                GameObject go = UnityEngine.Object.Instantiate(t.gameObject, on, false);
                go.name = "Shelf " + t.name;
                Vector3 at = strip.localPosition + t.localPosition;
                go.transform.localPosition = new Vector3(middle, at.y, at.z);
                if (bar) go.transform.localScale = new Vector3(Wide - 0.02f, t.localScale.y, t.localScale.z);
            }
        }

        static void Sign(Transform board, Transform on, string like, string text, float middle)
        {
            Transform from = board.Find(like);
            if (from == null) return;
            GameObject go = UnityEngine.Object.Instantiate(from.gameObject, on, false);
            foreach (MonoBehaviour b in go.GetComponents<MonoBehaviour>()) UnityEngine.Object.DestroyImmediate(b);
            go.name = text;
            Vector3 at = from.localPosition;
            go.transform.localPosition = new Vector3(middle, at.y, at.z);
            TextMesh t = go.GetComponent<TextMesh>();
            if (t != null) t.text = text;
        }

        // One magazine standing on a shelf, seen from its side, larger than life like the boxes beside it. Returns its white rim.
        static GameObject Magazine(Transform on, PackGun gun, Material gunMaterial, Material[] rimMaterial, Vector3 at, float turn, int rimLayer, float scale)
        {
            Bounds all = new Bounds();
            List<PackGun.Piece> pieces = gun.Usual("Magazine");
            if (pieces.Count == 0) return null;
            for (int i = 0; i < pieces.Count; i++)
            {
                Bounds b = new Bounds();
                b.SetMinMax(pieces[i].Part.Low, pieces[i].Part.High);
                if (i == 0) all = b; else all.Encapsulate(b);
            }
            GameObject go = new GameObject("Magazine");
            go.layer = on.gameObject.layer;
            go.transform.SetParent(on, false);
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.Euler(0f, 90f + turn, 0f);
            go.transform.localScale = Vector3.one * scale;
            GameObject rim = new GameObject("Hover Outline");
            rim.layer = rimLayer;
            rim.transform.SetParent(go.transform, false);
            rim.SetActive(false);
            foreach (PackGun.Piece p in pieces)
            {
                Mesh edge = Rim(p);
                Vector3 place = p.Part.Pivot - new Vector3(all.center.x, all.min.y, all.center.z);
                Material[] own = new Material[p.Part.MaterialIds.Length];
                for (int i = 0; i < own.Length; i++) own[i] = p.Model.MaterialFor(p.Part.MaterialIds[i], gunMaterial);
                Show(go.transform, p.Part.Mesh, own, place);
                Show(rim.transform, edge != null ? edge : p.Part.Mesh, rimMaterial, place).shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            return rim;
        }

        static MeshRenderer Show(Transform on, Mesh mesh, Material[] materials, Vector3 at)
        {
            GameObject go = new GameObject(mesh.name);
            go.layer = on.gameObject.layer;
            go.transform.SetParent(on, false);
            go.transform.localPosition = at;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = materials;
            return r;
        }

        // The rim is the model blown up along its normals: corners must share one normal or it tears open.
        static Mesh Rim(PackGun.Piece p)
        {
            Mesh m;
            if (rims.TryGetValue(p.Key, out m) && m != null) return m;
            m = p.Part.Smooth();                 // null once the model is on the graphics card
            if (m != null) rims[p.Key] = m;
            return m;
        }

        // ---- the screen

        static AmmoKind InHand(HuntHud hud)
        {
            SemiAutoShotgun g = hudGun.GetValue(hud) as SemiAutoShotgun;
            return g != null ? For(g.EquippedSlot) : null;
        }

        // With a rifle or a handgun in the hands: its rounds instead of the four kinds of shells.
        public static bool BeforeSlots(HuntHud __instance, float u)
        {
            HunterProfile p = Me;
            AmmoKind k = InHand(__instance);
            if (p == null || k == null) return true;
            SemiAutoShotgun gun = (SemiAutoShotgun)hudGun.GetValue(__instance);
            float size = 96f * u, edge = 40f * u;
            Rect r = new Rect(Screen.width - edge - size, Screen.height - edge - size, size, size);
            int left = Left(p, k);
            float dry = Time.time - gun.DryFireTime, bought = Mathf.Clamp01(1.4f - (Time.time - gun.LastPurchaseTime));
            float red = left == 0 && dry < 1.2f ? (1f - dry / 1.2f) * (0.55f + 0.45f * Mathf.Cos(dry * 18f)) : 0f;
            HudStyle.Text(new Rect(r.xMax - 300f * u, r.y - 44f * u, 300f * u, 34f * u), Loc.T(k.Label), 24f, HudStyle.White, TextAnchor.MiddleRight);
            HudStyle.Box(r, Color.Lerp(new Color(1f, 1f, 1f, 0.3f + 0.16f * bought), new Color(1f, 0.12f, 0.08f, 0.8f), red), 4f, 12f);
            if (Picture(k) != null) HudStyle.Icon(new Rect(r.x + size * 0.13f, r.y + size * 0.06f, size * 0.7f, size * 0.7f), Picture(k), new Color(1f, 1f, 1f, left > 0 ? 1f : Mathf.Lerp(0.45f, 1f, red)));
            Color ink = left > 0 ? Color.Lerp(HudStyle.White, HudStyle.Green, bought) : Color.Lerp(new Color(1f, 1f, 1f, 0.45f), HudStyle.White, red);
            HudStyle.Text(new Rect(r.x, r.yMax - 36f * u, r.width - 10f * u, 32f * u), HudStyle.Number(left), 28f, ink, TextAnchor.MiddleRight);
            return false;
        }

        // The row of rounds under the stamina bar: the game's gaps are too wide for more than a dozen, and its pieces look like shells.
        public static void BeforeBars(HuntHud __instance, ref int __state)
        {
            SemiAutoShotgun g = hudGun.GetValue(__instance) as SemiAutoShotgun;
            __state = g != null ? g.Capacity : 0;
            strip = __state > 12 || __state > 0 && InHand(__instance) != null;
        }

        public static void AfterCapacity(ref int __result) { if (strip) __result = 0; }

        public static void AfterBars(float u, int __state)
        {
            if (!strip) return;
            strip = false;
            HunterProfile p = Me;
            if (p == null || Event.current.type != EventType.Repaint) return;
            IReadOnlyList<ShellType> inside = p.Gun;
            float all = 460f * u, x = (Screen.width - all) * 0.5f + 7f * u, gap = __state > 40 ? 2f * u : 4f * u, wide = (all - 14f * u - gap * (__state - 1)) / __state;
            for (int i = 0; i < __state; i++)
            {
                Rect r = new Rect(x + i * (wide + gap), 117f * u, wide, 24f * u);
                bool full = i < inside.Count;
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, full ? Interactable.ShellColour(inside[i]) : new Color(1f, 1f, 1f, 0.12f), 0f, Mathf.Min(3f * u, wide * 0.4f));
            }
        }

        public static bool BeforeChangeHint(HuntHud __instance) { return InHand(__instance) == null; }     // there is one kind only

        public static void BeforePrompt(HuntHud __instance) { asking = InHand(__instance); }
        public static void AfterPrompt() { asking = null; }

        public static bool BeforeText(string english, ref string __result)
        {
            if (asking == null) return true;
            if (english == "Out of shells - buy a box at any shop") { __result = asking.Dry; return false; }
            if (english == "Load shells") { __result = "Change magazine"; return false; }
            return true;
        }
    }
}
