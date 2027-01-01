using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx;
using UnityEngine;

namespace HuntGuns
{
    // props/gnome/prop.json
    [Serializable]
    public class GnomeSettings
    {
        public int count = 7;
        public float height = 0.62f;            // a little larger than life, like the rest of this world
        public float seen = 110f;               // drawn up to this far away
    }

    // Garden gnomes in quiet corners. Each pays once in a hunt, finding them all pays a bonus.
    public class PropsGnomes
    {
        PropsScene scene;
        GameObject[] gnomes;
        long hunt;
        int found;                              // one bit for each
        float height;
        public int Count;

        public static PropsGnomes Build(PropsScene on)
        {
            GnomeSettings s = Props.Settings<GnomeSettings>("gnome");
            GunModel m = PropModel.Load("gnome");
            if (m == null || m.Parts.Count == 0) return null;
            Bounds size = Props.Size(m, null);
            float scale = s.height / Mathf.Max(0.01f, size.size.y);
            List<PropsGround.Spot> spots = on.Ground.Gnomes(Mathf.Clamp(s.count, 1, 30), on.TowerSpot);
            if (spots.Count == 0) return null;
            PropsGnomes g = new PropsGnomes();
            g.scene = on;
            g.height = s.height;
            g.Count = spots.Count;
            g.gnomes = new GameObject[spots.Count];
            g.hunt = GameSession.Loaded != null ? GameSession.Loaded.created : 0;
            g.found = GnomeBook.Read(g.hunt, on.Map);
            List<string> where = new List<string>();
            for (int i = 0; i < spots.Count; i++)
            {
                where.Add(spots[i].At.ToString("0.0"));
                if ((g.found & (1 << i)) != 0) continue;
                GameObject go = PropModel.Make("gnome", on.transform, 0);
                if (go == null) return null;
                go.name = "Gnome " + (i + 1);
                go.transform.position = spots[i].At - Vector3.up * (size.min.y * scale + 0.02f);
                go.transform.rotation = Quaternion.Euler(0f, spots[i].Yaw, 0f);
                go.transform.localScale = Vector3.one * scale;
                Props.Shadows(go, true);
                CapsuleCollider c = go.AddComponent<CapsuleCollider>();
                // a little generous: a gnome is small and pellets are few
                c.center = size.center;
                c.height = size.size.y + 0.06f / scale;
                c.radius = Mathf.Max(0.14f / scale, Mathf.Min(size.extents.x, size.extents.z) + 0.03f / scale);
                Props.Cull(go, s.height, s.seen);
                int mine = i;
                on.Target(c, delegate(Vector3 at) { g.Hit(mine, at); }, 0.12f);
                g.gnomes[i] = go;
            }
            Plugin.Log.LogInfo("Gnomes at " + string.Join(" ", where.ToArray()) + ", found already: " + g.Found());
            return g;
        }

        int Found() { int n = 0; for (int i = 0; i < Count; i++) if ((found & (1 << i)) != 0) n++; return n; }

        void Hit(int i, Vector3 at)
        {
            GameObject go = gnomes[i];
            if (go == null || (found & (1 << i)) != 0) return;
            found |= 1 << i;
            gnomes[i] = null;
            Vector3 middle = go.transform.position + Vector3.up * (height * 0.5f);
            // out of sight at once; the collider too, so that the rest of the shot flies on
            go.SetActive(false);
            UnityEngine.Object.Destroy(go);
            if (HuntEffects.Instance != null)
            {
                HuntEffects.Instance.EmitPartyBurst(middle, Vector3.up * 2f, 0.8f);
                for (int k = 0; k < 6; k++) HuntEffects.Instance.EmitImpact(middle + UnityEngine.Random.insideUnitSphere * 0.2f, Vector3.up, false);
            }
            if (HuntAudio.Instance != null) HuntAudio.Instance.PlayAt(PropsSounds.Pot, middle, 1f, UnityEngine.Random.Range(0.95f, 1.1f), 9f);
            HuntHud.ShowHit(true);
            int n = Found();
            GnomeBook.Write(hunt, scene.Map, found);
            Props.Pay(Props.GnomeCash.Value, middle, "GARDEN GNOME", n + " of " + Count + " found");
            if (n < Count) return;
            Props.Pay(Props.GnomeBonus.Value, middle, "ALL GNOMES FOUND", "The garden is quiet now");
            if (HuntAudio.Instance != null) HuntAudio.Instance.GoldenDown();
            if (HuntEffects.Instance != null) HuntEffects.Instance.EmitPartyBurst(middle + Vector3.up, Vector3.up * 3f, 2f);
        }
    }

    // Which gnomes were found in which hunt. A small file of the mod's own: the game's saves stay as they are.
    static class GnomeBook
    {
        const int Kept = 200;                   // hunts
        static string Path1 { get { return Path.Combine(Paths.ConfigPath, "local.birdshunting.rifles.gnomes.txt"); } }
        static string Key(long hunt, string map) { return hunt.ToString(CultureInfo.InvariantCulture) + " " + map + " "; }

        public static int Read(long hunt, string map)
        {
            try
            {
                if (!File.Exists(Path1)) return 0;
                string key = Key(hunt, map);
                int bits = 0;
                foreach (string line in File.ReadAllLines(Path1))
                    if (line.StartsWith(key, StringComparison.Ordinal) && int.TryParse(line.Substring(key.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out bits)) return bits;
            }
            catch (Exception e) { Plugin.Once("list of found gnomes", e); }
            return 0;
        }

        public static void Write(long hunt, string map, int bits)
        {
            try
            {
                string key = Key(hunt, map);
                List<string> lines = new List<string>();
                if (File.Exists(Path1)) foreach (string line in File.ReadAllLines(Path1)) if (line.Length > 0 && !line.StartsWith(key, StringComparison.Ordinal)) lines.Add(line);
                lines.Add(key + bits.ToString(CultureInfo.InvariantCulture));
                if (lines.Count > Kept) lines.RemoveRange(0, lines.Count - Kept);
                string fresh = Path1 + ".new";
                File.WriteAllLines(fresh, lines.ToArray());
                if (File.Exists(Path1)) File.Delete(Path1);
                File.Move(fresh, Path1);
            }
            catch (Exception e) { Plugin.Once("list of found gnomes", e); }
        }
    }
}
