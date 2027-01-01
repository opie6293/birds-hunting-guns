using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // A scope that brings things nearer. Looking down a real tube from a hand's breadth away shows a hole the size of a coin, so while the eye is
    // at the scope the tube is drawn short, the rest of the gun is not drawn (it would stand in the picture) and the view narrows.
    // Only what the player sees changes; the shot is the same with or without it.
    public static class Scope
    {
        static FieldInfo zoomField, aimField;
        static ViewmodelAnimator view;
        static GunVisual held;
        static float plain = -1f;                // the game's own zoom when aiming
        static bool off;

        public static void Install(Harmony h)
        {
            zoomField = Need(AccessTools.Field(typeof(HunterLook), "aimZoom"), "HunterLook.aimZoom");
            aimField = Need(AccessTools.Field(typeof(ViewmodelAnimator), "aimBlend"), "ViewmodelAnimator.aimBlend");
            h.Patch(Need(AccessTools.Method(typeof(ViewmodelAnimator), "SetRig"), "ViewmodelAnimator.SetRig"), null, Mine("AfterRig"));
            h.Patch(Need(AccessTools.Method(typeof(ViewmodelAnimator), "UpdateAction"), "ViewmodelAnimator.UpdateAction"), null, Mine("AfterUpdateAction"));
            h.Patch(Need(AccessTools.Method(typeof(HunterLook), "ReadMouse"), "HunterLook.ReadMouse"), null, Mine("AfterMouse"));
            h.Patch(Need(AccessTools.Method(typeof(HunterLook), "Update"), "HunterLook.Update"), Mine("BeforeLook"));
        }

        static HarmonyMethod Mine(string name) { return new HarmonyMethod(typeof(Scope).GetMethod(name)); }
        static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("the game no longer has " + name);
            return member;
        }

        static PartData Sight
        {
            get
            {
                if (off || held == null || held.Gun == null) return null;
                PartData sight = held.Gun.Part("Sight");
                return sight != null && sight.zoom > 0f && sight.zoom < 1f ? sight : null;
            }
        }

        public static void AfterRig(ViewmodelAnimator __instance, GunRig next)
        {
            try
            {
                GunVisual now = next != null ? next.GetComponent<GunVisual>() : null;
                if (held != null && held != now) held.Through(0f, 1f);
                held = now; view = __instance;
            }
            catch (Exception e) { Fail(e); }
        }

        public static void AfterUpdateAction(ViewmodelAnimator __instance)
        {
            if (off || held == null || !ReferenceEquals(__instance, view)) return;
            try
            {
                PartData sight = Sight;
                held.Through(sight != null ? Mathf.Clamp01((float)aimField.GetValue(view)) : 0f, sight != null && sight.squash > 0f ? sight.squash : 1f);
            }
            catch (Exception e) { Fail(e); }
        }

        public static void BeforeLook(HunterLook __instance)
        {
            if (off) return;
            try
            {
                if (plain < 0f) plain = (float)zoomField.GetValue(__instance);
                PartData sight = Sight;
                zoomField.SetValue(__instance, sight != null ? sight.zoom : plain);
            }
            catch (Exception e) { Fail(e); }
        }

        // the hand must be as much calmer as things are nearer
        public static void AfterMouse(HunterLook __instance, ref Vector2 __result)
        {
            if (off || plain <= 0f || !__instance.IsAiming) return;
            PartData sight = Sight;
            if (sight != null) __result *= sight.zoom / plain;
        }

        static void Fail(Exception e)
        {
            if (off) return;
            off = true;
            Plugin.Once("the scope", e);
            try { if (held != null) held.Through(0f, 1f); } catch (Exception again) { Plugin.Once("the scope, putting back", again); }
            try { foreach (HunterLook l in UnityEngine.Object.FindObjectsByType<HunterLook>(FindObjectsInactive.Include, FindObjectsSortMode.None)) if (plain > 0f) zoomField.SetValue(l, plain); } catch (Exception again) { Plugin.Once("the scope, putting the view back", again); }
        }
    }
}
