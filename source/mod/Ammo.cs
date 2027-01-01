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
            public string Names, Label, Short, Title, About, Refusal, Dry, Picture;
            public string[] Signs;                   // price, amount and two lines; {0}: the price
            public string[][] Shelf;                 // which guns' magazines stand on the upper and the lower shelf
            public int Column;                       // 0 or 1: where it stands when there is not a column for each
            public bool Crate;                       // sold at the dynamite crate (see Explosives), not beside the shell boards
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
                Names = "rifle rounds", Label = "Rifle rounds", Short = "Rounds", Title = "Rifle rounds", About = "30 rounds for the AKMN, the AR-15, the Kar98k or the M134. Shotguns can't fire them.",
                Refusal = "Buy a rifle first", Dry = "Out of rifle rounds - buy some beside any shell board",
                Signs = new string[] { "RIFLE ${0}", "30 ROUNDS", "AK, AR-15", "KAR98K, M134" },
                Shelf = new string[][] { new string[] { "ak", "ak" }, new string[] { "ar15", "ar15", "ar15" } }
            },
            new AmmoKind
            {
                Type = (ShellType)5, Tag = "pistol", PerBox = 50, Scale = 2.1f, Colour = new Color(1f, 0.80f, 0.50f, 1f), Picture = "pistol_rounds.png",
                Names = "pistol rounds", Label = "Pistol rounds", Short = "Rounds", Column = 1, Title = "Pistol rounds", About = "50 rounds for the handguns, the .357 Python, the Henry and the PPSh-41. Other guns can't fire them.",
                Refusal = "Buy a handgun, the Henry or the PPSh-41 first", Dry = "Out of pistol rounds - buy some beside any shell board",
                Signs = new string[] { "PISTOL ${0}", "50 ROUNDS", "HANDGUNS", "HENRY, PPSH" },
                Shelf = new string[][] { new string[] { "glock", "deagle", "glock" }, new string[] { "m1911", "ppsh", "m1911" } }
            },
            new AmmoKind
            {
                Type = (ShellType)Heavy, Tag = "heavy", PerBox = 10, Scale = 1.3f, Colour = new Color(0.86f, 0.45f, 0.20f, 1f), Picture = "heavy_rounds.png",
                Names = ".50 rounds", Label = ".50 rounds", Short = "Rounds", Title = ".50 magazine", About = "10 rounds for the Barrett M82. Nothing else can fire them.",
                Refusal = "Buy the Barrett M82 first", Dry = "Out of .50 rounds - buy a magazine beside any shell board",
                Signs = new string[] { ".50 ${0}", "10 ROUNDS", "BARRETT M82", "BOSS BIRDS" },
                Shelf = new string[][] { new string[] { "barrett", "barrett" }, new string[] { "barrett", "barrett" } }
            },
            new AmmoKind
            {
                Type = (ShellType)Bolt, Tag = "bolt", PerBox = 10, Scale = 1.3f, Colour = new Color(0.72f, 0.52f, 0.32f, 1f), Picture = "bolts.png",
                Names = "crossbow bolts", Label = "Crossbow bolts", Short = "Bolts", Column = 1, Title = "Crossbow bolts", About = "10 bolts for the crossbow. No bang, so a miss does not scare the flock.",
                Refusal = "Buy the crossbow first", Dry = "Out of bolts - buy some beside any shell board",
                Signs = new string[] { "BOLTS ${0}", "10 BOLTS", "CROSSBOW", "SILENT" },
                Shelf = new string[][] { new string[] { "crossbow", "crossbow", "crossbow" }, new string[] { "crossbow", "crossbow", "crossbow" } }
            },
            new AmmoKind
            {
                Type = (ShellType)Rocket, Tag = "rocket", PerBox = 1, Crate = true, Scale = 1f, Colour = new Color(0.74f, 0.86f, 0.46f, 1f), Picture = "rockets.png",
                Names = "rocket", Label = "Rockets", Short = "Rockets", Title = "Rocket", About = "One rocket for the RPG-7 or the bazooka. Mind your feet.",
                Refusal = "Buy the RPG-7 first", Dry = "Out of rockets - buy some at the dynamite crate"
            },
            new AmmoKind
            {
                Type = (ShellType)Grenade40, Tag = "grenade40", PerBox = 3, Crate = true, Scale = 1f, Colour = new Color(0.96f, 0.80f, 0.36f, 1f), Picture = "grenades40.png",
                Names = "40 mm grenades", Label = "40 mm grenades", Short = "Grenades", Title = "40 mm grenades", About = "3 grenades for the M79. They fly in an arc.",
                Refusal = "Buy the M79 first", Dry = "Out of 40 mm grenades - buy some at the dynamite crate"
            }
        };
        // Places in the pouch. 0-3 are the game's shells. Never renumber: save files hold them.
        public const int Rifle = 4, Pistol = 5, Heavy = 6, Bolt = 7, Rocket = 8, Grenade40 = 9, Frag = 10, Stick = 11, Smoke = 12;
        const int PouchSize = 13;

        // For things that are carried in the pouch but not loaded into a gun by the game (thrown grenades), and for the shops that sell them.
        public static int Count(int place)
        {
            HunterProfile p = Me;
            int[] a = p != null && pouch != null ? (int[])pouch.GetValue(p) : null;
            return a != null && place >= 0 && place < a.Length ? a[place] : 0;
        }

        public static void Add(int place, int n)
        {
            HunterProfile p = Me;
            int[] a = p != null && pouch != null ? (int[])pouch.GetValue(p) : null;
            if (a != null && place >= 0 && place < a.Length) a[place] = Mathf.Max(0, a[place] + n);
        }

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
            kinds[0].Wanted = config.Bind("Rifles", "RifleAmmo", true, "The AK, the AR-15, the Kar98k and the M134 minigun take rifle rounds, sold beside every shell board. Off: they take shotgun shells like the other guns. Online always off.");
            automatic = config.Bind("Rifles", "FullAuto", true, "The AK, the AR-15 and the PPSh-41 keep firing while the trigger is held. The M134 minigun always does. Online always off.");
            kinds[0].Price = config.Bind("Rifles", "MagazinePrice", 30, new ConfigDescription("What 30 rifle rounds cost.", new AcceptableValueRange<int>(1, 1000)));
            kinds[1].Wanted = config.Bind("Handguns", "PistolAmmo", true, "The handguns, the .357 Python, the Henry and the PPSh-41 take pistol rounds, sold beside every shell board. Off: they take shotgun shells like the other guns. Online always off.");
            kinds[1].Price = config.Bind("Handguns", "BoxPrice", 30, new ConfigDescription("What 50 pistol rounds cost.", new AcceptableValueRange<int>(1, 1000)));
            kinds[2].Wanted = config.Bind("Rifles", "HeavyAmmo", true, "The Barrett M82 takes .50 rounds, sold beside every shell board. Off: it takes shotgun shells. Online always off.");
            kinds[2].Price = config.Bind("Rifles", "HeavyPrice", 60, new ConfigDescription("What 10 rounds of .50 cost.", new AcceptableValueRange<int>(1, 1000)));
            kinds[3].Wanted = config.Bind("Crossbow", "Bolts", true, "The crossbow takes bolts, sold beside every shell board. Off: it takes shotgun shells. Online always off.");
            kinds[3].Price = config.Bind("Crossbow", "BoltPrice", 25, new ConfigDescription("What 10 bolts cost.", new AcceptableValueRange<int>(1, 1000)));
            kinds[4].Wanted = config.Bind("Explosives", "Rockets", true, "The RPG-7 and the bazooka take rockets, sold at the dynamite crate. Off: they take shotgun shells. Online always off.");
            kinds[4].Price = config.Bind("Explosives", "RocketPrice", 50, new ConfigDescription("What one rocket costs.", new AcceptableValueRange<int>(1, 1000)));
            kinds[5].Wanted = config.Bind("Explosives", "Grenades40", true, "The M79 takes 40 mm grenades, sold at the dynamite crate. Off: it takes shotgun shells. Online always off.");
            kinds[5].Price = config.Bind("Explosives", "Grenade40Price", 60, new ConfigDescription("What three 40 mm grenades cost.", new AcceptableValueRange<int>(1, 1000)));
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
                h.Patch(Need(AccessTools.Method(hunter, "Restore"), "HunterProfile.Restore"), Mine("BeforeRestore"), Mine("AfterRestore"));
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

        // Up to 0.4.0 the shop sold second and third copies of the game's own guns under numbers that are new guns now: money and shells back.
        // Such a save is known by its pouch of six places.
        static readonly int[] spares = { 9, 11, 17, 18, 19, 20, 25, 26, 27, 28, 29 };
        static readonly int[] paid = { 700, 150, 450, 150, 1600, 900 };      // what a copy cost, by the kind of gun
        static string owed;

        public static void BeforeRestore(HunterProfile __instance, ProfileData data)
        {
            if (!__instance.IsPlayer || data == null || data.pouch == null || data.pouch.Length != 6) return;
            int back = 0;
            foreach (int id in spares)
            {
                if ((data.ownedGuns & (1 << id)) == 0) continue;
                data.ownedGuns &= ~(1 << id);
                back += paid[HunterProfile.KindOf(id)];
                for (int i = data.copies != null ? data.copies.Count - 1 : -1; i >= 0; i--)
                {
                    CopyGun c = data.copies[i];
                    if (c == null || c.gun != id) continue;
                    if (c.shells != null) foreach (int s in c.shells) data.pouch[Mathf.Clamp(s, 0, 3)]++;
                    data.copies.RemoveAt(i);
                }
            }
            if (back == 0) return;
            data.money += back;
            owed = "The new guns need the places of your spare guns. You got $" + back + " back for them.";
            Plugin.Log.LogInfo(owed);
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
            if (!__instance.IsPlayer) return;
            int[] a = (int[])pouch.GetValue(__instance);
            for (int i = Frag; i < a.Length; i++) __result -= a[i];
            foreach (AmmoKind k in kinds) if (!(k.On && Owns(__instance, k))) __result -= Left(__instance, k);     // grenades never count, and no rounds without their gun: else a hunter with nothing to shoot would not count as broke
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
            if (owed != null && Time.timeSinceLevelLoad > 4f) { HuntHud.Notice(Loc.T(owed)); owed = null; }
            // B chooses among shotgun shells only
            AmmoKind takes = wasOurs ? For(__instance.EquippedSlot) : null;
            if (takes != null && __instance.Selected != takes.Type) Select(__instance, takes.Type);

            if (Time.frameCount != seen + 1) burst = false;          // dead or away meanwhile
            seen = Time.frameCount;
            Mouse m = Mouse.current;
            if (off || !automatic.Value && !Spins(__instance.EquippedSlot) || m == null || !m.leftButton.isPressed || NetSession.IsMultiplayer) { burst = false; return; }
            if (m.leftButton.wasPressedThisFrame) 
            {
                burst = ___look.InputActive && ___look.LockFrame != Time.frameCount && !EaglePieces.Carrying;     // the click that returns to the game is no shot
                burstGun = __instance.EquippedSlot;
                return;
            }
            if (!burst) return;
            HoldTrigger(__instance, ___look, ___firePending, ref ___nextShotTime);
        }

        // a minigun fires only when its barrels turn, and they turn only while the trigger is held
        static bool Spins(int gun) { GunVisual v = Cards.Of(gun); return v != null && v.Gun.Info.fullAuto && v.Gun.Info.action == "spin"; }
        public static bool HoldsTrigger { get { return !off; } }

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
                int full = k.Crate ? 30 : 300, left = k.On ? Left(p, k) : full;
                if (left < full) p.AddToPouch(k.Type, full - left);
            }
        }

        // ---- the shop

        // for the shop's page about a gun
        public static bool Takes(GunInfo i) { return For(i.gunId) != null; }
        public static string PluralOf(GunInfo i) { AmmoKind k = For(i.gunId); return k != null ? k.Short : "Shells"; }
        public static Texture2D PictureOf(GunInfo i) { AmmoKind k = For(i.gunId); return k != null ? Picture(k) : null; }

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

        // Every shell board is the same. The shelves go on its open side, made of the board's own wood and signs. There is room for two columns: on some
        // maps a fence stands behind them. One or two kinds have a column each; three or four share, one on the upper shelf and one on the lower.
        public static void BuildShelves(Material gunMaterial)
        {
            if (MapRules.DoubleAndRedOnly || gunMaterial == null) return;
            try
            {
                List<Interactable> boards = new List<Interactable>();
                foreach (Interactable box in UnityEngine.Object.FindObjectsByType<Interactable>(FindObjectsSortMode.None))
                    if (box.Kind == Interactable.Use.BuyShells && OnShelf(box) == null) boards.Add(box);
                List<AmmoKind> sold = new List<AmmoKind>();
                foreach (AmmoKind k in kinds) if (k.On && !k.Crate && GunsFor(k).Count > 0) sold.Add(k);
                for (int column = 0; column < 2; column++)
                {
                    List<AmmoKind> here = sold.Count > 2 ? sold.FindAll(delegate(AmmoKind k) { return k.Column == column; }) : sold.GetRange(Mathf.Min(column, sold.Count), column < sold.Count ? 1 : 0);
                    if (here.Count == 0) continue;
                    int built = 0;
                    foreach (Interactable box in boards) if (box.transform.Find(here[0].Label) == null && Shelf(box, here, gunMaterial, First + column * Step)) built++;
                    if (built > 0) Plugin.Log.LogInfo(here[0].Label + (here.Count > 1 ? " and " + here[1].Label : "") + " on sale at " + built + " shell boards");
                }
            }
            catch (Exception e) { Plugin.Log.LogError("No rifle or pistol rounds in the shop: " + e); }
        }

        const float First = 1.735f, Wide = 0.68f, Step = 0.74f;      // on the shell board: +X the viewer's left, +Y up, +Z to the viewer

        static List<PackGun> GunsFor(AmmoKind k) { return GunCatalog.Packs.FindAll(delegate(PackGun g) { return g.Info.ammo == k.Tag; }); }

        static bool Shelf(Interactable box, List<AmmoKind> here, Material gunMaterial, float middle)
        {
            AmmoKind k = here[0];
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
            if (here.Count == 1) for (int i = 0; i < like.Length; i++) Sign(board, go.transform, like[i], string.Format(k.Signs[i], k.Price.Value), middle, 0f);
            else
                for (int i = 0; i < 2; i++)
                {
                    Sign(board, go.transform, like[0], string.Format(here[i].Signs[0], here[i].Price.Value), middle, -0.135f * i);
                    Sign(board, go.transform, like[1], (i == 0 ? "TOP: " : "BELOW: ") + here[i].Signs[1], middle, -0.135f * i);
                }

            Material[] rimMaterial = rim[0].GetComponent<Renderer>().sharedMaterials;
            if (here.Count == 1) Sale(go.transform, k, 0, 2, 0f, 2f, 0.65f, middle, gunMaterial, rimMaterial, rim[0].layer);
            else
            {
                Sale(go.transform, here[0], 0, 1, 1.47f, 2f, 0.42f, middle, gunMaterial, rimMaterial, rim[0].layer);
                Sale(go.transform, here[1], 1, 2, 0f, 1.47f, 0.42f, middle, gunMaterial, rimMaterial, rim[0].layer);
            }
            go.SetActive(true);
            return true;
        }

        // What one kind has on the shelves from "from" to before "to", and the space in which the player is offered it.
        static void Sale(Transform on, AmmoKind k, int from, int to, float low, float high, float deep, float middle, Material gunMaterial, Material[] rimMaterial, int rimLayer)
        {
            GameObject sale = new GameObject("Magazines");
            sale.transform.SetParent(on, false);
            sale.layer = on.gameObject.layer;
            BoxCollider reach = sale.AddComponent<BoxCollider>();
            reach.isTrigger = true;
            reach.center = new Vector3(middle, 0.5f * (low + high), 0.5f * deep - 0.165f);
            reach.size = new Vector3(Wide + 0.02f, high - low, deep);
            List<GameObject> rims = new List<GameObject>();
            List<PackGun> guns = GunsFor(k).FindAll(delegate(PackGun g) { return g.Slots.ContainsKey("Magazine") && g.Usual("Magazine").Count > 0; });
            for (int row = from; row < to; row++)
            {
                // alone on one shelf: the first of both rows
                string[] names = to - from == 2 ? k.Shelf[row] : new string[] { k.Shelf[0][0], k.Shelf[1][Mathf.Min(1, k.Shelf[1].Length - 1)], k.Shelf[0][Mathf.Min(1, k.Shelf[0].Length - 1)] };
                float y = row == 0 ? 1.52f : 1.14f;
                if (k.Type == (ShellType)Bolt) { rims.Add(Bolts(sale.transform, gunMaterial, rimMaterial, new Vector3(middle, y, 0.15f), rimLayer)); continue; }
                int n = names.Length;
                for (int i = 0; i < n; i++)
                {
                    Vector3 at = new Vector3(middle + (0.5f * (n - 1) - i) * (Wide - 0.06f) / n, y, 0.15f);
                    PackGun g = guns.Find(delegate(PackGun x) { return x.Info.id == names[i]; });
                    if (g == null && guns.Count > 0) g = guns[Mathf.Min(row, guns.Count - 1)];
                    rims.Add(g != null ? Magazine(sale.transform, g, gunMaterial, rimMaterial, at, i % 2 == 0 ? 7f : -5f, rimLayer, k.Scale, Mathf.Min(0.27f, (k.Type == (ShellType)Heavy ? 0.85f : 1.1f) * (Wide - 0.06f) / n)) : Loose(sale.transform, k, rimMaterial, at, rimLayer));
                }
            }
            rims.RemoveAll(delegate(GameObject r) { return r == null; });
            Interactable shelf = sale.AddComponent<Interactable>();
            sale.AddComponent<AmmoShelf>().Kind = Array.IndexOf(kinds, k);
            use.SetValue(shelf, Interactable.Use.BuyShells);
            title.SetValue(shelf, k.Title);
            about.SetValue(shelf, k.About);
            outline.SetValue(shelf, rims.ToArray());
        }

        static GameObject Stand(Transform on, string name, Vector3 at, Quaternion turn, float scale, int rimLayer, out GameObject rim)
        {
            GameObject go = new GameObject(name);
            go.layer = on.gameObject.layer;
            go.transform.SetParent(on, false);
            go.transform.localPosition = at;
            go.transform.localRotation = turn;
            go.transform.localScale = Vector3.one * scale;
            rim = new GameObject("Hover Outline");
            rim.layer = rimLayer;
            rim.transform.SetParent(go.transform, false);
            rim.SetActive(false);
            return go;
        }

        // Crossbow bolts lie on the shelf, a handful side by side. From the model of the bolt, else from the crossbow's own, else plain sticks.
        static GameObject Bolts(Transform on, Material gunMaterial, Material[] rimMaterial, Vector3 at, int rimLayer)
        {
            GunModel m = PropModel.Load("bolt");
            List<GunPart> parts = m != null ? m.Parts : new List<GunPart>();
            if (parts.Count == 0)
                foreach (PackGun g in GunCatalog.Packs)
                    if (g.Info.action == "crossbow" && parts.Count == 0) parts = g.PartsOf("Arrow", out m);
            Bounds all = new Bounds(Vector3.zero, new Vector3(0.012f, 0.012f, 0.40f));
            for (int i = 0; i < parts.Count; i++)
            {
                Bounds b = new Bounds();
                b.SetMinMax(parts[i].Low, parts[i].High);
                if (i == 0) all = b; else all.Encapsulate(b);
            }
            const int handful = 5;
            float scale = Mathf.Min(1.3f, (Wide - 0.12f) / Mathf.Max(0.05f, all.size.z)), step = Mathf.Min(0.045f, 0.20f / handful) / scale;
            GameObject rim, go = Stand(on, "Bolts", at, Quaternion.Euler(0f, 90f, 0f), scale, rimLayer, out rim);
            Mesh[] edges = new Mesh[parts.Count];
            for (int i = 0; i < edges.Length; i++) edges[i] = Rim("bolt/" + parts[i].Name, parts[i]);
            for (int n = 0; n < handful; n++)
            {
                Vector3 by = new Vector3((n - 0.5f * (handful - 1)) * step - all.center.x, -all.min.y, -all.center.z + (n % 2 == 0 ? 0.006f : -0.006f));
                for (int i = 0; i < parts.Count; i++)
                {
                    Material[] own = new Material[parts[i].MaterialIds.Length];
                    for (int j = 0; j < own.Length; j++) own[j] = m.MaterialFor(parts[i].MaterialIds[j], gunMaterial);
                    Show(go.transform, parts[i].Mesh, own, parts[i].Pivot + by);
                    Show(rim.transform, edges[i] != null ? edges[i] : parts[i].Mesh, rimMaterial, parts[i].Pivot + by).shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                if (parts.Count > 0) continue;
                Mesh stick = Shapes.Rod(0.004f, 0.40f);
                Show(go.transform, stick, new Material[] { Rounds.Paint("rod", new Color(0.16f, 0.09f, 0.05f, 1f), 0f, 0.4f) }, by);
                Show(rim.transform, stick, rimMaterial, by).shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            return rim;
        }

        // no gun of this kind has a magazine: a few cartridges, standing
        static GameObject Loose(Transform on, AmmoKind k, Material[] rimMaterial, Vector3 at, int rimLayer)
        {
            PackGun g = GunsFor(k).Find(delegate(PackGun x) { return x.Info.cartridge != null && x.Info.cartridge.Length == 6; });
            if (g == null || Rounds.BrassMaterial == null) return null;
            float length = g.Info.cartridge[5] * 0.001f, scale = Mathf.Min(4f, 0.26f / length);
            GameObject rim, go = Stand(on, "Cartridges", at, Quaternion.identity, scale, rimLayer, out rim);
            for (int i = 0; i < 3; i++)
            {
                Transform t = Shapes.Cartridge(g.Info.cartridge, go.transform, go.layer);
                t.localRotation = Quaternion.Euler(-90f, 0f, 0f);
                t.localPosition = new Vector3((i - 1) * g.Info.cartridge[0] * 0.0024f, 0.5f * length, 0f);
                MeshRenderer edge = Show(rim.transform, t.GetComponent<MeshFilter>().sharedMesh, new Material[] { rimMaterial[0], rimMaterial[0] }, t.localPosition);
                edge.transform.localRotation = t.localRotation;
                edge.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            return rim;
        }

        // not the plank's own mesh: some maps have baked it into one mesh with the whole camp
        static Mesh cube;
        public static Mesh Cube()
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

        static void Sign(Transform board, Transform on, string like, string text, float middle, float up)
        {
            Transform from = board.Find(like);
            if (from == null) return;
            GameObject go = UnityEngine.Object.Instantiate(from.gameObject, on, false);
            foreach (MonoBehaviour b in go.GetComponents<MonoBehaviour>()) UnityEngine.Object.DestroyImmediate(b);
            go.name = text;
            Vector3 at = from.localPosition;
            go.transform.localPosition = new Vector3(middle, at.y + up, Mathf.Max(at.z, up != 0f ? 0.09f : 0f));
            TextMesh t = go.GetComponent<TextMesh>();
            if (t != null) t.text = text;
        }

        // One magazine standing on a shelf, seen from its side, larger than life like the boxes beside it. Returns its white rim.
        static GameObject Magazine(Transform on, PackGun gun, Material gunMaterial, Material[] rimMaterial, Vector3 at, float turn, int rimLayer, float scale, float room)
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
            // no taller than the space under the next shelf, and no wider than its place beside two others
            scale = Mathf.Min(scale, Mathf.Min(0.34f / Mathf.Max(0.01f, all.size.y), room / Mathf.Max(0.01f, all.size.z)));
            GameObject rim, go = Stand(on, "Magazine", at, Quaternion.Euler(0f, 90f + turn, 0f), scale, rimLayer, out rim);
            foreach (PackGun.Piece p in pieces)
            {
                Mesh edge = Rim(p.Key, p.Part);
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
        static Mesh Rim(string key, GunPart p)
        {
            Mesh m;
            if (rims.TryGetValue(key, out m) && m != null) return m;
            m = p.Smooth();                      // null once the model is on the graphics card
            if (m != null) rims[key] = m;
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
            // more than a hundred are too thin to see: then each piece is ten rounds and empties from the right
            int each = __state > 100 ? 10 : 1, n = (__state + each - 1) / each;
            float all = 460f * u, x = (Screen.width - all) * 0.5f + 7f * u, gap = n > 40 ? 2f * u : 4f * u, wide = (all - 14f * u - gap * (n - 1)) / n;
            for (int i = 0; i < n; i++)
            {
                Rect r = new Rect(x + i * (wide + gap), 117f * u, wide, 24f * u);
                float full = Mathf.Clamp01((inside.Count - i * each) / (float)each), round = Mathf.Min(3f * u, wide * 0.4f);
                if (full < 1f) GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, new Color(1f, 1f, 1f, 0.12f), 0f, round);
                if (full <= 0f) continue;
                r.width *= full;
                GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, Interactable.ShellColour(inside[i * each]), 0f, Mathf.Min(round, r.width * 0.5f));
            }
        }

        public static bool BeforeChangeHint(HuntHud __instance) { return InHand(__instance) == null; }     // there is one kind only

        static string loading;
        public static void BeforePrompt(HuntHud __instance)
        {
            asking = InHand(__instance);
            if (asking == null) return;
            GunVisual v = Cards.Of(((SemiAutoShotgun)hudGun.GetValue(__instance)).EquippedSlot);
            GunInfo i = v != null ? v.Gun.Info : null;
            loading = i != null && i.magazine ? i.noCharging ? "Change ammo box" : "Change magazine" : asking.Type == (ShellType)Bolt ? "Load a bolt" : asking.Type == (ShellType)Rocket ? "Load a rocket" : asking.Type == (ShellType)Grenade40 ? "Load a grenade" : "Load rounds";
        }
        public static void AfterPrompt() { asking = null; }

        public static bool BeforeText(string english, ref string __result)
        {
            if (asking == null) return true;
            if (english == "Out of shells - buy a box at any shop") { __result = asking.Dry; return false; }
            if (english == "Load shells") { __result = loading; return false; }
            return true;
        }
    }
}
