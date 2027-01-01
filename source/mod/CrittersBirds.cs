using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // props/seagull/prop.json and props/parrot/prop.json. All optional; lengths in metres of the model.
    public class BirdLook
    {
        public float span;                  // wing tip to wing tip in the game, in metres; the model is scaled to it
        public float price;                 // $
        public float[] shoulder, elbow;     // of the right wing (x > 0): where it joins the body, where it bends
        public float[] neck;                // where the head turns
        public float wingLift, wingSweep;   // degrees: how far the model's wings point up / back, to be taken out again
        public float floatDepth, perchHeight; // in the game's own bird units, see Duck
        public float[][] feathers;          // colours of the feathers that fly, 0 to 1
    }

    // One of our birds: what it is called, what it is worth, and the game's bird it really is.
    public sealed class BirdKind
    {
        public string Id, Name, LowerName, Plural, Call;
        public DuckSpecies Fake;                                    // stands for it in messages and at the sale only, never in a save
        public DuckSpecies[] Bases;                                 // the first one this map has
        public bool On, NeedsWater, Rare;
        public int Price;
        public float Span;
        public Vector2 First, Every, Speed, Height, CallEvery;      // seconds, m/s, metres
        public int Least, Most;
        public float Lands;                                         // how often it comes down on water or in a tree
        public Color[] Feathers;
        public readonly Dictionary<string, object> Numbers = new Dictionary<string, object>();

        // this map
        internal Duck Prefab;
        internal bool Tried;
        internal float In;
        // the whole session
        internal GunModel Model;
        internal bool ModelTried;
        internal Texture2D Icon;
        internal int InBag;                                         // how many of them the player carries
    }

    // The seagull and the parrot. Each is one of the game's own birds, wearing our model on the game's own bones, with our name and price.
    // Hits, falls, the dog, missions, achievements and the save all see the bird it really is, so nothing is lost when the mod goes.
    public static class CritterBirds
    {
        static readonly List<BirdKind> kinds = new List<BirdKind>();
        static DuckSpawner at;                                      // the spawner our birds are made for
        static HunterProfile bagOf;
        static AudioClip lastCall;
        static MethodInfo pass, landing, frontLanding, perching, pickTree, maxAlive, copy;
        static FieldInfo members, pond, front, hunter;
        static FieldInfo species, nextQuack;
        static readonly Dictionary<string, FieldInfo> duckFields = new Dictionary<string, FieldInfo>();
        static FieldInfo limbSkull, limbBill, limbTip;

        static void Describe(bool gulls, bool parrots)
        {
            kinds.Clear();
            BirdKind g = new BirdKind();
            g.Id = "seagull"; g.Name = "Seagull"; g.LowerName = "seagull"; g.Plural = "seagulls"; g.Call = "gull";
            g.On = gulls; g.NeedsWater = true; g.Bases = new DuckSpecies[] { DuckSpecies.Mallard };
            g.Price = 8; g.Span = 1.7f;
            g.First = new Vector2(20f, 60f); g.Every = new Vector2(70f, 130f); g.Least = 1; g.Most = 4; g.Lands = 0.5f;
            g.Speed = new Vector2(9.5f, 12.5f); g.Height = new Vector2(11f, 24f); g.CallEvery = new Vector2(5f, 16f);
            g.Feathers = new Color[] { new Color(0.95f, 0.95f, 0.95f), new Color(0.95f, 0.95f, 0.95f), new Color(0.66f, 0.7f, 0.75f), new Color(0.12f, 0.12f, 0.13f) };
            // a slow beat with long glides on stiff wings
            g.Numbers["wingbeatHz"] = new Vector2(2.8f, 3.4f); g.Numbers["flareWingbeatHz"] = 4.6f; g.Numbers["flapGlide"] = 0.5f; g.Numbers["glideDihedral"] = 9f;
            g.Numbers["wobbleScale"] = 1.4f; g.Numbers["turnRate"] = 85f; g.Numbers["glideSpeed"] = 8f; g.Numbers["quackVolume"] = 0.55f; g.Numbers["quackPitch"] = new Vector2(0.94f, 1.08f);
            kinds.Add(g);

            BirdKind p = new BirdKind();
            p.Id = "parrot"; p.Name = "Parrot"; p.LowerName = "parrot"; p.Plural = "parrots"; p.Call = "parrot";
            p.On = parrots; p.Rare = true; p.Bases = new DuckSpecies[] { DuckSpecies.RockPigeon, DuckSpecies.BluePigeon, DuckSpecies.Mallard };
            p.Price = 250; p.Span = 1.45f;
            p.First = new Vector2(300f, 720f); p.Every = new Vector2(720f, 1080f); p.Least = 1; p.Most = 1; p.Lands = 0.5f;
            p.Speed = new Vector2(12.5f, 15.5f); p.Height = new Vector2(12f, 24f); p.CallEvery = new Vector2(3f, 9f);
            p.Feathers = new Color[] { new Color(0.85f, 0.1f, 0.08f), new Color(0.85f, 0.1f, 0.08f), new Color(0.1f, 0.35f, 0.85f), new Color(0.98f, 0.78f, 0.1f) };
            // quick, with sudden turns
            p.Numbers["wingbeatHz"] = new Vector2(4.6f, 5.4f); p.Numbers["flareWingbeatHz"] = 7.5f; p.Numbers["flapGlide"] = 0.15f; p.Numbers["glideDihedral"] = 14f;
            p.Numbers["jinkInterval"] = new Vector2(2f, 4f); p.Numbers["jinkAngle"] = 24f; p.Numbers["quackVolume"] = 0.8f; p.Numbers["quackPitch"] = new Vector2(0.95f, 1.08f);
            kinds.Add(p);
            for (int i = 0; i < kinds.Count; i++) kinds[i].Fake = (DuckSpecies)(DuckSpeciesInfo.Count + i);
        }

        static readonly string[] usedFields =
        {
            "model", "head", "wingInnerL", "wingOuterL", "wingInnerR", "wingOuterR", "wingTipLocal", "bodyCenter", "bodyRadius", "headCenter", "headRadius",
            "bodyRenderer", "featherColors", "perchHeight", "floatDepth", "outlineMask"
        };

        public static void Install(Harmony h, bool gulls, bool parrots)
        {
            Describe(gulls, parrots);
            Type s = typeof(DuckSpawner);
            pass = Critters.Need(AccessTools.DeclaredMethod(s, "SpawnPassFlight", new Type[] { typeof(DuckSpawner.FlockKind), typeof(Vector3), typeof(Vector2), typeof(Vector3?) }), "DuckSpawner.SpawnPassFlight");
            landing = Critters.Need(AccessTools.DeclaredMethod(s, "SpawnLandingFlight", new Type[] { typeof(DuckSpawner.FlockKind), typeof(Vector3) }), "DuckSpawner.SpawnLandingFlight");
            frontLanding = Critters.Need(AccessTools.DeclaredMethod(s, "SpawnFrontLanding", new Type[] { typeof(DuckSpawner.FlockKind) }), "DuckSpawner.SpawnFrontLanding");
            perching = Critters.Need(AccessTools.DeclaredMethod(s, "SpawnPerchFlight", new Type[] { typeof(DuckSpawner.FlockKind), typeof(PerchTree) }), "DuckSpawner.SpawnPerchFlight");
            pickTree = Critters.Need(AccessTools.DeclaredMethod(s, "PickTree"), "DuckSpawner.PickTree");
            maxAlive = Critters.Need(AccessTools.DeclaredPropertyGetter(s, "MaxAlive"), "DuckSpawner.MaxAlive");
            members = Critters.Need(AccessTools.DeclaredField(s, "members"), "DuckSpawner.members");
            pond = Critters.Need(AccessTools.DeclaredField(s, "pond"), "DuckSpawner.pond");
            front = Critters.Need(AccessTools.DeclaredField(s, "front"), "DuckSpawner.front");
            hunter = Critters.Need(AccessTools.DeclaredField(s, "hunter"), "DuckSpawner.hunter");
            species = Critters.Need(AccessTools.DeclaredField(typeof(Duck), "species"), "Duck.species");
            nextQuack = Critters.Need(AccessTools.DeclaredField(typeof(Duck), "nextQuack"), "Duck.nextQuack");
            foreach (string f in usedFields) Field(f);
            foreach (BirdKind k in kinds) foreach (string f in k.Numbers.Keys) Field(f);
            limbSkull = Critters.Need(AccessTools.DeclaredField(typeof(BirdLimbs), "skull"), "BirdLimbs.skull");
            limbBill = Critters.Need(AccessTools.DeclaredField(typeof(BirdLimbs), "billTip"), "BirdLimbs.billTip");
            limbTip = Critters.Need(AccessTools.DeclaredField(typeof(BirdLimbs), "wingTip"), "BirdLimbs.wingTip");
            copy = Critters.Need(AccessTools.DeclaredMethod(typeof(BagLooks), "Copy", new Type[] { typeof(Transform), typeof(bool) }), "BagLooks.Copy");
            MakeRoom("birdCounts", typeof(int));
            MakeRoom("birdTimes", typeof(float));

            Patch(h, AccessTools.DeclaredMethod(s, "AllPrefabs"), "DuckSpawner.AllPrefabs", null, "AfterAllPrefabs", null);
            Patch(h, AccessTools.DeclaredMethod(typeof(HuntEconomy), "ExtraValueOf", new Type[] { typeof(Duck) }), "HuntEconomy.ExtraValueOf", null, "AfterExtraValue", null);
            foreach (string name in new string[] { "Name", "LowerName", "Plural" })
                Patch(h, AccessTools.DeclaredMethod(typeof(DuckSpeciesInfo), name, new Type[] { typeof(DuckSpecies) }), "DuckSpeciesInfo." + name, "Before" + name, null, null);
            Patch(h, AccessTools.DeclaredMethod(typeof(BirdIcons), "Of", new Type[] { typeof(Duck) }), "BirdIcons.Of(Duck)", null, "AfterIconOfBird", null);
            Patch(h, AccessTools.DeclaredMethod(typeof(BirdIcons), "Of", new Type[] { typeof(DuckSpecies) }), "BirdIcons.Of(DuckSpecies)", null, "AfterIconOfSpecies", null);
            foreach (string name in new string[] { "AddBird", "AddTaken", "AddLost" })
                Patch(h, AccessTools.DeclaredMethod(typeof(HudToasts), name), "HudToasts." + name, "BeforeToast", null, null);
            Patch(h, AccessTools.DeclaredMethod(typeof(HuntHud), "PickUpText", new Type[] { typeof(Duck) }), "HuntHud.PickUpText", null, "AfterPickUpText", null);
            Patch(h, AccessTools.DeclaredMethod(typeof(DuckPickup), "Take", new Type[] { typeof(Duck), typeof(DuckPickup.By) }), "DuckPickup.Take", "BeforeTake", "AfterTake", null);
            Patch(h, AccessTools.DeclaredMethod(typeof(HunterProfile), "ClearBag"), "HunterProfile.ClearBag", null, "AfterClearBag", null);
            Patch(h, AccessTools.DeclaredMethod(typeof(SellShow), "BagSnapshot", new Type[] { typeof(HunterProfile) }), "SellShow.BagSnapshot", null, "AfterSnapshot", null);
            Patch(h, AccessTools.DeclaredMethod(typeof(BagLooks), "Remember", new Type[] { typeof(Duck) }), "BagLooks.Remember", "BeforeRemember", null, "FinallyRemember");
            Patch(h, AccessTools.DeclaredMethod(typeof(BagLooks), "FromPrefab", new Type[] { typeof(DuckSpecies) }), "BagLooks.FromPrefab", "BeforeFromPrefab", null, null);
            Patch(h, AccessTools.DeclaredMethod(typeof(BagLooks), "FromLive", new Type[] { typeof(DuckSpecies) }), "BagLooks.FromLive", "BeforeFromLive", null, null);
            Patch(h, AccessTools.DeclaredMethod(typeof(HuntAudio), "CallOf", new Type[] { typeof(DuckSpecies) }), "HuntAudio.CallOf", null, "AfterCallOf", null);
            Patch(h, AccessTools.DeclaredMethod(typeof(Duck), "PlayVoice", new Type[] { typeof(AudioClip), typeof(float), typeof(float) }), "Duck.PlayVoice", "BeforeVoice", null, null);
            // the other hunters leave a rare bird to the player, as they do with golden ones; without these they only compete for it
            foreach (string name in new string[] { "Shootable", "StillTempting" })
            {
                MethodInfo m = AccessTools.DeclaredMethod(typeof(HunterBot), name, new Type[] { typeof(Duck) });
                if (m != null && m.ReturnType == typeof(bool)) Patch(h, m, name, null, "AfterBotWants", null);
            }
        }

        // the game takes the first live bird of a kind, and a gull counts as a mallard
        public static bool BeforeFromLive(DuckSpecies species, ref object __result)
        {
            __result = null;
            foreach (Duck d in Duck.Active)
                if (d != null && d.isActiveAndEnabled && d.Species == species && Of(d) == null) { __result = copy.Invoke(null, new object[] { d.transform, true }); break; }
            return false;
        }

        static void Patch(Harmony h, MethodInfo target, string name, string before, string after, string last)
        {
            h.Patch(Critters.Need(target, name), Mine(before), Mine(after), null, Mine(last), null);
        }

        static HarmonyMethod Mine(string name) { return name == null ? null : new HarmonyMethod(Critters.Need(typeof(CritterBirds).GetMethod(name), name)); }

        static FieldInfo Field(string name)
        {
            FieldInfo f;
            if (!duckFields.TryGetValue(name, out f)) duckFields[name] = f = Critters.Need(AccessTools.DeclaredField(typeof(Duck), name), "Duck." + name);
            return f;
        }

        // The messages count birds in lists with one place for each of the game's species. Ours need two more, before the first message is made.
        static void MakeRoom(string list, Type of)
        {
            FieldInfo f = Critters.Need(AccessTools.DeclaredField(typeof(HudToasts), list), "HudToasts." + list);
            int need = DuckSpeciesInfo.Count + kinds.Count;
            Array now = (Array)f.GetValue(null);
            if (now.Length < need)
            {
                Array more = Array.CreateInstance(of, need);
                Array.Copy(now, more, now.Length);
                if (of == typeof(float)) for (int i = now.Length; i < need; i++) more.SetValue(-100f, i);
                f.SetValue(null, more);
            }
            if (((Array)f.GetValue(null)).Length < need) throw new InvalidOperationException("HudToasts." + list + " cannot be made longer");
        }

        internal static BirdKind Of(Duck bird)
        {
            if (ReferenceEquals(bird, null)) return null;
            Duck from = bird.SourcePrefab;
            if (ReferenceEquals(from, null)) return null;
            for (int i = 0; i < kinds.Count; i++) if (ReferenceEquals(kinds[i].Prefab, from)) return kinds[i];
            return null;
        }

        static BirdKind Of(DuckSpecies fake)
        {
            int i = (int)fake - DuckSpeciesInfo.Count;
            return i >= 0 && i < kinds.Count ? kinds[i] : null;
        }

        // ---- when they come

        internal static void NewMap()
        {
            at = null;
            lastCall = null;
            foreach (BirdKind k in kinds) { k.Prefab = null; k.Tried = false; k.In = UnityEngine.Random.Range(k.First.x, k.First.y); }
        }

        internal static void Forget(DuckSpawner spawner)
        {
            if (!ReferenceEquals(at, spawner)) return;
            at = null;
            foreach (BirdKind k in kinds) k.Prefab = null;
        }

        // takes all of ours out of the air
        internal static void SendHome()
        {
            for (int i = Duck.Active.Count - 1; i >= 0; i--) if (i < Duck.Active.Count && Of(Duck.Active[i]) != null) Duck.Active[i].Retire();
        }

        internal static void Tick(DuckSpawner spawner, float dt)
        {
            if (!spawner.enabled) return;
            at = spawner;
            foreach (BirdKind k in kinds)
            {
                if (!k.On) continue;
                if (!k.Tried)
                {
                    k.Tried = true;
                    try { Make(k, spawner); }
                    catch (Exception e) { Plugin.Once("bird " + k.Id, e); k.Prefab = null; }
                    return;                                         // one a frame is enough
                }
                if (k.Prefab == null) continue;
                k.In -= dt;
                if (k.In > 0f) continue;
                if (Duck.AliveCount() >= (int)maxAlive.Invoke(spawner, null)) { k.In = 8f; continue; }
                k.In = UnityEngine.Random.Range(k.Every.x, k.Every.y);
                Send(k, spawner);
            }
        }

        // for testing: one flight now
        internal static bool Call(DuckSpawner spawner, int which)
        {
            BirdKind k = kinds[which];
            if (k.Prefab == null) return false;
            Send(k, spawner);
            return true;
        }

        // The game's own ways to send a flock, with a flock of ours.
        static void Send(BirdKind k, DuckSpawner spawner)
        {
            DuckSpawner.FlockKind flock = new DuckSpawner.FlockKind();
            flock.name = k.Name; flock.prefabs = new Duck[] { k.Prefab }; flock.prefabWeights = new float[] { 1f };
            flock.chance = 1f; flock.guestChance = 0f; flock.speed = k.Speed; flock.size = new Vector2Int(k.Least, k.Most); flock.golden = null;
            List<Duck> who = (List<Duck>)members.GetValue(spawner);
            who.Clear();
            int n = UnityEngine.Random.Range(k.Least, k.Most + 1);
            for (int i = 0; i < n; i++) who.Add(k.Prefab);

            Transform blind = front.GetValue(spawner) as Transform;
            Pond water = pond.GetValue(spawner) as Pond;
            Transform me = hunter.GetValue(spawner) as Transform;
            if (me == null) return;
            bool comesDown = UnityEngine.Random.value < k.Lands;
            PerchTree tree = comesDown && DuckSpeciesInfo.IsDove(k.Prefab.Species) ? pickTree.Invoke(null, null) as PerchTree : null;
            string how;
            if (tree != null && tree.FreePerches >= n) { how = "to a tree"; perching.Invoke(spawner, new object[] { flock, tree }); }
            else if (comesDown && k.NeedsWater && water != null)
            {
                how = "to the water";
                if (blind != null) frontLanding.Invoke(spawner, new object[] { flock });
                else landing.Invoke(spawner, new object[] { flock, me.position });
            }
            else if (blind != null)
            {
                // the hide looks out over the lake: they come from the far side or from one side, never from behind
                how = "past the hide";
                Vector3 look = blind.forward; look.y = 0f;
                float turn = UnityEngine.Random.Range(35f, 75f) * (UnityEngine.Random.value < 0.5f ? -1f : 1f);
                pass.Invoke(spawner, new object[] { flock, blind.position + look.normalized * UnityEngine.Random.Range(8f, 26f), k.Height, (Vector3?)(Quaternion.Euler(0f, turn, 0f) * -look.normalized) });
            }
            else { how = "overhead"; pass.Invoke(spawner, new object[] { flock, me.position, k.Height, null }); }
            foreach (Duck d in Duck.Active) if (Of(d) == k && (float)nextQuack.GetValue(d) > Time.time + k.CallEvery.x) nextQuack.SetValue(d, Time.time + UnityEngine.Random.Range(1f, k.CallEvery.x));
            Critters.Trace(n + " x " + k.Name + " " + how);
        }

        // ---- making one

        static void Make(BirdKind k, DuckSpawner spawner)
        {
            if (k.NeedsWater && pond.GetValue(spawner) as Pond == null) return;
            Duck like = null;
            List<Duck> all = spawner.AllPrefabs();
            foreach (DuckSpecies s in k.Bases)
            {
                foreach (Duck d in all) if (d != null && d.Species == s && like == null) like = d;
                if (like != null) break;
            }
            if (like == null) return;
            if (!k.ModelTried)
            {
                k.ModelTried = true;
                string folder = Path.Combine(PropModel.Root, k.Id);
                // a copy of our own: the shared one gives its points away when something else shows it
                if (File.Exists(Path.Combine(folder, k.Id + ".gun"))) k.Model = GunModel.Load(folder, k.Id + ".gun", k.Id);
                else Plugin.Log.LogWarning("no model for " + k.Id);
            }
            if (k.Model == null) return;
            BirdLook look = Critters.Settings<BirdLook>(k.Id);
            if (look.price > 0f) k.Price = Mathf.RoundToInt(look.price);

            // never awake itself: only what the spawner makes of it is
            GameObject shelf = new GameObject("HuntGuns " + k.Name);
            shelf.SetActive(false);
            shelf.transform.SetParent(spawner.transform, false);
            Duck bird = UnityEngine.Object.Instantiate<Duck>(like, shelf.transform);
            bird.name = k.Name;
            bird.transform.localPosition = Vector3.zero;
            bird.transform.localRotation = Quaternion.identity;
            foreach (KeyValuePair<string, object> n in k.Numbers) Field(n.Key).SetValue(bird, n.Value);
            Color[] feathers = k.Feathers;
            if (look.feathers != null && look.feathers.Length > 0)
            {
                feathers = new Color[look.feathers.Length];
                for (int i = 0; i < feathers.Length; i++) feathers[i] = new Color(look.feathers[i][0], look.feathers[i][1], look.feathers[i][2]);
            }
            Field("featherColors").SetValue(bird, feathers);

            float span = look.span > 0f ? look.span : k.Span;
            BirdSkin skin = new BirdSkin(k.Model, look, span / bird.transform.localScale.x);
            Dress(bird, k, skin, look);
            if (k.Icon == null)
            {
                string pictures = Path.Combine(PropModel.Root, k.Id);
                k.Icon = Critters.Picture(k.Id, delegate { return CritterPicture.Draw(skin.Folded(), skin.Uv, skin.Triangles, skin.MaterialNames(k.Model), pictures, feathers[0], Quaternion.Euler(0f, 0f, -12f)); });
                if (k.Icon == null) k.Icon = new Texture2D(1, 1, TextureFormat.RGBA32, false);      // it also tells our messages from the game's
                k.Icon.name = "HuntGuns " + k.Id;
            }
            k.Prefab = bird;
            Critters.Trace(k.Name + " ready: a " + like.name + ", $" + k.Price + ", " + skin.Points.Length + " points, span " + span.ToString("0.00") + " m");
        }

        // Puts the bones and the hit zones where our model has them, and the model on the bones.
        static void Dress(Duck bird, BirdKind k, BirdSkin skin, BirdLook look)
        {
            SkinnedMeshRenderer body = Field("bodyRenderer").GetValue(bird) as SkinnedMeshRenderer;
            if (body == null) throw new MissingMemberException("the game's bird is no longer a skinned mesh");
            Transform head = (Transform)Field("head").GetValue(bird);
            Transform innerL = (Transform)Field("wingInnerL").GetValue(bird), outerL = (Transform)Field("wingOuterL").GetValue(bird);
            Transform innerR = (Transform)Field("wingInnerR").GetValue(bird), outerR = (Transform)Field("wingOuterR").GetValue(bird);
            Transform trunk = head.parent;
            Transform root = bird.transform;

            Move(innerR, root, skin.Shoulder); Move(innerL, root, Flip(skin.Shoulder));
            Move(outerR, root, skin.Elbow); Move(outerL, root, Flip(skin.Elbow));
            Move(head, root, skin.Neck);
            BirdLimbs limbs = bird.GetComponent<BirdLimbs>();
            if (limbs != null)
            {
                Transform skull = limbSkull.GetValue(limbs) as Transform;
                if (skull != null) Move(skull, root, skin.Skull);
                limbBill.SetValue(limbs, skin.Bill - (skull != null ? skin.Skull : skin.Neck));
                limbTip.SetValue(limbs, skin.Tip - skin.Elbow);
            }
            Field("wingTipLocal").SetValue(bird, skin.Tip - skin.Elbow);
            Field("headCenter").SetValue(bird, skin.Skull);
            Field("headRadius").SetValue(bird, skin.HeadRadius);
            Field("bodyCenter").SetValue(bird, skin.Body);
            Field("bodyRadius").SetValue(bird, skin.BodyRadius);
            Field("perchHeight").SetValue(bird, look.perchHeight > 0f ? look.perchHeight : skin.PerchHeight);
            if (look.floatDepth > 0f) Field("floatDepth").SetValue(bird, look.floatDepth);

            Transform[] bones = { trunk, head, innerL, outerL, innerR, outerR };
            Matrix4x4[] binds = new Matrix4x4[bones.Length];
            Matrix4x4 fromMesh = root.localToWorldMatrix;
            for (int i = 0; i < bones.Length; i++) binds[i] = bones[i].worldToLocalMatrix * fromMesh;
            Mesh mesh = skin.Mesh("HuntGuns " + k.Id);
            mesh.bindposes = binds;

            Material like = PropModel.Like;
            Material[] own = new Material[mesh.subMeshCount];
            for (int i = 0; i < own.Length; i++)
            {
                if (i >= skin.Materials.Length) { own[i] = (Material)Field("outlineMask").GetValue(bird); continue; }      // unseen, see BirdSkin.Mesh
                own[i] = k.Model.MaterialFor(skin.Materials[i], like);
                own[i].SetTexture("_BumpMap", null);                // the game's birds have none, and the tangents serve another purpose
            }
            body.sharedMesh = mesh;
            body.bones = bones;
            body.rootBone = trunk;
            body.sharedMaterials = own;
            float half = skin.Tip.x * 1.1f;
            body.localBounds = new Bounds(Vector3.zero, new Vector3(half * 2f, half * 2f, Mathf.Max(half * 2f, 1f)));
        }

        static void Move(Transform bone, Transform root, Vector3 to) { bone.position = root.TransformPoint(to); }
        static Vector3 Flip(Vector3 v) { return new Vector3(-v.x, v.y, v.z); }

        // ---- what the game asks about them

        public static void AfterAllPrefabs(DuckSpawner __instance, List<Duck> __result)
        {
            if (__result == null || !ReferenceEquals(__instance, at) || NetSession.IsMultiplayer) return;
            foreach (BirdKind k in kinds) if (k.Prefab != null) __result.Add(k.Prefab);         // at the end: a save counts these places
        }

        // The bag is paid by species, plus an extra the game keeps for big birds. Our price goes in there, and the save stays the game's own.
        public static void AfterExtraValue(HuntEconomy __instance, Duck bird, ref int __result)
        {
            BirdKind k = Of(bird);
            if (k != null) __result = Mathf.Max(0, Mathf.RoundToInt(k.Price * bird.SizeFactor) - __instance.PriceOf(bird.Species));
        }

        public static bool BeforeName(DuckSpecies species, ref string __result) { BirdKind k = Of(species); if (k == null) return true; __result = k.Name; return false; }
        public static bool BeforeLowerName(DuckSpecies species, ref string __result) { BirdKind k = Of(species); if (k == null) return true; __result = k.LowerName; return false; }
        public static bool BeforePlural(DuckSpecies species, ref string __result) { BirdKind k = Of(species); if (k == null) return true; __result = k.Plural; return false; }

        public static void AfterIconOfBird(Duck duck, ref Texture2D __result) { BirdKind k = Of(duck); if (k != null && k.Icon != null) __result = k.Icon; }
        public static void AfterIconOfSpecies(DuckSpecies species, ref Texture2D __result) { BirdKind k = Of(species); if (k != null && k.Icon != null) __result = k.Icon; }

        // The messages get the bird's own picture, so the picture tells which bird it is.
        public static void BeforeToast(ref DuckSpecies species, Texture icon)
        {
            if (ReferenceEquals(icon, null)) return;
            for (int i = 0; i < kinds.Count; i++) if (ReferenceEquals(kinds[i].Icon, icon)) species = kinds[i].Fake;
        }

        public static void AfterPickUpText(Duck duck, ref string __result)
        {
            BirdKind k = Of(duck);
            if (k == null) return;
            HunterProfile from = DuckPickup.TakenFrom(duck, HuntEconomy.Instance == null ? null : HuntEconomy.Instance.Player);
            __result = from == null ? Loc.F("Pick up {0}", Loc.T(k.LowerName)) : Loc.F("Take {0}'s {1}", from.Name, Loc.T(k.LowerName));
        }

        // ---- the bag and the sale

        static HunterProfile Me { get { return HuntEconomy.Instance == null ? null : HuntEconomy.Instance.Player; } }

        public static void BeforeTake(Duck duck, out int __state)
        {
            __state = -1;
            if (Of(duck) != null && Me != null) __state = Me.InBag(duck.Species);
        }

        public static void AfterTake(Duck duck, int __state)
        {
            BirdKind k = __state < 0 ? null : Of(duck);
            if (k == null || Me == null || Me.InBag(duck.Species) <= __state) return;
            if (!ReferenceEquals(bagOf, Me)) { foreach (BirdKind o in kinds) o.InBag = 0; bagOf = Me; }
            k.InBag++;
            Critters.Trace(k.Name + " in the bag");
        }

        public static void AfterClearBag(HunterProfile __instance)
        {
            if (ReferenceEquals(__instance, bagOf)) foreach (BirdKind k in kinds) k.InBag = 0;
        }

        // The sale shows every bird of the bag. Ours get places of their own behind the game's; only the show sees this list.
        public static void AfterSnapshot(HunterProfile hunter, ref int[] __result)
        {
            if (__result == null || !ReferenceEquals(hunter, bagOf) || NetSession.IsMultiplayer) return;
            int[] all = null;
            foreach (BirdKind k in kinds)
            {
                if (k.InBag == 0 || k.Prefab == null) continue;
                int b = (int)k.Prefab.Species, n = Mathf.Min(k.InBag, __result[b]);
                if (n <= 0) continue;
                if (all == null) { all = new int[DuckSpeciesInfo.Count + kinds.Count]; Array.Copy(__result, all, __result.Length); }
                all[b] -= n; all[(int)k.Fake] = n;
                __result[b] -= n;
            }
            if (all != null) __result = all;
        }

        // The game keeps one look for each species; while it takes ours down the bird goes by its other name.
        public static void BeforeRemember(Duck duck, out int __state)
        {
            __state = -1;
            BirdKind k = Of(duck);
            if (k == null) return;
            __state = (int)duck.Species;
            species.SetValue(duck, k.Fake);
        }

        public static void FinallyRemember(Duck duck, int __state) { if (__state >= 0) species.SetValue(duck, (DuckSpecies)__state); }

        public static bool BeforeFromPrefab(DuckSpecies species, ref object __result)
        {
            BirdKind k = Of(species);
            if (k == null) return true;
            __result = k.Prefab == null ? null : copy.Invoke(null, new object[] { k.Prefab.transform, false });
            return false;
        }

        // ---- the voice: the game asks for the call of the species and plays it on the spot

        public static void AfterCallOf(AudioClip __result) { lastCall = __result; }

        public static void BeforeVoice(Duck __instance, ref AudioClip clip)
        {
            if (ReferenceEquals(clip, null) || !ReferenceEquals(clip, lastCall)) return;
            BirdKind k = Of(__instance);
            if (k == null) return;
            AudioClip own = Critters.Clip(k.Call);
            if (own != null) clip = own;
            nextQuack.SetValue(__instance, Time.time + UnityEngine.Random.Range(k.CallEvery.x, k.CallEvery.y) * (__instance.CurrentState == Duck.State.Flying ? 1f : 2.5f));
        }

        public static void AfterBotWants(Duck __0, ref bool __result) { if (__result) { BirdKind k = Of(__0); if (k != null && k.Rare) __result = false; } }
    }
}
