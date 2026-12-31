using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HuntGuns
{
    // The new guns on the training range, when playing alone.
    // The range lends the player the game's six guns; the ones without a number are reached by pressing the held gun's number again.
    // Ours are lent the same way, so they join that round. G opens the gun shop's page, to put any gun on any number and to change parts.
    // Nothing has to be handed back: the range runs on a hunter of its own that the game never saves.
    public static class Range
    {
        static FieldInfo use;
        static HunterProfile lent;               // the hunter who has our guns already
        static GameObject rack;
        static bool off;

        public static void Install(Harmony h)
        {
            try
            {
                MethodInfo armed = Need(AccessTools.DeclaredMethod(typeof(TrainingRange), "KeepArmed"), "TrainingRange.KeepArmed");
                MethodInfo keys = Need(AccessTools.DeclaredMethod(typeof(TrainingRange), "ReadKeys"), "TrainingRange.ReadKeys");
                MethodInfo hints = Need(AccessTools.DeclaredMethod(typeof(HuntHud), "DrawHints"), "HuntHud.DrawHints");
                Need(AccessTools.DeclaredField(typeof(TrainingRange), "shotgun"), "TrainingRange.shotgun");
                Need(AccessTools.DeclaredField(typeof(TrainingRange), "look"), "TrainingRange.look");
                Need(AccessTools.DeclaredField(typeof(HuntHud), "hints"), "HuntHud.hints");
                Need(AccessTools.DeclaredField(typeof(HuntHud), "hintsBuilt"), "HuntHud.hintsBuilt");
                use = Need(AccessTools.DeclaredField(typeof(Interactable), "use"), "Interactable.use");
                off = false;
                h.Patch(armed, null, new HarmonyMethod(typeof(Range).GetMethod("AfterArmed")));
                h.Patch(keys, null, new HarmonyMethod(typeof(Range).GetMethod("AfterKeys")));
                h.Patch(hints, new HarmonyMethod(typeof(Range).GetMethod("BeforeHints")));
            }
            catch (Exception e) { Fail(e); }
        }

        static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("the game no longer has " + name);
            return member;
        }

        // From here on the range is as the game made it.
        static void Fail(Exception e)
        {
            off = true;
            Plugin.Once("training range", e);
        }

        static bool Here { get { return !off && !NetSession.IsMultiplayer && TrainingRange.Active; } }

        // After the game lent its six, so that those keep the four numbers.
        public static void AfterArmed(SemiAutoShotgun ___shotgun)
        {
            if (off || ___shotgun == null || HuntEconomy.Instance == null || HuntEconomy.Instance.Player == lent || !Here) return;
            try
            {
                HunterProfile player = HuntEconomy.Instance.Player;
                for (int i = 0; i < 6; i++) if (!player.Owns(i)) return;
                int n = 0;
                foreach (GunVisual v in Cards.All)
                {
                    if (v == null || v.Rig == null) continue;
                    int id = v.Gun.Info.gunId;
                    if (___shotgun.RigIn(id) != v.Rig) continue;
                    if (!player.Owns(id)) ___shotgun.GiveGun(id);
                    n++;
                }
                if (n == 0) return;              // the guns are not made yet
                lent = player;
                Plugin.Log.LogInfo("Training range: " + n + " new guns lent");
            }
            catch (Exception e) { Fail(e); }
        }

        public static void AfterKeys(HunterLook ___look, SemiAutoShotgun ___shotgun)
        {
            Keyboard k = Keyboard.current;
            if (off || k == null || !k.gKey.wasPressedThisFrame || !Here) return;
            try
            {
                if (___look == null || ___shotgun == null || !___look.InputActive || GunShop.IsOpen || TrainingDuel.LocalInDuel) return;
                if (HunterHealth.Player != null && HunterHealth.Player.IsDead) return;
                // The page asks for the rack it was opened from and reads the labels hanging next to it, once, while opening.
                if (rack == null)
                {
                    rack = new GameObject("Range Gun Rack");
                    rack.SetActive(false);
                    GameObject front = new GameObject("Rack");
                    front.transform.SetParent(rack.transform, false);
                    use.SetValue(front.AddComponent<Interactable>(), Interactable.Use.GunShop);
                }
                rack.SetActive(true);
                try { GunShop.Open(rack.GetComponentInChildren<Interactable>(), ___shotgun, ___look); }
                finally { rack.SetActive(false); }
            }
            catch (Exception e) { Fail(e); }
        }

        // "G = Gun shop" in the list of keys, below the range's own.
        public static void BeforeHints(List<System.ValueTuple<string, Texture2D, string>> ___hints, bool ___hintsBuilt)
        {
            if (!___hintsBuilt || ___hints.Count == 0 || !Here) return;
            try
            {
                int after = -1;
                for (int i = 0; i < ___hints.Count; i++)
                {
                    if (___hints[i].Item1 == "G") return;
                    if (___hints[i].Item1 == "Q") after = i;
                }
                if (after >= 0) ___hints.Insert(after + 1, new System.ValueTuple<string, Texture2D, string>("G", null, Loc.T("Gun shop")));
            }
            catch (Exception e) { Fail(e); }
        }
    }
}
