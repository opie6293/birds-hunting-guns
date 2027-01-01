using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace HuntGuns
{
    // Hunts with friends. In this game the shooter's own PC decides what a shot hits and tells the others, so the new guns keep their numbers
    // and their ammunition there, whoever hosts. What the game has no words for, a rocket or a grenade on its way and where it goes off, goes
    // to the others in messages of our own, and so does which gun somebody has in his hands. They come from strangers too: nothing in them can do more here than show something. Who does not
    // have the mod never notices them; he sees the shot and the birds falling.
    static class Online
    {
        const string Name = "HuntGuns.Seen";
        const byte Version = 1;
        enum What : byte { Launched = 1, Threw, Blew, Over, Holds }

        static ConfigEntry<bool> same;

        public static void Install(ConfigFile config)
        {
            same = config.Bind("Online", "SameAsAlone", true, "In online hunts the new guns have the same numbers and ammunition as when you play alone, and grenades can be thrown. Off: online they play like the game's own guns they are built on, take shotgun shells, and there are no rockets and grenades.");
        }

        // The new guns are to play like the game's own: only online, and only when the owner of this PC wants it so.
        public static bool Plain { get { return NetSession.IsMultiplayer && same != null && !same.Value; } }

        // ---- telling the others

        static NetworkManager Net
        {
            get
            {
                if (!NetSession.IsMultiplayer) return null;
                NetworkManager n = NetworkManager.Singleton;
                return n != null && n.IsListening && n.CustomMessagingManager != null && (n.IsServer || n.IsConnectedClient) ? n : null;
            }
        }

        static CustomMessagingManager desk;      // the game makes another one for each hunt

        // on every map anew
        internal static void Listen()
        {
            NetworkManager n = Net;
            if (n == null) return;
            if (!ReferenceEquals(desk, n.CustomMessagingManager)) { desk = n.CustomMessagingManager; guns.Clear(); told = null; }
            try { n.CustomMessagingManager.RegisterNamedMessageHandler(Name, Heard); }
            catch (Exception e) { Plugin.Once("seeing the rockets of others", e); }
        }

        internal static void Launched(Round r, int gun, string launcher) { Tell(What.Launched, r.Id, delegate(BinaryWriter b) { b.Write((byte)gun); b.Write(launcher ?? ""); Put(b, r.At); Put(b, r.Speed); }); }
        internal static void Threw(Thrown t, int place) { Tell(What.Threw, t.Id, delegate(BinaryWriter b) { b.Write((byte)place); Put(b, t.At); Put(b, t.Speed); Put(b, new Vector3(t.Colour.r, t.Colour.g, t.Colour.b)); }); }
        internal static void Blew(int id, Vector3 at, float radius, float power) { Tell(What.Blew, id, delegate(BinaryWriter b) { Put(b, at); b.Write(radius); b.Write(power); }); }
        internal static void Over(int id) { Tell(What.Over, id, null); }

        // ---- the gun in the hands, see Carried

        internal class Held { public int Gun; public bool Loaded; public Dictionary<string, string> Parts; internal byte[] Said; }
        static readonly Dictionary<ulong, Held> guns = new Dictionary<ulong, Held>();

        internal static Held GunOf(ulong hunter) { Held h; return guns.TryGetValue(hunter, out h) ? h : null; }

        static byte[] told;
        static int toldGun, toldTo;
        static bool toldLoaded, visible;
        static float look, again;

        // Every frame. Said when something changed or somebody came, and every few seconds for those whose map was still loading.
        internal static void TellGun()
        {
            NetworkManager n = Net;
            if (n == null) return;
            try
            {
                if (!ReferenceEquals(desk, n.CustomMessagingManager)) Listen();
                HunterProfile me = HuntEconomy.Instance != null ? HuntEconomy.Instance.Player : null;
                if (me == null) return;
                int gun = me.Equipped;
                GunVisual v = Cards.Of(gun);
                bool due = told == null || toldTo != NetHunter.All.Count || Time.unscaledTime > again;
                // the parts are looked at twice a second
                if (due || gun != toldGun || Time.unscaledTime > look) { look = Time.unscaledTime + 0.5f; visible = v != null && Carried.ShowsRounds(v.Gun); due |= gun != toldGun; }
                else if ((visible && me.ShellsIn(gun).Count > 0) == toldLoaded) return;
                bool loaded = visible && me.ShellsIn(gun).Count > 0;
                byte[] now = Describe(v, loaded);
                if (!due && Same(now, told)) return;
                told = now; toldGun = gun; toldLoaded = loaded; toldTo = NetHunter.All.Count;
                again = Time.unscaledTime + 3f;
                Tell(What.Holds, 0, delegate(BinaryWriter b) { b.Write(now); });
            }
            catch (Exception e) { Plugin.Once("showing others the gun", e); }
        }

        // gun, loaded, then slot and part, each as a number made from its name: a friend's mod may know more or fewer of them
        static byte[] Describe(GunVisual v, bool loaded)
        {
            MemoryStream m = new MemoryStream();
            BinaryWriter b = new BinaryWriter(m);
            b.Write((byte)(v != null ? v.Gun.Info.gunId : 0)); b.Write(loaded);
            if (v != null) foreach (string slot in v.Gun.SlotNames) { b.Write(Number(slot)); b.Write(Number(v.Gun.Chosen[slot])); }
            b.Flush();
            return m.ToArray();
        }

        static ushort Number(string name)
        {
            uint h = 2166136261;
            foreach (char c in name) h = (h ^ c) * 16777619;
            return (ushort)(h ^ h >> 16);
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static void HeardGun(ulong from, byte[] said)
        {
            Held old = GunOf(from);
            if (old != null && Same(old.Said, said) || said.Length < 2) return;
            Held h = new Held();
            h.Said = said; h.Gun = said[0]; h.Loaded = said[1] != 0;
            GunVisual v = Cards.Of(h.Gun);
            Dictionary<string, string> parts = new Dictionary<string, string>();
            if (v != null)
                for (int i = 2; i + 3 < said.Length; i += 4)
                {
                    ushort slot = BitConverter.ToUInt16(said, i), part = BitConverter.ToUInt16(said, i + 2);
                    foreach (string s in v.Gun.SlotNames) if (Number(s) == slot) foreach (PartData p in v.Gun.Slots[s]) if (Number(p.id) == part) parts[s] = p.id;
                }
            // only loaded or fired: the same gun stays in his hands
            bool same = old != null && old.Gun == h.Gun && old.Parts.Count == parts.Count;
            if (same) foreach (KeyValuePair<string, string> p in parts) { string was; if (!old.Parts.TryGetValue(p.Key, out was) || was != p.Value) same = false; }
            h.Parts = same ? old.Parts : parts;
            guns[from] = h;
        }

        // ----

        static void Put(BinaryWriter b, Vector3 v) { b.Write(v.x); b.Write(v.y); b.Write(v.z); }

        static void Tell(What what, int id, Action<BinaryWriter> rest)
        {
            NetworkManager n = Net;
            if (n == null) return;
            try
            {
                MemoryStream m = new MemoryStream();
                BinaryWriter b = new BinaryWriter(m);
                b.Write(Version); b.Write((byte)what); b.Write(n.LocalClientId); b.Write(id);
                if (rest != null) rest(b);
                b.Flush();
                Send(n, m.ToArray(), n.LocalClientId);
            }
            catch (Exception e) { Plugin.Once("showing rockets to others", e); }
        }

        // a guest tells the host, and the host everyone else
        static void Send(NetworkManager n, byte[] what, ulong from)
        {
            List<ulong> to = new List<ulong>();
            if (!n.IsServer) to.Add(NetworkManager.ServerClientId);
            else foreach (ulong c in n.ConnectedClientsIds) if (c != from && c != n.LocalClientId) to.Add(c);
            if (to.Count == 0) return;
            FastBufferWriter w = new FastBufferWriter(what.Length, Allocator.Temp);
            try
            {
                w.WriteBytesSafe(what);
                foreach (ulong c in to) n.CustomMessagingManager.SendNamedMessage(Name, c, w);
            }
            finally { w.Dispose(); }
        }

        // ---- being told

        static void Heard(ulong sender, FastBufferReader reader)
        {
            try
            {
                NetworkManager n = Net;
                int size = reader.Length - reader.Position;
                if (n == null || size < 14 || size > 200 || Busy()) return;
                byte[] all = new byte[size];
                reader.ReadBytesSafe(ref all, size);
                if (all[0] != Version) return;
                if (n.IsServer)
                {
                    BitConverter.GetBytes(sender).CopyTo(all, 2);                 // nobody speaks for somebody else
                    Send(n, all, sender);
                }
                BinaryReader b = new BinaryReader(new MemoryStream(all));
                b.ReadByte();
                What what = (What)b.ReadByte();
                ulong from = b.ReadUInt64();
                int id = b.ReadInt32();
                if (from == n.LocalClientId) return;
                switch (what)
                {
                    case What.Launched:
                    {
                        int gun = b.ReadByte();
                        string launcher = b.ReadString();
                        Vector3 at = Place(b), speed = Speed(b);
                        BoomLaunchers.Show(gun, launcher, from, id, at, speed);
                        break;
                    }
                    case What.Threw:
                    {
                        int place = b.ReadByte();
                        Vector3 at = Place(b), speed = Speed(b), colour = Vector(b);
                        BoomGrenades.Show(place, from, id, at, speed, new Color(Mathf.Clamp01(colour.x), Mathf.Clamp01(colour.y), Mathf.Clamp01(colour.z)));
                        break;
                    }
                    case What.Blew:
                    {
                        Vector3 at = Place(b);
                        float radius = b.ReadSingle(), power = b.ReadSingle();
                        Gone(from, id);
                        if (radius > 0f && radius <= 20f && power > 0f && power <= 5f) Explosives.Show(at, radius, power);
                        break;
                    }
                    case What.Over: Gone(from, id); break;
                    case What.Holds: HeardGun(from, b.ReadBytes(size)); break;
                }
            }
            catch (Exception e) { Plugin.Once("a message about somebody's rocket", e); }
        }

        // what has gone off or broken is no longer to be seen flying
        static void Gone(ulong from, int id)
        {
            BoomWorld w = BoomWorld.Get();
            for (int i = w.rounds.Count - 1; i >= 0; i--) if (w.rounds[i].Shown && w.rounds[i].From == from && w.rounds[i].Id == id) { w.rounds[i].End(); w.rounds.RemoveAt(i); }
            for (int i = w.thrown.Count - 1; i >= 0; i--) if (w.thrown[i].Shown && w.thrown[i].From == from && w.thrown[i].Id == id) { w.thrown[i].End(); w.thrown.RemoveAt(i); }
        }

        static Vector3 Vector(BinaryReader b)
        {
            Vector3 v = new Vector3(b.ReadSingle(), b.ReadSingle(), b.ReadSingle());
            if (!(v.sqrMagnitude < 1e10f)) throw new InvalidDataException("no such place");      // also when it is no number
            return v;
        }
        static Vector3 Place(BinaryReader b) { return Vector(b); }
        static Vector3 Speed(BinaryReader b)
        {
            Vector3 v = Vector(b);
            return v.sqrMagnitude < 0.01f ? Vector3.forward : Vector3.ClampMagnitude(v, 400f);
        }

        // three friends with an M79 each stay far below this
        static int second, count;
        static bool Busy()
        {
            int now = (int)Time.unscaledTime;
            if (now != second) { second = now; count = 0; }
            return ++count > 60;
        }
    }
}
