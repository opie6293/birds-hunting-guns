using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using UnityEngine;

namespace HuntGuns
{
    // What the customize menu sees.
    public class PartOption { public string Id; public string Name; }
    public class PartSlot { public string Name; public List<PartOption> Options = new List<PartOption>(); public int Chosen; }

    public class CustomGun
    {
        public string Id, Name;
        public int Kind;                         // the gun's card in the shop
        public List<PartSlot> Slots = new List<PartSlot>();
    }

    public static class GunCatalog
    {
        public static readonly List<CustomGun> All = new List<CustomGun>();
        internal static readonly List<PackGun> Packs = new List<PackGun>();
        static readonly Dictionary<string, ConfigEntry<string>> saved = new Dictionary<string, ConfigEntry<string>>();
        public static event Action<CustomGun> Changed;

        // Every folder next to the plugin with a gun.json in it is a gun.
        public static void Load(string root, ConfigFile config)
        {
            foreach (string folder in Directory.GetDirectories(root))
            {
                if (!File.Exists(Path.Combine(folder, "gun.json"))) continue;
                try
                {
                    PackGun g = PackGun.Load(folder);
                    foreach (PackGun other in Packs) if (other.Info.gunId == g.Info.gunId) throw new InvalidDataException("same gunId as " + other.Info.name);
                    CustomGun c = new CustomGun();
                    c.Id = g.Info.id; c.Name = g.Info.name; c.Kind = g.Info.gunId;
                    foreach (string slot in g.SlotNames)
                    {
                        PartSlot s = new PartSlot();
                        s.Name = slot;
                        List<string> ids = new List<string>();
                        foreach (PartData o in g.Slots[slot]) { PartOption p = new PartOption(); p.Id = o.id; p.Name = o.name; s.Options.Add(p); ids.Add(o.id); }
                        ConfigEntry<string> e = config.Bind("Parts of the " + g.Info.name, slot, g.DefaultOf(slot), "Set by the customize menu in the gun shop. One of: " + string.Join(", ", ids.ToArray()));
                        saved[g.Info.id + "/" + slot] = e;
                        s.Chosen = Mathf.Max(0, ids.IndexOf(e.Value) >= 0 ? ids.IndexOf(e.Value) : ids.IndexOf(g.DefaultOf(slot)));
                        g.Chosen[slot] = s.Options[s.Chosen].Id;
                        c.Slots.Add(s);
                    }
                    Packs.Add(g);
                    All.Add(c);
                }
                catch (Exception e) { Plugin.Log.LogError(Path.GetFileName(folder) + " left out: " + e.Message); }
            }
        }

        public static CustomGun ForKind(int kind)
        {
            foreach (CustomGun g in All) if (g.Kind == kind) return g;
            return null;
        }

        // Shows the part on the gun at once (hands and shop page) and remembers it.
        public static void Choose(CustomGun gun, PartSlot slot, int option)
        {
            slot.Chosen = option;
            string id = slot.Options[option].Id;
            foreach (PackGun p in Packs) if (p.Info.id == gun.Id) p.Chosen[slot.Name] = id;
            ConfigEntry<string> e;
            if (saved.TryGetValue(gun.Id + "/" + slot.Name, out e)) e.Value = id;
            GunVisual v = Cards.Of(gun.Kind);
            if (v != null)
            {
                SemiAutoShotgun holder = v.Rig.GetComponentInParent<SemiAutoShotgun>(true);
                if (holder == null) holder = UnityEngine.Object.FindFirstObjectByType<SemiAutoShotgun>();
                bool held = holder != null && holder.EquippedSlot == gun.Kind;
                if (held) holder.Interrupt();
                v.Stats();
                Spare(v.Rig, gun.Kind);
                v.Dress();
                if (held) holder.Refresh();      // the game measures sights and hands again
                Cards.Redraw(v);
            }
            if (Changed != null) Changed(gun);
        }

        // What does not fit into a smaller magazine goes back to the pouch.
        static void Spare(GunRig rig, int kind)
        {
            HunterProfile p = HuntEconomy.Instance != null ? HuntEconomy.Instance.Player : null;
            if (p == null || !p.Owns(kind)) return;
            List<ShellType> inside = (List<ShellType>)p.ShellsIn(kind);
            while (inside.Count > Mathf.Max(1, rig.capacity)) { p.AddToPouch(inside[inside.Count - 1], 1); inside.RemoveAt(inside.Count - 1); }
        }
    }
}
