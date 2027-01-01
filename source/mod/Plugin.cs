using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // Adds guns to the gun shop, next to the game's own.
    [BepInPlugin("local.birdshunting.rifles", "Birds Hunting Guns", "0.7.0")]
    public class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        public static ConfigEntry<bool> RealMagazines;
        static readonly HashSet<string> told = new HashSet<string>();

        // logs a problem the first time only
        public static void Once(string where, Exception e) { if (told.Add(where)) Log.LogError(where + ": " + e); }

        static void Part(string what, Action install)
        {
            try { install(); }
            catch (Exception e) { Log.LogError(what + " are switched off: " + e); }
        }

        void Awake()
        {
            Log = Logger;
            ConfigEntry<bool> on = Config.Bind("Guns", "NewGuns", true, "Adds the new guns to the gun shop.");
            RealMagazines = Config.Bind("Guns", "RealMagazineSizes", true, "The new guns hold as many rounds as the real ones. Off: as many as the game's gun they are built on (2 to 7).");
            if (!on.Value) return;
            Harmony h = new Harmony("local.birdshunting.rifles");
            try
            {
                Stopwatch w = Stopwatch.StartNew();
                GunCatalog.Load(Path.GetDirectoryName(Info.Location), Config);
                List<string> names = new List<string>();
                foreach (CustomGun g in GunCatalog.All) names.Add(g.Name);
                Log.LogInfo(names.Count + " guns loaded in " + w.ElapsedMilliseconds + " ms: " + string.Join(", ", names.ToArray()));
                if (names.Count == 0) return;
                Online.Install(Config);
                Saves.Install(h);
                MagazineReload.Install(h);
                Rounds.Install(h);
                Cards.Install(h);
                Feel.Install(h);
                Sounds.Install(h, Config);
                Ammo.Install(h, Config, Path.GetDirectoryName(Info.Location));
                AutoFire.Install(h, Config);
                Hands.Install(h);
                Details.Install(h);
                Bullets.Install(h, Config);
            }
            catch (Exception e)
            {
                h.UnpatchSelf();
                Log.LogError("The new guns are switched off, the game runs as usual: " + e);
                return;
            }
            // each of these can fail without taking the guns with it
            string root = Path.GetDirectoryName(Info.Location);
            PropModel.Root = Path.Combine(root, "props");
            Part("The new ways to fire and reload", delegate { Actions.Install(h, Config, root); });
            Part("The scope", delegate { Scope.Install(h); });
            Part("Rockets and grenades", delegate { Explosives.Install(h, Config, root); });
            Part("The new guns in the hands of other hunters", delegate { Carried.Install(h); });
            Part("The new props", delegate { Props.Install(h, Config, root); });
            Part("The new birds", delegate { Critters.Install(h, Config, root); });
            try { Range.Install(h); }
            catch (Exception e) { Log.LogError("The new guns are not on the training range: " + e); }
            try { Icons.Install(h); }
            catch (Exception e) { Log.LogError("The gun pictures stay as they are: " + e); }
            try { gameObject.AddComponent<CustomizeMenu>(); }
            catch (Exception e) { Log.LogError("The customize menu could not be added: " + e); }
        }
    }
}
