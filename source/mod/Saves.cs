using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // Keeps save files valid for the game without the mod: no gun is written with more rounds than the game's own gun holds.
    static class Saves
    {
        static readonly Dictionary<int, int> capacity = new Dictionary<int, int>();

        public static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(HunterProfile), "ToData"), null, new HarmonyMethod(typeof(Saves).GetMethod("AfterToData")));
        }

        public static void Remember(GunRig rig, int kind) { if (!capacity.ContainsKey(kind)) capacity[kind] = rig.capacity; }

        public static int Vanilla(int kind)
        {
            int c;
            return capacity.TryGetValue(kind, out c) ? c : 5;
        }

        public static void AfterToData(ProfileData __result)
        {
            try
            {
                if (__result == null) return;
                __result.gun = Trim(__result, __result.gun, 0);
                __result.gun1 = Trim(__result, __result.gun1, 1);
                __result.gun2 = Trim(__result, __result.gun2, 2);
                __result.gun3 = Trim(__result, __result.gun3, 3);
                __result.gun4 = Trim(__result, __result.gun4, 4);
                __result.gun5 = Trim(__result, __result.gun5, 5);
                if (__result.copies != null) foreach (CopyGun c in __result.copies) c.shells = Trim(__result, c.shells, HunterProfile.KindOf(c.gun));
            }
            catch (Exception e) { Plugin.Once("save", e); }
        }

        // the rounds that do not fit go back to the pouch; only the written copy changes
        static int[] Trim(ProfileData data, int[] shells, int kind)
        {
            int fits;
            if (shells == null || !capacity.TryGetValue(kind, out fits) || shells.Length <= fits || data.pouch == null) return shells;
            int[] kept = new int[fits];
            Array.Copy(shells, kept, fits);
            for (int i = fits; i < shells.Length; i++) if (shells[i] >= 0 && shells[i] < data.pouch.Length) data.pouch[shells[i]]++;
            return kept;
        }
    }
}
