using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace HuntGuns
{
    // Watchtower, balloon, biplane, gnomes, hats and the trophy shelf. Only when playing alone.
    // This file: switches, hits and money for all of them. Where things stand: PropsPlace. Each thing has a file of its own.
    public static class Props
    {
        public static ConfigEntry<bool> Tower, BotHats, OwnHat, Gnomes, Trophies, Balloon, Biplane;
        public static ConfigEntry<int> GnomeCash, GnomeBonus, BalloonCash, BiplaneCash;
        public static string Root;

        public static void Install(Harmony h, ConfigFile config, string root)
        {
            Root = Path.Combine(root, "props");
            const string S = "Props";
            Tower = config.Bind(S, "Watchtower", true, "A watchtower near your blind that you can climb. Only when playing alone, like everything in this part.");
            BotHats = config.Bind(S, "CowboyHatsForBots", true, "Some of the computer hunters wear a cowboy hat instead of their cap.");
            OwnHat = config.Bind(S, "CowboyHatForYou", true, "You wear a cowboy hat: on your face at the bottom of the screen and when you are knocked down.");
            Gnomes = config.Bind(S, "GardenGnomes", true, "Seven garden gnomes are hidden on every hunting map. Shoot them for money.");
            GnomeCash = config.Bind(S, "GnomeMoney", 20, "What a garden gnome pays.");
            GnomeBonus = config.Bind(S, "AllGnomesMoney", 150, "What finding all gnomes of a map pays on top, once in every hunt.");
            Trophies = config.Bind(S, "TrophyShelf", true, "A shelf beside your shop with a cup for your best shot with one shell and one for your longest shot.");
            Balloon = config.Bind(S, "HotAirBalloon", true, "A hot air balloon drifts over the map now and then. It can be shot down.");
            BalloonCash = config.Bind(S, "BalloonMoney", 40, "What shooting down the balloon pays.");
            Biplane = config.Bind(S, "Biplane", true, "A biplane flies over the map now and then.");
            BiplaneCash = config.Bind(S, "BiplaneMoney", 15, "What the first hit on a biplane pays.");

            if (Tower.Value) Try("the watchtower", delegate { PropsTower.Install(h); }, Tower);
            if (BotHats.Value || OwnHat.Value) Try("the cowboy hats", delegate { PropsHat.Install(h); }, BotHats, OwnHat);
            if (Gnomes.Value || Balloon.Value || Biplane.Value)
                Try("gnomes, balloon and biplane as targets", delegate
                {
                    Need(typeof(PelletSimulation).GetEvent("PlayerPelletStruck"), "PelletSimulation.PlayerPelletStruck");
                    h.Patch(Need(AccessTools.Method(typeof(HuntEffects), "EmitImpact", new Type[] { typeof(Vector3), typeof(Vector3), typeof(bool) }), "HuntEffects.EmitImpact"), null, Mine(typeof(Props), "AfterImpact"));
                }, Gnomes, Balloon, Biplane);
            if (Tower.Value || Gnomes.Value || Trophies.Value || Balloon.Value || Biplane.Value) SceneManager.sceneLoaded += OnScene;
        }

        // a part whose hook does not fit this version of the game is left out, the others stay
        static readonly HashSet<ConfigEntry<bool>> broken = new HashSet<ConfigEntry<bool>>();
        static void Try(string what, Action install, params ConfigEntry<bool>[] off)
        {
            try { install(); }
            catch (Exception e) { foreach (ConfigEntry<bool> c in off) broken.Add(c); Plugin.Log.LogError("No " + what + ": " + e.Message); }
        }
        public static bool On(ConfigEntry<bool> c) { return c != null && c.Value && !broken.Contains(c); }

        public static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("The game has changed, missing: " + name);
            return member;
        }

        public static HarmonyMethod Mine(Type type, string name) { return new HarmonyMethod(Need(type.GetMethod(name), type.Name + "." + name)); }

        static void OnScene(Scene scene, LoadSceneMode mode)
        {
            try
            {
                if (mode != LoadSceneMode.Single || NetSession.IsMultiplayer) return;
                if (UnityEngine.Object.FindFirstObjectByType<HunterMovement>() == null || UnityEngine.Object.FindFirstObjectByType<TrainingRange>() != null) return;
                new GameObject("New props").AddComponent<PropsScene>().Map = scene.name;
            }
            catch (Exception e) { Plugin.Once("new props", e); }
        }

        // ---- hits. The game tells when a pellet of the player's struck something solid, and right after that draws the dust at that point.

        static int struckFrame = -1, struckShot = -1;
        static bool struck;
        public static void OnStruck(int shot, byte kind) { struck = kind == 2; struckFrame = Time.frameCount; struckShot = shot; }

        public static void AfterImpact(Vector3 point, bool ground)
        {
            if (!struck) return;
            struck = false;
            if (ground || struckFrame != Time.frameCount || PropsScene.Now == null) return;
            // like a hit on the eagle: no kill, but no miss either
            try { if (PropsScene.Now.Struck(point) && KillStreak.Instance != null) KillStreak.Instance.MarkBossHit(struckShot); }
            catch (Exception e) { Plugin.Once("hit on a new prop", e); }
        }

        // An explosion of the player's. True when it reached something of ours. Called by Explosives.Blast.
        public static bool BlastHit(Vector3 at, float radius, float power)
        {
            if (PropsScene.Now == null || NetSession.IsMultiplayer) return false;
            try { return PropsScene.Now.Blast(at, radius); }
            catch (Exception e) { Plugin.Once("explosion near a new prop", e); return false; }
        }

        // ---- money the way the game pays it, but not counted for its "earn so much in all" achievement: the amount beside the purse, the sound of a sale, a line on the right

        public static void Pay(int money, Vector3 at, string what, string sub)
        {
            if (money > 0 && HuntEconomy.Instance != null && HuntEconomy.Instance.Player != null) HuntEconomy.Instance.Player.Gift(money);
            HuntAudio a = HuntAudio.Instance;
            if (money > 0 && a != null)
            {
                Camera eye = Camera.main;
                // the coins are heard where the player is, a gnome may be far away
                a.PlayAt(a.ShellImpact, eye != null ? eye.transform.position + eye.transform.forward : at, 0.6f, UnityEngine.Random.Range(1.3f, 1.5f), 2f);
            }
            HudToasts.Add(money > 0 ? what + "  +$" + money : what, HuntHud.MoneyIcon, HudStyle.Green, Color.white, sub);
        }

        // ---- helpers for the parts

        // Numbers for one model: props/<id>/prop.json, which may be missing.
        public static T Settings<T>(string id) where T : class, new()
        {
            string file = Path.Combine(Path.Combine(Root, id), "prop.json");
            try { if (File.Exists(file)) return Json.Read<T>(file); }
            catch (Exception e) { Plugin.Once("settings of " + id, e); }
            return new T();
        }

        // A second copy of a model with its corners still readable, for measuring. Null when there is none.
        public static GunModel Raw(string id)
        {
            string folder = Path.Combine(Root, id);
            return File.Exists(Path.Combine(folder, id + ".gun")) ? GunModel.Load(folder, id + ".gun", id) : null;
        }

        public static Bounds Size(GunModel m, string part)
        {
            Bounds b = new Bounds();
            bool any = false;
            foreach (GunPart p in m.Parts)
            {
                if (part != null && !p.Name.StartsWith(part, StringComparison.OrdinalIgnoreCase)) continue;
                Bounds one = new Bounds();
                one.SetMinMax(p.Low, p.High);
                if (any) b.Encapsulate(one); else b = one;
                any = true;
            }
            return b;
        }

        public static void Shadows(GameObject go, bool cast)
        {
            foreach (MeshRenderer r in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                r.shadowCastingMode = cast ? ShadowCastingMode.On : ShadowCastingMode.Off;
                r.receiveShadows = true;
            }
        }

        // small things are not drawn from far away
        public static void Cull(GameObject go, float size, float metres)
        {
            LODGroup g = go.AddComponent<LODGroup>();
            LOD[] one = { new LOD(Mathf.Clamp(size / (metres * 1.15f), 0.001f, 0.5f), go.GetComponentsInChildren<Renderer>(true)) };
            g.SetLODs(one);
            g.RecalculateBounds();
        }

        static Mesh cube;
        // the game's own wood, from the shop: "Power Plank" is the white of the boards, "Bench" plain brown
        public static MeshRenderer WoodOf(HunterCamp camp, string name)
        {
            if (camp == null || camp.Shop == null) return null;
            foreach (MeshRenderer r in camp.Shop.GetComponentsInChildren<MeshRenderer>(true)) if (r.name == name) return r;
            return null;
        }

        public static Transform Wood(Transform on, MeshRenderer like, Vector3 at, Vector3 size)
        {
            if (cube == null)
            {
                GameObject c = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube = c.GetComponent<MeshFilter>().sharedMesh;
                c.SetActive(false);
                UnityEngine.Object.Destroy(c);
            }
            GameObject go = new GameObject("Wood");
            go.layer = on.gameObject.layer;
            go.transform.SetParent(on, false);
            go.transform.localPosition = at;
            go.transform.localScale = size;
            go.AddComponent<MeshFilter>().sharedMesh = cube;
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = like.sharedMaterials;
            r.shadowCastingMode = like.shadowCastingMode;
            r.receiveShadows = like.receiveShadows;
            return go.transform;
        }

        // one of the game's particle systems, emptied, for smoke of our own
        public static ParticleSystem Particles(string field, Transform on)
        {
            FieldInfo f = AccessTools.Field(typeof(HuntEffects), field);
            ParticleSystem from = f != null && HuntEffects.Instance != null ? f.GetValue(HuntEffects.Instance) as ParticleSystem : null;
            if (from == null) return null;
            ParticleSystem p = UnityEngine.Object.Instantiate(from, on, false);
            p.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            p.gameObject.SetActive(true);
            p.transform.localPosition = Vector3.zero;
            p.transform.localRotation = Quaternion.identity;
            return p;
        }
    }

    // Something of ours that pellets and explosions can hit.
    public class PropTarget
    {
        public Collider Solid;
        public Action<Vector3> Hit;
        public float Near = 0.12f;                  // how far from its surface a pellet may have stopped; more for fast things
    }

    // Lives as long as the map. Puts the things up one after the other once the map stands, and moves those that move.
    public class PropsScene : MonoBehaviour
    {
        public static PropsScene Now;
        public string Map;
        public PropsGround Ground;
        public PropsGround.Spot TowerSpot;
        public readonly List<PropTarget> Targets = new List<PropTarget>();
        PropsTower tower;
        PropsGnomes gnomes;
        PropsTrophies trophies;
        PropsBalloon balloon;
        PropsBiplane biplane;
        float nextLook;
        bool hooked;

        void OnDestroy()
        {
            if (hooked) PelletSimulation.PlayerPelletStruck -= Props.OnStruck;
            if (trophies != null) trophies.Gone();
            if (Now == this) Now = null;
        }

        IEnumerator Start()
        {
            Now = this;
            // the guns bring the material, the camps the places
            float until = Time.realtimeSinceStartup + 20f;
            while ((PropModel.Like == null || HunterCamp.All.Count == 0 || HuntEconomy.Instance == null) && Time.realtimeSinceStartup < until) yield return null;
            yield return null;
            yield return null;
            if (PropModel.Like == null || HunterCamp.All.Count == 0) { Plugin.Log.LogWarning("This map has no camps, so no new props here."); Destroy(gameObject); yield break; }
            if (Online()) yield break;
            if (Props.On(Props.Gnomes) || Props.On(Props.Balloon) || Props.On(Props.Biplane)) { PelletSimulation.PlayerPelletStruck += Props.OnStruck; hooked = true; }

            try { Ground = PropsSurvey.Of(Map); }
            catch (Exception e) { Plugin.Once("looking over the map", e); Destroy(gameObject); yield break; }
            yield return null;
            if (Props.On(Props.Tower)) { Put("watchtower", delegate { tower = PropsTower.Build(this); }); yield return null; }
            if (Props.On(Props.Gnomes)) { Put("gnomes", delegate { gnomes = PropsGnomes.Build(this); }); yield return null; }
            if (Props.On(Props.Trophies)) { Put("trophy shelf", delegate { trophies = PropsTrophies.Build(this); }); yield return null; }
            if (Props.On(Props.Balloon)) { Put("balloon", delegate { balloon = PropsBalloon.Build(this); }); yield return null; }
            if (Props.On(Props.Biplane)) Put("biplane", delegate { biplane = PropsBiplane.Build(this); });
            List<string> up = new List<string>();
            if (tower != null) up.Add("watchtower");
            if (gnomes != null) up.Add(gnomes.Count + " gnomes");
            if (trophies != null) up.Add("trophy shelf");
            if (balloon != null) up.Add("balloon");
            if (biplane != null) up.Add("biplane");
            Plugin.Log.LogInfo("New props on " + Map + ": " + (up.Count == 0 ? "none" : string.Join(", ", up.ToArray())));
        }

        static void Put(string what, Action build) { try { build(); } catch (Exception e) { Plugin.Once(what, e); } }

        bool Online()
        {
            if (!NetSession.IsMultiplayer) return false;
            Destroy(gameObject);
            return true;
        }

        void Update()
        {
            if (Time.unscaledTime > nextLook)
            {
                nextLook = Time.unscaledTime + 1f;
                if (Online()) return;
            }
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (balloon != null) try { balloon.Move(dt); } catch (Exception e) { Plugin.Once("balloon", e); balloon.Away(); balloon = null; }
            if (biplane != null) try { biplane.Move(dt); } catch (Exception e) { Plugin.Once("biplane", e); biplane.Away(); biplane = null; }
        }

        public PropTarget Target(Collider solid, Action<Vector3> hit, float near)
        {
            PropTarget t = new PropTarget();
            t.Solid = solid; t.Hit = hit; t.Near = near;
            Targets.Add(t);
            return t;
        }

        public bool Struck(Vector3 point)
        {
            for (int i = Targets.Count - 1; i >= 0; i--)
            {
                PropTarget t = Targets[i];
                if (t.Solid == null || !t.Solid.enabled || !t.Solid.gameObject.activeInHierarchy) continue;
                if ((t.Solid.ClosestPoint(point) - point).sqrMagnitude > t.Near * t.Near) continue;
                t.Hit(point);
                return true;
            }
            return false;
        }

        public bool Blast(Vector3 at, float radius)
        {
            bool any = false;
            for (int i = Targets.Count - 1; i >= 0; i--)
            {
                PropTarget t = Targets[i];
                if (t.Solid == null || !t.Solid.enabled || !t.Solid.gameObject.activeInHierarchy) continue;
                Vector3 p = t.Solid.ClosestPoint(at);
                if ((p - at).sqrMagnitude > radius * radius) continue;
                any = true;
                t.Hit(p);
            }
            return any;
        }

        // for trying things out: the next visit begins at once. Says so when there is nothing to call.
        public static string BalloonNow() { return Now != null && Now.balloon != null ? Now.balloon.Come() : "no balloon"; }
        // the same map once more, as if it had just been loaded
        public static void Again()
        {
            if (Now == null) return;
            string map = Now.Map;
            DestroyImmediate(Now.gameObject);
            new GameObject("New props").AddComponent<PropsScene>().Map = map;
        }
        public static string BiplaneNow() { return Now != null && Now.biplane != null ? Now.biplane.Come() : "no biplane"; }
    }

    // Reads the running map into the plain form that PropsPlace works with.
    static class PropsSurvey
    {
        const int Solid = ~((1 << 2) | (1 << 4) | (1 << 8) | (1 << 9));               // no fallen hunters, water, hands or living ones
        static readonly Collider[] found = new Collider[32];

        public static PropsGround Of(string map)
        {
            PropsGround g = new PropsGround();
            g.Map = map;
            Terrain land = Terrain.activeTerrain;
            if (land == null) throw new InvalidOperationException("no terrain");
            Vector3 low = land.GetPosition(), size = land.terrainData.size;
            g.LowX = low.x; g.LowZ = low.z; g.HighX = low.x + size.x; g.HighZ = low.z + size.z;
            g.Height = delegate(float x, float z) { return land.SampleHeight(new Vector3(x, 0f, z)) + low.y; };
            if (Pond.Instance != null) g.Water = Pond.Instance.WaterLevel;

            List<Transform> leave = new List<Transform>();
            foreach (HunterCamp c in HunterCamp.All)
            {
                if (c == null || c.Shop == null) continue;
                PropsGround.Camp k = new PropsGround.Camp();
                k.Index = c.Index;
                k.Blind = c.transform.position; k.Forward = c.transform.forward;
                k.Shop = c.Shop.position; k.ShopForward = Flat(c.Shop.forward);
                Transform dog = stand != null ? stand.GetValue(c) as Transform : null;
                if (dog != null) { k.HasDog = true; k.Dog = dog.position; leave.Add(dog); }
                leave.Add(c.transform); leave.Add(c.Shop);
                g.Camps.Add(k);
            }
            g.Camps.Sort(delegate(PropsGround.Camp a, PropsGround.Camp b) { return a.Index.CompareTo(b.Index); });

            TreePrototype[] kinds = land.terrainData.treePrototypes;
            Vector3[] big = new Vector3[kinds.Length];
            for (int i = 0; i < kinds.Length; i++)
                if (kinds[i].prefab != null) foreach (MeshFilter f in kinds[i].prefab.GetComponentsInChildren<MeshFilter>(true)) if (f.sharedMesh != null) big[i] = Vector3.Max(big[i], Vector3.Scale(f.sharedMesh.bounds.size, f.transform.lossyScale));
            foreach (TreeInstance t in land.terrainData.treeInstances)
            {
                PropsGround.Thing k = new PropsGround.Thing();
                k.At = new Vector3(low.x + t.position.x * size.x, low.y + t.position.y * size.y, low.z + t.position.z * size.z);
                Vector3 b = t.prototypeIndex < big.Length ? big[t.prototypeIndex] : Vector3.zero;
                k.High = b.y * t.heightScale;
                // a bush is leaves down to the ground, of a tree only the trunk counts
                k.Wide = k.High > 3.5f || b.x < 0.1f ? 0.8f : Mathf.Max(b.x, b.z) * t.widthScale;
                g.Trees.Add(k);
            }
            foreach (MeshRenderer r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (r.name.StartsWith("Far ", StringComparison.Ordinal)) { g.Far = Mathf.Max(g.Far, r.bounds.max.y); continue; }
                if (!Plant(r.name) && (r.transform.parent == null || !Plant(r.transform.parent.name))) continue;
                Bounds b = r.bounds;
                if (b.size.x > 12f || b.size.z > 12f) continue;
                PropsGround.Thing k = new PropsGround.Thing();
                k.At = new Vector3(b.center.x, b.min.y, b.center.z);
                k.Wide = (b.size.x + b.size.z) * 0.5f; k.High = b.size.y;
                g.Trees.Add(k);
            }
            foreach (Collider c in UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
            {
                if (c.isTrigger || !c.enabled || c.gameObject.layer != 0 || c is TerrainCollider || c is CharacterController || c.attachedRigidbody != null) continue;
                Vector3 s = c.bounds.size;
                float wide = (s.x + s.z) * 0.5f;
                if (wide < 0.6f || Mathf.Max(s.x, s.z) > 10f || wide > 8f || s.y < 0.7f || Under(c.transform, leave)) continue;
                PropsGround.Thing k = new PropsGround.Thing();
                k.At = new Vector3(c.bounds.center.x, c.bounds.min.y, c.bounds.center.z);
                k.Wide = wide; k.High = s.y;
                g.Cover.Add(k);
            }

            g.Blocked = delegate(Vector3 middle, Vector3 half, float yaw)
            {
                int n = Physics.OverlapBoxNonAlloc(middle, half, found, Quaternion.Euler(0f, yaw, 0f), Solid, QueryTriggerInteraction.Collide);
                for (int i = 0; i < n; i++)
                {
                    // the ground is measured apart, and some triggers span half the map
                    if (found[i] is TerrainCollider || (found[i].isTrigger && found[i].bounds.size.magnitude > 30f)) continue;
                    return true;
                }
                return false;
            };
            g.Walled = delegate(Vector3 a, Vector3 b) { return MapEdge.Between(a, b); };
            g.Hidden = delegate(Vector3 a, Vector3 b) { return Physics.Linecast(a, b, Solid & ~MapEdge.Mask, QueryTriggerInteraction.Ignore); };
            return g;
        }

        static bool Plant(string name) { return name.StartsWith("Bush", StringComparison.Ordinal) || name.StartsWith("Rock", StringComparison.Ordinal); }

        static readonly FieldInfo stand = AccessTools.Field(typeof(HunterCamp), "dogStand");

        static bool Under(Transform t, List<Transform> any)
        {
            for (; t != null; t = t.parent) if (any.Contains(t) || t.name == "Fence") return true;
            return false;
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward; }
    }
}
