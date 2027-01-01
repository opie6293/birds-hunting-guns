using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // Our guns next to the game's six. The game numbers a gun kind + 8 * copy, so number 13 is "the second browneeng":
    // each of our guns takes one of those numbers. In the shop it gets its own card, and in a save it is a second copy of a
    // game gun, so the save still opens without the mod.
    static class Cards
    {
        static readonly Dictionary<int, GunVisual> guns = new Dictionary<int, GunVisual>();
        static readonly Dictionary<int, Interactable> labels = new Dictionary<int, Interactable>();
        static FieldInfo rigsField, shopOnRack, shopStage, shopOnStage, shopChosen, shopGuns, shopScroll, shopInstance, stageModels, stageShown, stageShownAt, stageYaw, stagePitch, stageTurnedAt, stageThrown, modelRoot, modelRig;
        static readonly Dictionary<MethodBase, MethodInfo> swaps = new Dictionary<MethodBase, MethodInfo>();

        public static void Install(Harmony h)
        {
            Type gun = typeof(SemiAutoShotgun), shop = typeof(GunShop), stage = typeof(GunStage), profile = typeof(HunterProfile), me = typeof(Cards);
            rigsField = Need(AccessTools.Field(gun, "rigs"), "rigs");
            shopOnRack = Need(AccessTools.Field(shop, "onRack"), "onRack"); shopStage = Need(AccessTools.Field(shop, "stage"), "stage");
            shopOnStage = Need(AccessTools.Field(shop, "onStage"), "onStage"); shopChosen = Need(AccessTools.Field(shop, "chosen"), "chosen");
            shopGuns = Need(AccessTools.Field(shop, "guns"), "guns"); shopScroll = Need(AccessTools.Field(shop, "scroll"), "scroll"); shopInstance = Need(AccessTools.Field(shop, "instance"), "instance");
            stageModels = Need(AccessTools.Field(stage, "models"), "models"); stageShown = Need(AccessTools.Field(stage, "shown"), "shown");
            stageShownAt = Need(AccessTools.Field(stage, "shownAt"), "shownAt"); stageYaw = Need(AccessTools.Field(stage, "yaw"), "yaw"); stagePitch = Need(AccessTools.Field(stage, "pitch"), "pitch");
            stageTurnedAt = Need(AccessTools.Field(stage, "turnedAt"), "turnedAt"); stageThrown = Need(AccessTools.Field(stage, "thrown"), "thrown");
            Type model = AccessTools.Inner(stage, "Model");
            modelRoot = Need(AccessTools.Field(model, "root"), "root"); modelRig = Need(AccessTools.Field(model, "rig"), "rig");

            Swap(AccessTools.Method(profile, "KindOf"), "CardOf");
            Swap(AccessTools.PropertyGetter(gun, "EquippedKind"), "EquippedCard");
            Swap(AccessTools.Method(profile, "CountOf"), "CountOf");
            Swap(AccessTools.Method(profile, "NextOf"), "NextOf");
            Swap(AccessTools.Method(profile, "WaitingGun"), "WaitingGun");
            Swap(AccessTools.Method(typeof(ShopIcons), "GunGlow"), "GlowOf");
            Swap(typeof(List<int>).GetMethod("Sort", new Type[] { typeof(Comparison<int>) }), "AddAndSort");

            HarmonyMethod by = new HarmonyMethod(me.GetMethod("ByCard"));
            foreach (string name in new string[] { "Show", "PickMine", "Leave", "Put", "DrawCard", "DrawTag", "DrawTabs", "DrawFacts", "DrawOwned", "DrawOwnSlots" })
                h.Patch(Need(AccessTools.Method(shop, name), "GunShop." + name), null, null, by, null, null);
            h.Patch(Need(AccessTools.Method(typeof(HuntHud), "DrawUnlocking"), "DrawUnlocking"), null, null, by, null, null);
            h.Patch(Need(AccessTools.Method(shop, "DrawCards"), "DrawCards"), new HarmonyMethod(me.GetMethod("BeforeCards")));
            h.Patch(AccessTools.Method(typeof(ShopEffects), "Bought"), new HarmonyMethod(me.GetMethod("BeforeBought")));
            h.Patch(AccessTools.Method(stage, "Show"), new HarmonyMethod(me.GetMethod("BeforeStage")));
            h.Patch(AccessTools.Method(typeof(HuntHud), "DrawLoaded"), new HarmonyMethod(me.GetMethod("BeforeLoaded")));
            h.Patch(Need(AccessTools.Method(gun, "Equip"), "Equip"), new HarmonyMethod(me.GetMethod("BeforeEquip")));
            h.Patch(AccessTools.Method(gun, "RigIn"), new HarmonyMethod(me.GetMethod("BeforeRigIn")));
            h.Patch(AccessTools.Method(gun, "Start"), new HarmonyMethod(me.GetMethod("BeforeStart")));
        }

        static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("the game no longer has " + name);
            return member;
        }

        static void Swap(MethodBase from, string to) { swaps[Need(from, to)] = typeof(Cards).GetMethod(to); }

        // ---- the player's guns

        public static void BeforeStart(SemiAutoShotgun __instance)
        {
            try { Build(__instance); }
            catch (Exception e) { Plugin.Log.LogError("The new guns could not be added: " + e); }
        }

        static void Build(SemiAutoShotgun gun)
        {
            guns.Clear();
            foreach (Interactable old in labels.Values) if (old != null) UnityEngine.Object.Destroy(old.gameObject);
            labels.Clear();
            GunRig[] rigs = (GunRig[])rigsField.GetValue(gun);
            List<GunRig> all = new List<GunRig>(rigs);
            while (all.Count < 8) all.Add(null);
            for (int k = 0; k < rigs.Length && k < 6; k++)
                if (rigs[k] != null)
                {
                    Saves.Remember(rigs[k], k);
                    Plugin.Log.LogDebug("gun " + k + " " + rigs[k].gunName + ": $" + rigs[k].price + ", " + rigs[k].capacity + " shells, " + rigs[k].cycleTime + " s, " + rigs[k].choke + ", speed " + rigs[k].velocityScale + ", spread " + rigs[k].spreadScale + ", power " + rigs[k].powerScale);
                }
            foreach (PackGun pack in GunCatalog.Packs)
            {
                try
                {
                    GunRig like = pack.Kind < rigs.Length ? rigs[pack.Kind] : null;
                    if (like == null) continue;
                    GunVisual v = GunVisual.Make(like, pack);
                    guns[pack.Info.gunId] = v;
                    all.Add(v.Rig);
                }
                catch (Exception e) { Plugin.Log.LogError(pack.Info.name + " left out: " + e); }
            }
            rigsField.SetValue(gun, all.ToArray());
            foreach (GunVisual v in guns.Values) { Ammo.BuildShelves(v.Material); break; }
            Plugin.Log.LogInfo(gun.gameObject.scene.name + ": " + guns.Count + " new guns ready" + (NetSession.IsMultiplayer ? " (online: the game's own numbers)" : ""));
        }

        public static GunVisual Of(int gun)
        {
            GunVisual v;
            return guns.TryGetValue(gun, out v) && v != null ? v : null;
        }

        public static IEnumerable<GunVisual> All { get { return guns.Values; } }

        public static bool BeforeRigIn(int gun, ref GunRig __result)
        {
            if (gun < 8) return true;
            GunVisual v = Of(gun);
            if (v == null) return true;
            __result = v.Rig;
            return false;
        }

        public static void BeforeEquip(SemiAutoShotgun __instance, int gunSlot)
        {
            GunVisual v = Of(gunSlot);
            if (v == null) return;
            try { v.Stats(); v.Ready(); }
            catch (Exception e) { Plugin.Once("dressing " + v.Gun.Info.name, e); }
        }

        // ---- the shop: everything that asked for a gun's kind now asks for its card

        public static IEnumerable<CodeInstruction> ByCard(IEnumerable<CodeInstruction> code)
        {
            foreach (CodeInstruction c in code)
            {
                MethodBase called = c.operand as MethodBase;
                MethodInfo ours;
                if (called != null && swaps.TryGetValue(called, out ours)) { c.opcode = OpCodes.Call; c.operand = ours; }
                yield return c;
            }
        }

        public static int CardOf(int gun) { return Of(gun) != null ? gun : HunterProfile.KindOf(gun); }
        public static int EquippedCard(SemiAutoShotgun gun) { return CardOf(gun.EquippedSlot); }

        public static int CountOf(HunterProfile hunter, int card)
        {
            int n = 0;
            for (int i = 0; i < 32; i++) if (hunter.Owns(i) && CardOf(i) == card) n++;
            return n;
        }

        public static int NextOf(HunterProfile hunter, int card)
        {
            for (int i = 0; i < 32; i++) if (CardOf(i) == card && !hunter.Owns(i)) return i;
            return -1;
        }

        public static int WaitingGun(HunterProfile hunter, int card)
        {
            for (int i = 0; i < 32; i++) if (hunter.Owns(i) && hunter.KeyOf(i) < 0 && (card < 0 || CardOf(i) == card)) return i;
            return -1;
        }

        public static Texture2D GlowOf(int card) { return Of(card) != null ? null : ShopIcons.GunGlow(card); }

        // Called where the shop sorts its cards when it opens.
        public static void AddAndSort(List<int> cards, Comparison<int> byPrice)
        {
            followed = -1;
            try
            {
                GunShop shop = (GunShop)shopInstance.GetValue(null);
                Dictionary<int, Interactable> rack = (Dictionary<int, Interactable>)shopOnRack.GetValue(shop);
                foreach (KeyValuePair<int, GunVisual> g in guns)
                {
                    if (g.Value == null) continue;
                    g.Value.Stats();
                    cards.Add(g.Key);
                    rack[g.Key] = Label(g.Key, g.Value);
                }
            }
            catch (Exception e) { Plugin.Once("shop cards", e); }
            cards.Sort(delegate(int a, int b) { int c = byPrice(a, b); return c != 0 ? c : a.CompareTo(b); });
        }

        // The shop reads a gun's description from the thing hanging on the rack.
        static Interactable Label(int id, GunVisual g)
        {
            Interactable i;
            if (!labels.TryGetValue(id, out i) || i == null)
            {
                GameObject go = new GameObject("Label " + g.Gun.Info.name);
                go.SetActive(false);
                labels[id] = i = go.AddComponent<Interactable>();
                AccessTools.Field(typeof(Interactable), "use").SetValue(i, Interactable.Use.BuyGun);
                AccessTools.Field(typeof(Interactable), "gunSlot").SetValue(i, g.Gun.Kind);
                AccessTools.Field(typeof(Interactable), "title").SetValue(i, g.Gun.Info.name);
            }
            AccessTools.Field(typeof(Interactable), "description").SetValue(i, (g.Gun.Info.about ?? "").Replace("{rounds}", g.Rig.capacity.ToString()));
            return i;
        }

        public static bool BeforeBought(ref Interactable item)
        {
            foreach (KeyValuePair<int, Interactable> l in labels)
            {
                if (item == null || l.Value != item) continue;
                // the same shake and message as for the game's gun that ours is built on
                Interactable real;
                GunShop shop = (GunShop)shopInstance.GetValue(null);
                ((Dictionary<int, Interactable>)shopOnRack.GetValue(shop)).TryGetValue(HunterProfile.KindOf(l.Key), out real);
                item = real;
                return real != null;
            }
            return true;
        }

        static int followed = -1;

        // With more cards than fit, arrow keys and the number slots bring the chosen card into view.
        public static void BeforeCards(GunShop __instance, Rect __0, float __1)
        {
            int chosen = (int)shopChosen.GetValue(__instance);
            if (chosen == followed || Event.current.type != EventType.Layout && Event.current.type != EventType.Repaint) return;
            followed = chosen;
            List<int> cards = (List<int>)shopGuns.GetValue(__instance);
            float gap = 14f * __1, tall = Mathf.Clamp((__0.height - gap * (cards.Count - 1) - 8f * __1) / cards.Count, 136f * __1, 178f * __1);
            float top = cards.IndexOf(chosen) * (tall + gap), all = cards.Count * (tall + gap) - gap + 8f * __1;
            if (all <= __0.height + 1f || top < 0f) return;
            Vector2 at = (Vector2)shopScroll.GetValue(__instance);
            if (top < at.y) at.y = top;
            else if (top + tall + 8f * __1 > at.y + __0.height) at.y = top + tall + 8f * __1 - __0.height;
            shopScroll.SetValue(__instance, at);
        }

        public static void BeforeStage(GunRig gun)
        {
            GunVisual v = gun != null ? gun.GetComponent<GunVisual>() : null;
            if (v == null) return;
            try
            {
                // a copy is made of the gun as it is now: not with its magazine out
                MagazineRig m = gun.GetComponent<MagazineRig>();
                ActionRig a = gun.GetComponent<ActionRig>();
                SemiAutoShotgun holder = m != null && !m.AtHome || a != null && a.Busy ? UnityEngine.Object.FindFirstObjectByType<SemiAutoShotgun>() : null;
                if (holder != null) { holder.Interrupt(); if (m != null) m.Home(); if (a != null) a.Tidy(); }
                v.Ready();
            }
            catch (Exception e) { Plugin.Once("dressing " + v.Gun.Info.name, e); }
        }

        // After a part was swapped: the shop shows a copy of the gun, so it needs a new one. The view stays as it was.
        public static void Redraw(GunVisual v)
        {
            GunShop shop = (GunShop)shopInstance.GetValue(null);
            GunStage stage = shop != null ? (GunStage)shopStage.GetValue(shop) : null;
            if (stage == null) return;
            IDictionary models = (IDictionary)stageModels.GetValue(stage);
            if (!models.Contains(v.Rig)) return;
            object old = models[v.Rig];
            bool here = stageShown.GetValue(stage) == old;
            float at = (float)stageShownAt.GetValue(stage), yaw = (float)stageYaw.GetValue(stage), pitch = (float)stagePitch.GetValue(stage), turned = (float)stageTurnedAt.GetValue(stage);
            models.Remove(v.Rig);
            UnityEngine.Object.Destroy(((Transform)modelRoot.GetValue(old)).gameObject);
            if (!here) return;
            stageShown.SetValue(stage, null);
            shopOnStage.SetValue(shop, -1);
            AccessTools.Method(typeof(GunShop), "SetStage").Invoke(shop, null);
            // no sliding in and no working the action again
            stageShownAt.SetValue(stage, Mathf.Min(at, Time.unscaledTime - 3f));
            stageYaw.SetValue(stage, yaw); stagePitch.SetValue(stage, pitch); stageTurnedAt.SetValue(stage, turned);
            stageThrown.SetValue(stage, true);
            AccessTools.Field(typeof(GunStage), "soundsMade").SetValue(stage, 5);
            AccessTools.Field(typeof(GunShop), "shownAt").SetValue(shop, Time.unscaledTime - 3f);
        }

        // ---- HUD: a number instead of a row of shells that would run out of its box

        public static bool BeforeLoaded(Rect __0, IReadOnlyList<ShellType> __1, float __2)
        {
            if (__1.Count <= 9) return true;
            HudStyle.Text(new Rect(__0.x, __0.y + 4f * __2, __0.width - 26f * __2, 26f * __2), HudStyle.Number(__1.Count), 22f, HudStyle.White, TextAnchor.MiddleRight);
            HudStyle.Box(new Rect(__0.xMax - 21f * __2, __0.y + 8f * __2, 9f * __2, 18f * __2), Interactable.ShellColour(__1[__1.Count - 1]), 1.5f, 3f, new Color(1f, 1f, 1f, 0.85f));
            return false;
        }
    }
}
