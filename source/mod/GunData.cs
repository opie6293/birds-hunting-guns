using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace HuntGuns
{
    // options.json: which parts a gun has and what the player can swap. Written by the converters, read by Json.
    [Serializable]
    public class PartsFile
    {
        public string gun, file, credit;
        public string[] always;
        public PartData[] options, variants;
    }

    [Serializable]
    public class PartData
    {
        public string slot, id, name, file, whenSlot, whenId, movesWith, moveWith; // movesWith "Bolt": goes back and forth with the bolt or slide
        public string[] parts, hides;
        public bool isDefault;
        public float[] muzzle, muzzleMount, rearSight, frontSight, reticle, reticleSize, foreEndGrip, foregripShift, rightHand, rightHandTurn, leftHandOff, leftHandForward, leftHandPalm;
        public float[] rightIndex, rightIndexPulled, rightFingers, rightThumb, leftIndex, leftFingers, leftThumb;    // see Hands
        public float length, eyeRelief;
        public float zoom, squash;               // "Sight": a scope. zoom: share of the normal view that is left when aiming; squash: how short the tube is drawn then
        public bool cross;                       // cross hairs in place of the red dot
        public int capacity;
        public float[] hipShift;                 // "Sight": carries the gun lower or further out, so that a big scope does not hide the view
        public float[] magazineHand, magazineHandForward, magazineHandPalm;    // "Magazine": where the left hand takes this one
        public SwapData[] swaps;                 // "Finish": other pictures for parts that are on the gun anyway
        [NonSerialized] public string path;      // full path of the .gun file
    }

    // Pictures (names without _color, _mask, _normal, in the option's own folder) that take the place of a material's; what is left out stays.
    [Serializable]
    public class SwapData
    {
        public string material, color, mask, normal;      // material "*": all of them
        public float[] tint;                     // red, green, blue: what the colours are multiplied by; needs no picture
    }

    // gun.json "work": the handle, cylinder, string or ramrod that "action" names. Rig space, metres, degrees, seconds.
    // Hands as for the magazine: where the wrist is, where the fingers point, where the palm faces.
    [Serializable]
    public class ActionInfo
    {
        public float[] pivot;                    // what the lever, the bolt, the crane or the barrels turn about
        public float turn;                       // lever: down and forward (negative); bolt handle: up; crane: out to the left
        public float share = 0.35f;              // bolt: how much of the stroke is turning, the rest is going back (actionTravel)
        public float reach = 0.1f, open = 0.2f, dwell = 0.03f, close = 0.2f, back = 0.1f;      // hand to the handle, out, rest, home, hand back
        public float[] hand, handForward, handPalm;        // right hand on the handle while it is closed, or on the string
        public float follow = 0.5f;              // how far the wrist turns along with the handle
        public float[] lean, leanTurn;           // how the gun moves and tips while the handle is worked, so that it can be seen; a third of it when aiming
        public float[] hammer;                   // cocked, down: degrees about X from how the part was exported
        public float[] load, loadForward, loadPalm;        // left hand where the round goes in
        public float[] second, secondForward, secondPalm;  // left hand on the ejector, the string or the ramrod
        public float[] round, push;              // middle of the round (clip, speedloader, charge) there, and the way it goes in
        public int clip;                         // this many go in together when the gun is empty
        public int chambers = 6;
        public float[] ring;                     // revolver: radius of the circle of chambers, z of the cylinder's rear face
        public float spinUp = 0.7f, spinDown = 1.8f, spinSpeed = 1200f;    // barrels: seconds, degrees a second
        public float[] stringRest, stringDrawn, stringLeft, stringRight;   // crossbow: middle of the string before and after, tips of the limbs
        public float stringWidth = 0.003f;
        public float[] limb;                     // drawn, released: degrees about Y from how the left limb was exported; the right one mirrors it
        public float rodLength = 0.33f;
        public int strokes = 3;
    }

    // gun.json: how one gun sits in the hands and plays. Positions in rig space (+X right, +Y up, +Z muzzle, bore at y 0.004, trigger at z 0), metres.
    [Serializable]
    public class GunInfo
    {
        public string id, name, about, sounds;       // sounds: "rifle", "pistol" or "shotgun"; without it decided by the cartridge
        public string ammo;                      // "rifle", "pistol": takes these rounds instead of shells
        public bool fullAuto;                    // keeps firing while the trigger is held
        public int gunId = -1;                   // 8 or more: kind + 8 * copy, where kind is the game's gun it is built on
        public string[] folders;                 // sister folders with more parts
        public int price = -1, capacity = -1, choke = -1;
        public float cycleTime = -1f, velocityScale = -1f, spreadScale = -1f, powerScale = -1f, kick = 1f;
        public float[] muzzle, muzzleMount, rearSight, frontSight, reticle, ejectionPort, loadingPort, portMouth, actionTravel, bead, beadSize;
        public float[] rightHand, rightHandTurn, foreEndGrip, leftHandOff, leftHandForward, leftHandPalm, boltRelease, boltReleaseForward, boltReleasePalm;
        public float[] rightIndex, rightIndexPulled, rightFingers, rightThumb, leftIndex, leftFingers, leftThumb;    // how the fingers close, see Hands
        public float[] hip, hipTurn, reload, reloadTurn, sprint, sprintTurn, low, lowTurn;
        public float shotPitch, shotTail;        // gunshot: speed of the game's sound (0 = as it is) and length of its tail
        public float eyeRelief = -1f, triggerPull = -100f, triggerSlide;
        // whole-magazine reload; without "magazine" the game loads shell by shell
        public bool magazine, boltStaysOpen;
        public float[] hinge, magazineOut, magazineHand, magazineHandForward, magazineHandPalm, chargeHand, chargeHandForward, chargeHandPalm;
        public float tipDegrees;
        // brass: rim radius, where the shoulder starts, where the neck starts, neck radius, case length, length with bullet (mm). None = shotgun hulls.
        public float[] cartridge;
        public float[] brassThrow;               // which way it flies: right, up, forward, m/s
        public int brassEvery;                   // throws only every so many cases (a minigun would bury the ground)
        // what the game's three actions cannot do, see Actions: "lever", "bolt", "revolver", "spin", "crossbow" or "muzzle"; without it the gun works like its base gun
        public string action;
        public ActionInfo work;
        // guns that break open like the game's double barrels: barrels (parts Barrel*, Barrels*, Forend*) drop about the hinge, parts Lever* are the top lever
        public float[] breakHinge;
        public float breakDegrees, leverTurn;    // 0 = as on the base gun
        public float[][] chambers;               // where the cartridges sit while it is shut
        public float shellScale;                 // size of the shells in the hand and in the chambers, 0 = as on the base gun
        public float pelletScale = 1f;           // more or fewer pellets than the shell has
        public float kickBack;                   // how far the gun itself jumps, 0 = as far as "kick" says
        public float weight = 1f;                // walking and running speed with the gun in the hands
        public int smoke;                        // extra puffs at the muzzle: black powder
        public bool silent;                      // no bang, no flash, no smoke, and birds take no notice
        public CarriedInfo carried;              // in the hands of another hunter, see Carried
        // whole-magazine reload, continued
        public float magazineTime = 1f;          // how much longer than a rifle's it takes
        public bool noCharging;                  // nothing to pull or release afterwards
    }

    // One gun with everything that can be put on it.
    public class PackGun
    {
        public struct Piece { public GunModel Model; public GunPart Part; public Vector3 Shift; public string Key, Slot; public bool WithBolt; }

        public GunInfo Info;
        public string Folder;
        public Texture2D Icon;
        public readonly List<string> SlotNames = new List<string>();
        public readonly Dictionary<string, List<PartData>> Slots = new Dictionary<string, List<PartData>>();
        public Dictionary<string, string> Chosen { get; private set; }                            // slot -> option id
        readonly List<string[]> always = new List<string[]>();                                    // path, part
        readonly List<PartData> variants = new List<PartData>();
        readonly Dictionary<string, GunModel> models = new Dictionary<string, GunModel>();        // by full path
        static readonly string[] order = { "Finish", "Slide", "Sight", "Stock", "Grip", "Handle", "Handguard", "Foregrip", "Light", "Magazine", "Shells", "Barrel", "Muzzle" };

        public int Kind { get { return Info.gunId % 8; } }

        public static PackGun Load(string folder)
        {
            PackGun g = new PackGun();
            g.Chosen = new Dictionary<string, string>();
            g.Folder = folder;
            g.Info = Json.Read<GunInfo>(Path.Combine(folder, "gun.json"));
            if (g.Info == null || string.IsNullOrEmpty(g.Info.id)) throw new InvalidDataException("gun.json has no id");
            if (g.Info.gunId < 8 || g.Info.gunId > 31 || g.Info.gunId % 8 > 5) throw new InvalidDataException("gunId must be a copy of one of the game's six guns");
            g.Add(folder);
            if (g.Info.folders != null) foreach (string more in g.Info.folders)
            {
                string f = Path.Combine(Path.GetDirectoryName(folder), more);
                try { if (File.Exists(Path.Combine(f, "options.json"))) g.Add(f); }
                catch (Exception e) { Plugin.Log.LogError("Extra parts in " + more + " left out: " + e.Message); }
            }
            foreach (string slot in order) if (g.Slots.ContainsKey(slot)) g.SlotNames.Add(slot);
            foreach (string slot in g.Slots.Keys) if (!g.SlotNames.Contains(slot)) g.SlotNames.Add(slot);
            foreach (string slot in g.SlotNames) g.Chosen[slot] = g.DefaultOf(slot);
            g.Icon = GunModel.Icon(Path.Combine(folder, "icon.png"));
            return g;
        }

        // The same gun with other parts on it, as somebody else has it. Parts we do not know stay as they come from the shop.
        public PackGun With(Dictionary<string, string> chosen)
        {
            PackGun g = (PackGun)MemberwiseClone();
            g.Chosen = new Dictionary<string, string>();
            foreach (string slot in SlotNames)
            {
                string id;
                if (!chosen.TryGetValue(slot, out id) || !Slots[slot].Exists(delegate(PartData p) { return p.id == id; })) id = DefaultOf(slot);
                g.Chosen[slot] = id;
            }
            return g;
        }

        public string DefaultOf(string slot)
        {
            PartData d = Slots[slot].Find(delegate(PartData p) { return p.isDefault; });
            return (d ?? Slots[slot][0]).id;
        }

        // A folder's parts come in whole or not at all.
        void Add(string folder)
        {
            PartsFile f = Json.Read<PartsFile>(Path.Combine(folder, "options.json"));
            List<string[]> fixedParts = new List<string[]>();
            if (f.always != null) foreach (string part in f.always) { string p = FullPath(folder, f.file); Need(p, part); fixedParts.Add(new string[] { p, part }); }
            foreach (PartData[] list in new PartData[][] { f.options, f.variants })
            {
                if (list == null) continue;
                foreach (PartData o in list)
                {
                    o.path = FullPath(folder, string.IsNullOrEmpty(o.file) ? f.file : o.file);
                    if (o.parts == null) o.parts = new string[0];
                    foreach (string part in o.parts) Need(o.path, part);
                }
            }
            always.AddRange(fixedParts);
            if (f.variants != null) variants.AddRange(f.variants);
            if (f.options == null) return;
            foreach (PartData o in f.options)
            {
                List<PartData> list;
                if (!Slots.TryGetValue(o.slot, out list)) Slots[o.slot] = list = new List<PartData>();
                string id = o.id;
                if (!list.Exists(delegate(PartData p) { return p.id == id; })) list.Add(o);
            }
        }

        void Need(string path, string part)
        {
            if (Model(path).Find(part) == null) throw new InvalidDataException("no part " + part + " in " + Path.GetFileName(path));
        }

        static string FullPath(string folder, string file)
        {
            string here = Path.Combine(folder, file);
            if (File.Exists(here)) return here;
            // parts of a sister folder: "akmn.gun" lives in ../akmn
            return Path.Combine(Path.Combine(Path.GetDirectoryName(folder), Path.GetFileNameWithoutExtension(file)), file);
        }

        GunModel Model(string path)
        {
            GunModel m;
            if (!models.TryGetValue(path, out m)) models[path] = m = GunModel.Load(Path.GetDirectoryName(path), Path.GetFileName(path), Info.id);
            return m;
        }

        // every part with this role in the files the gun uses
        public List<GunPart> PartsOf(string role, out GunModel from)
        {
            from = null;
            foreach (GunModel m in models.Values)
            {
                List<GunPart> found = m.Parts.FindAll(delegate(GunPart p) { return Role(p.Name, role); });
                if (found.Count > 0) { from = m; return found; }
            }
            return new List<GunPart>();
        }

        // The option in a slot now, or the version of it that goes with another chosen part.
        public PartData Part(string slot)
        {
            string id;
            if (!Slots.ContainsKey(slot) || !Chosen.TryGetValue(slot, out id)) return null;
            foreach (PartData v in variants)
            {
                string other;
                if (v.slot == slot && v.id == id && v.whenSlot != null && Chosen.TryGetValue(v.whenSlot, out other) && other == v.whenId) return v;
            }
            return Slots[slot].Find(delegate(PartData p) { return p.id == id; });
        }

        SwapData SwapOf(string material)
        {
            PartData f = Part("Finish");
            return f == null || f.swaps == null ? null : Array.Find(f.swaps, delegate(SwapData s) { return s.material == material || s.material == "*"; });
        }

        readonly Dictionary<string, Material> tinted = new Dictionary<string, Material>();
        Material Tinted(Material plain, float[] c)
        {
            string key = plain.GetInstanceID() + "/" + c[0] + "/" + c[1] + "/" + c[2];
            Material m;
            if (tinted.TryGetValue(key, out m) && m != null) return m;
            m = new Material(plain);
            m.SetColor("_BaseColor", new Color(c[0], c[1], c[2], 1f));
            m.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return tinted[key] = m;
        }

        // What a piece wears with the finish chosen now.
        public Material[] MaterialsOf(Piece p, Material original)
        {
            Material[] own = new Material[p.Part.MaterialIds.Length];
            for (int i = 0; i < own.Length; i++)
            {
                int id = p.Part.MaterialIds[i];
                SwapData s = SwapOf(p.Model.MaterialName(id));
                own[i] = s == null || s.color == null && s.mask == null && s.normal == null ? p.Model.MaterialFor(id, original) : p.Model.Swapped(id, original, s, Model(Part("Finish").path));
                if (s != null && Has(s.tint)) own[i] = Tinted(own[i], s.tint);
            }
            return own;
        }

        // The pictures this gun needs and that are not there yet.
        public List<GunModel.Want> Wanted()
        {
            List<GunModel.Want> all = new List<GunModel.Want>();
            foreach (Piece p in Shown())
                foreach (int id in p.Part.MaterialIds)
                {
                    SwapData s = SwapOf(p.Model.MaterialName(id));
                    p.Model.Need(id, s, s == null || s.color == null && s.mask == null && s.normal == null ? null : Model(Part("Finish").path), all);
                }
            return all;
        }

        // How far the muzzle has moved from where the parts were made for, because of a longer or shorter barrel.
        public Vector3 BarrelShift
        {
            get
            {
                PartData now = Part("Barrel");
                if (now == null || !Has(now.muzzleMount)) return Vector3.zero;
                string first = DefaultOf("Barrel");
                PartData usual = Slots["Barrel"].Find(delegate(PartData p) { return p.id == first; });
                Vector3 mount = Has(Info.muzzleMount) ? V(Info.muzzleMount) : V(usual.muzzleMount, V(now.muzzleMount));
                return V(now.muzzleMount) - mount;
            }
        }

        public List<Piece> Shown()
        {
            List<Piece> shown = new List<Piece>();
            List<string> hidden = new List<string>();
            foreach (string[] a in always) shown.Add(Make(a[0], a[1], "", Vector3.zero));
            PartData hand = Part("Handguard");
            foreach (string slot in SlotNames)
            {
                PartData o = Part(slot);
                if (o == null) continue;
                Vector3 shift = Vector3.zero;
                if (slot == "Muzzle") shift = BarrelShift;
                if (slot == "Foregrip" && hand != null && Has(hand.foregripShift) && hand.path != o.path) shift = V(hand.foregripShift);
                foreach (string part in o.parts)
                {
                    Piece p = Make(o.path, part, slot, shift);
                    p.WithBolt = o.movesWith == "Bolt" || o.moveWith == "Bolt";
                    shown.Add(p);
                }
                if (o.hides != null) hidden.AddRange(o.hides);
            }
            shown.RemoveAll(delegate(Piece p) { return hidden.Contains(p.Part.Name); });
            return shown;
        }

        // The parts of a slot as the gun comes from the shop.
        public List<Piece> Usual(string slot)
        {
            List<Piece> pieces = new List<Piece>();
            string id = DefaultOf(slot);
            PartData o = Slots[slot].Find(delegate(PartData p) { return p.id == id; });
            foreach (string part in o.parts) pieces.Add(Make(o.path, part, slot, Vector3.zero));
            return pieces;
        }

        Piece Make(string path, string part, string slot, Vector3 shift)
        {
            Piece p = new Piece();
            p.Model = Model(path); p.Part = p.Model.Find(part); p.Shift = shift; p.Key = path + "|" + part; p.Slot = slot;
            return p;
        }

        // "Bolt", "Bolt_gold", but not "BoltCover"
        public static bool Role(string name, string role) { return name == role || name.StartsWith(role + "_", StringComparison.Ordinal); }

        public static bool Has(float[] a) { return a != null && a.Length == 3; }
        public static Vector3 V(float[] a) { return new Vector3(a[0], a[1], a[2]); }
        public static Vector3 V(float[] a, Vector3 otherwise) { return Has(a) ? V(a) : otherwise; }
    }
}
