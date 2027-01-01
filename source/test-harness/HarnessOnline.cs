using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BHTest
{
    // Two copies in one hunt, over this PC's own loopback address. The game's own way in goes through Steam or Unity's servers; here only the
    // connection is another one, everything after it is the game's.
    public partial class Steps
    {
        static string Shared(string word)
        {
            string dir = Environment.GetEnvironmentVariable("BHTEST_SHARED");
            if (string.IsNullOrEmpty(dir)) throw Fail("this needs a second copy: --friend");
            return Path.Combine(dir, word + ".said");
        }

        // The other copy said this word. What it said with it is the step's note.
        IEnumerator Hear(string word, float seconds)
        {
            string file = Shared(word);
            yield return Until(delegate { return File.Exists(file); }, seconds, "the other copy to say " + word);
            yield return Frames(2);
            Note = File.ReadAllText(file);
        }

        static void Meet(bool host)
        {
            NetSession s = NetSession.Instance;
            Shared("");
            NetworkManager n = s.GetComponent<NetworkManager>();
            UnityTransport t = n.GetComponent<UnityTransport>();
            AccessTools.Method(typeof(NetSession), "Prepare").Invoke(s, new object[] { host ? NetSession.Mode.Host : NetSession.Mode.Client, host });
            AccessTools.Method(typeof(NetSession), "Use").Invoke(s, new object[] { t });
            t.SetConnectionData("127.0.0.1", (ushort)47631, "127.0.0.1");
            if (host ? !n.StartHost() : !n.StartClient()) throw Fail("no connection could be opened");
            if (host) AccessTools.Method(typeof(NetSession), "LoadGame").Invoke(s, null);
        }

        // host Marsh ff : opens a hunt on this map, ff: with friendly fire
        IEnumerator Host(string scene)
        {
            NetSession.SetPlayerName("Host");
            yield return Scene(scene, true);
            File.WriteAllText(Shared("hosting"), scene);
        }

        // join Name
        IEnumerator Join(string name)
        {
            yield return ToMenu();
            NetSession.SetPlayerName(name);
            yield return Hear("hosting", 90f);
            string real = GameMaps.Of(Note).Scene;
            double t = h.Out.Now;
            Meet(false);
            yield return Until(delegate { return NetHunter.Local != null && NetHunter.Local.ProfileReady && SceneManager.GetActiveScene().name == real && !LoadingScreen.Showing && UnityEngine.Object.FindFirstObjectByType<SemiAutoShotgun>() != null; }, 60f, "the other copy's hunt");
            yield return Frames(20);
            Note = "in the hunt after " + Report.Show(h.Out.Now - t) + " s, as a guest: " + !NetworkManager.Singleton.IsServer;
            h.Skip = 5;
            h.Now = new Report.Frames(); h.Now.Name = real; h.Out.Perf.Add(h.Now);
        }

        static string who = "";          // friend is Name : who is meant from here on, when there are several
        static NetHunter Other { get { foreach (NetHunter f in NetHunter.All) if (!f.IsOwner && (who == "" || f.HunterName == who)) return f; throw Fail("there is nobody else in this hunt"); } }

        // parts 13 Finish=gold,Stock=plum : as if chosen in the customize menu
        void Parts()
        {
            object gun = AccessTools.Method(Kind("HuntGuns.GunCatalog"), "ForKind").Invoke(null, new object[] { int.Parse(a[1]) });
            if (gun == null) throw Fail("no gun of ours has the number " + a[1]);
            foreach (string part in a[2].Split(','))
            {
                string[] two = part.Split('=');
                bool done = false;
                foreach (object slot in (IEnumerable)Get(gun, "Slots"))
                {
                    if ((string)Get(slot, "Name") != two[0]) continue;
                    IList options = (IList)Get(slot, "Options");
                    for (int i = 0; i < options.Count && !done; i++)
                        if ((string)Get(options[i], "Id") == two[1]) { AccessTools.Method(Kind("HuntGuns.GunCatalog"), "Choose").Invoke(null, new object[] { gun, slot, i }); done = true; }
                }
                if (!done) throw Fail("no part " + part);
            }
        }

        // What is seen in the hands of a figure: the number of our gun and its parts, or the kind of the game's own gun.
        static string InHands(RemoteHunterAvatar f, out int gun)
        {
            gun = -1;
            List<string> seen = new List<string>();
            foreach (Transform t in ((HunterGunPose)Get(f, "pose")).Gun) if (t.gameObject.activeInHierarchy && t.GetComponentInChildren<MeshRenderer>() != null) seen.Add(t.name);
            GameObject[] own = (GameObject[])Get(f, "gunModels");
            for (int k = 0; k < own.Length; k++) if (own[k] != null && own[k].activeInHierarchy) gun = k;
            Type t2 = null;
            try { t2 = Kind("HuntGuns.Carried"); } catch (Exception) { }          // the game as it is
            Component c = t2 != null ? f.GetComponent(t2) : null;
            object g = c != null ? AccessTools.Property(t2, "Gun").GetValue(c, null) : null;
            string parts = "";
            if (g != null)
            {
                gun = (int)Get(Get(g, "Info"), "gunId");
                foreach (KeyValuePair<string, string> p in (Dictionary<string, string>)AccessTools.Property(g.GetType(), "Chosen").GetValue(g, null)) parts += " " + p.Key + "=" + p.Value;
                if ((bool)Get(c, "loaded")) parts += " loaded";
            }
            if (seen.Count != 1) gun = -1;       // none, or two in one another
            return gun + " (" + string.Join("+", seen.ToArray()) + parts + ")";
        }

        // friend holds 13 [Finish=gold,loaded] : within three seconds exactly this gun is seen in his hands
        IEnumerator Holds(int want, string with)
        {
            float end = Time.unscaledTime + 3f;
            for (;;)
            {
                int gun;
                string now = InHands(Other.Avatar, out gun);
                bool all = gun == want;
                foreach (string w in with.Split(',')) if (w.Length > 0 && (w[0] == '!' ? (now + " ").Contains(w.Substring(1)) : !now.Contains(w))) all = false;
                Note = "seen in his hands: " + now;
                if (all) yield break;
                if (Time.unscaledTime > end) throw Fail(Note + ", expected " + want + " " + with);
                yield return null;
            }
        }

        // friend wait : until he is here. friend near 20 : stand that far from him and look at him. friend state
        IEnumerator Friend()
        {
            if (a[1] == "is") { who = a[2]; yield break; }
            if (a[1] == "wait") yield return Until(delegate { foreach (NetHunter f in NetHunter.All) if (!f.IsOwner && f.HunterName.Length > 0 && (who == "" || f.HunterName == who)) return true; return false; }, 90f, "the friend");
            if (a[1] == "holds") { yield return Holds(int.Parse(a[2]), Arg(3, "")); yield break; }
            NetHunter o = Other;
            if (a[1] == "carries")           // friend carries Piece, friend carries nothing : as with a piece of the eagle
            {
                Transform was = (Transform)Get(o.Avatar, "carried");
                Transform thing = null;
                if (a[2] != "nothing") { thing = GameObject.CreatePrimitive(PrimitiveType.Cube).transform; thing.name = a[2]; UnityEngine.Object.Destroy(thing.GetComponent<Collider>()); }
                o.Avatar.Carry(thing, Vector3.zero, 0.3f);
                if (was != null) UnityEngine.Object.Destroy(was.gameObject);
                yield return Frames(4);
                int gun;
                Note = "seen in his hands: " + InHands(o.Avatar, out gun);
                yield break;
            }
            if (a[1] == "near")
            {
                Vector3 to = o.transform.position, from = to - Flat(o.transform.forward) * -F(a[2]);
                RaycastHit hit;
                if (Physics.Raycast(from + Vector3.up * 30f, Vector3.down, out hit, 80f, ~(1 << 9), QueryTriggerInteraction.Ignore)) from = hit.point;
                Body.Teleport(from, 0f);
                yield return Frames(4);
                Face(to + Vector3.up * 1.1f);
                yield return Frames(3);
            }
            else if (a[1] == "look") { Face(o.transform.position + Vector3.up * 1.1f); yield return Frames(3); }
            Vector3 d = o.transform.position - Body.transform.position;
            Note = o.HunterName + ", " + Report.Show(d.magnitude) + " m away, dead " + o.IsDead + ", gun " + ((NetworkVariable<byte>)Get(o, "gun")).Value + ", hunted " + ((NetworkVariable<int>)Get(o, "ducks")).Value;
        }

        // feed 30 30 3 : for 30 s birds cross 30 m in front of the friend, three at a time, or until he says enough
        IEnumerator Feed(float seconds, float far, int many)
        {
            DuckSpawner s = UnityEngine.Object.FindFirstObjectByType<DuckSpawner>(FindObjectsInactive.Include);
            Duck like = s.AllPrefabs().Find(delegate(Duck d) { return d.Species.ToString() == "Mallard"; });
            float end = Time.time + seconds, next = 0f, side = 1f;
            int sent = 0;
            string enough = Shared("enough");
            if (File.Exists(enough)) File.Delete(enough);
            while (Time.time < end && !File.Exists(enough))
            {
                if (Time.time >= next)
                {
                    next = Time.time + 2.6f; side = -side;
                    foreach (Duck d in new List<Duck>(Duck.Active)) if (d.CurrentState != Duck.State.Flying || (d.transform.position - Other.transform.position).magnitude > far + 30f) d.Retire();
                    Transform he = Other.transform;
                    for (int k = 0; k < many; k++, sent++)
                    {
                        Vector3 from = he.position + he.forward * (far + 1.5f * (k % 3)) + he.right * side * (-14f - 1.6f * k) + Vector3.up * (9f + k % 2);
                        s.Take(like).Launch(from, he.right * side, from + he.right * side * 80f, 11f);
                    }
                }
                yield return null;
            }
            Note = sent + " birds sent; he has " + ((NetworkVariable<int>)Get(Other, "ducks")).Value;
        }

        // What every new gun can do, for comparing a hunt alone with one online.
        void Numbers()
        {
            SemiAutoShotgun g = Gun;
            object view = Get(g, "viewmodel");
            MethodInfo takes = AccessTools.Method(Kind("HuntGuns.Ammo"), "For"), bullet = AccessTools.Method(Kind("HuntGuns.Bullets"), "Of"), reload = AccessTools.Method(typeof(ViewmodelAnimator), "FullReloadTime"), between = AccessTools.Method(typeof(SemiAutoShotgun), "SecondsBetweenShots");
            List<string> all = new List<string>();
            foreach (object v in (IEnumerable)AccessTools.Property(Kind("HuntGuns.Cards"), "All").GetValue(null, null))
            {
                GunRig r = (GunRig)Member(v.GetType(), v, "Rig");
                int id = (int)Get(Member(Member(v.GetType(), v, "Gun").GetType(), Member(v.GetType(), v, "Gun"), "Info"), "gunId");
                object k = takes.Invoke(null, new object[] { id }), b = bullet.Invoke(null, new object[] { v });
                object[] give = { r, HunterProfile.ShellsPerTrip(id) };
                all.Add(r.gunName + ": holds " + r.capacity + ", cycle " + Report.Show(r.cycleTime) + ", between " + Report.Show(between.Invoke(g, new object[] { r })) + ", speed " + Report.Show(r.velocityScale) + ", spread " + Report.Show(r.spreadScale) + ", power " + Report.Show(r.powerScale)
                    + ", choke " + r.choke + ", $" + r.price + ", reload " + Report.Show(reload.Invoke(view, give)) + ", takes " + (k == null ? "shells" : Get(k, "Tag")) + ", bullet " + (b == null ? "no" : Report.Show(Get(b, "speed")) + " m/s " + Report.Show(Get(b, "grams")) + " g"));
            }
            all.Sort(StringComparer.Ordinal);
            File.WriteAllLines(Path.Combine(h.Dir, "numbers.txt"), all.ToArray());
            Note = all.Count + " guns";
        }
    }
}
