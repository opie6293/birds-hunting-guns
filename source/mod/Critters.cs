using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HuntGuns
{
    // Seagulls, parrots and the UFO. Only when playing alone.
    // The birds are the game's own birds in other clothes (CritterBirds), the UFO is a boss of our own (Ufo).
    public static class Critters
    {
        internal static string Root;
        internal static bool Testing { get { return testKeys != null && testKeys.Value; } }
        static ConfigEntry<bool> testKeys;
        static bool birds;
        internal static bool UfoOn;

        public static void Install(Harmony h, ConfigFile config, string root)
        {
            Root = root;
            ConfigEntry<bool> gulls = config.Bind("New birds", "Seagulls", true, "Seagulls fly over the two lakes and land on the water. Only when playing alone.");
            ConfigEntry<bool> parrots = config.Bind("New birds", "Parrots", true, "Now and then a parrot strays over the hunting ground. It is worth a lot. Only when playing alone.");
            ConfigEntry<bool> ufo = config.Bind("New birds", "Ufo", true, "Once in a long while a flying saucer visits one of the two lakes. Only when playing alone.");
            testKeys = config.Bind("New birds", "TestKeys", false, "For testing the mod: F6 calls seagulls, F7 a parrot and F8 the flying saucer.");
            if (!gulls.Value && !parrots.Value && !ufo.Value) return;

            h.Patch(Need(AccessTools.DeclaredMethod(typeof(DuckSpawner), "Start"), "DuckSpawner.Start"), null, new HarmonyMethod(typeof(Critters), "AfterSpawnerStart"));
            if (gulls.Value || parrots.Value)
            {
                try { CritterBirds.Install(h, gulls.Value, parrots.Value); birds = true; }
                catch (Exception e) { Plugin.Once("the new birds are switched off", e); }
            }
            if (ufo.Value)
            {
                try { Ufo.Install(h); UfoOn = true; }
                catch (Exception e) { Plugin.Once("the flying saucer is switched off", e); }
            }
        }

        // An explosion anywhere, with the numbers of Explosives.Blast (power 1 is a hand grenade). True if it hit the flying saucer.
        // Birds are not looked for here: the ones who make the explosion do that, and ours are ordinary birds to them.
        public static bool BlastHit(Vector3 at, float radius, float power)
        {
            try { return UfoOn && !NetSession.IsMultiplayer && Ufo.Current != null && Ufo.Current.Blast(at, radius, power); }
            catch (Exception e) { Plugin.Once("explosion at the flying saucer", e); return false; }
        }

        // Every map with flying birds has one spawner; what we add lives and dies with it.
        public static void AfterSpawnerStart(DuckSpawner __instance)
        {
            try { __instance.gameObject.AddComponent<CritterDirector>().Birds = birds; }
            catch (Exception e) { Plugin.Once("new birds on this map", e); }
        }

        internal static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("the game no longer has " + name);
            return member;
        }

        internal static void Trace(string what) { if (Testing) Plugin.Log.LogInfo("[critters] " + what); }

        // The numbers of one model, from props/<id>/prop.json. Everything in there is optional.
        internal static T Settings<T>(string id) where T : new()
        {
            string path = Path.Combine(Path.Combine(PropModel.Root, id), "prop.json");
            try { if (File.Exists(path)) return Json.Read<T>(path); }
            catch (Exception e) { Plugin.Once("settings of " + id, e); }
            return new T();
        }

        // ---- sounds: <plugin>/sounds/<name>_<1..9>.wav, 16 bit, one channel. Without a file there is silence or the game's own sound.
        static readonly Dictionary<string, AudioClip[]> clips = new Dictionary<string, AudioClip[]>();

        internal static AudioClip Clip(string name)
        {
            AudioClip[] all;
            if (!clips.TryGetValue(name, out all))
            {
                List<AudioClip> found = new List<AudioClip>();
                for (int i = 1; i <= 9; i++)
                {
                    string file = Path.Combine(Path.Combine(Root, "sounds"), name + "_" + i + ".wav");
                    try { if (File.Exists(file)) found.Add(Wave(file, name + "_" + i)); }
                    catch (Exception e) { Plugin.Once("sound " + name, e); }
                }
                clips[name] = all = found.ToArray();
            }
            return all.Length == 0 ? null : all[UnityEngine.Random.Range(0, all.Length)];
        }

        static AudioClip Wave(string file, string name)
        {
            byte[] b = File.ReadAllBytes(file);
            if (b.Length < 44 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF") throw new InvalidDataException("not a wave file: " + file);
            int rate = 0;
            for (int at = 12; at + 8 <= b.Length;)
            {
                string what = Encoding.ASCII.GetString(b, at, 4);
                int size = BitConverter.ToInt32(b, at + 4);
                at += 8;
                if (what == "fmt ")
                {
                    if (BitConverter.ToInt16(b, at) != 1 || BitConverter.ToInt16(b, at + 2) != 1 || BitConverter.ToInt16(b, at + 14) != 16) throw new InvalidDataException("16 bit, one channel expected: " + file);
                    rate = BitConverter.ToInt32(b, at + 4);
                }
                else if (what == "data" && rate > 0)
                {
                    float[] f = new float[Math.Min(size, b.Length - at) / 2];
                    for (int i = 0; i < f.Length; i++) f[i] = BitConverter.ToInt16(b, at + 2 * i) / 32768f;
                    AudioClip c = AudioClip.Create("HuntGuns " + name, f.Length, 1, rate, false);
                    c.SetData(f, 0);
                    c.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    return c;
                }
                at += size + (size & 1);
            }
            throw new InvalidDataException("no sound in " + file);
        }

        // ---- the picture of something: props/<id>/icon.png, or one drawn here from the model
        internal static Texture2D Picture(string id, Func<Texture2D> draw)
        {
            try
            {
                Texture2D t = GunModel.Icon(Path.Combine(Path.Combine(PropModel.Root, id), "icon.png"));
                return t != null ? t : draw();
            }
            catch (Exception e) { Plugin.Once("picture of " + id, e); return null; }
        }
    }

    // One on each map: decides when our birds and the flying saucer come.
    public class CritterDirector : MonoBehaviour
    {
        internal bool Birds;
        DuckSpawner spawner;
        bool online;
        float age;

        void Start()
        {
            spawner = GetComponent<DuckSpawner>();
            CritterBirds.NewMap();
        }

        void Update()
        {
            try { Run(Time.deltaTime); }
            catch (Exception e) { Plugin.Once("new birds", e); enabled = false; if (Ufo.Current != null) Ufo.Current.Dismiss(); CritterBirds.SendHome(); }
        }

        void Run(float dt)
        {
            if (NetSession.IsMultiplayer)
            {
                // the owner opened the hunt to friends, whose games do not know ours
                if (!online) { CritterBirds.SendHome(); if (Ufo.Current != null) Ufo.Current.Dismiss(); }
                online = true;
                return;
            }
            online = false;
            if (dt <= 0f || LoadingScreen.Showing || TrainingRange.Active) return;
            age += dt;
            // the models need the game's gun material, which is there a moment after the map
            if (age < 0.5f || PropModel.Like == null) return;
            if (Birds) CritterBirds.Tick(spawner, dt);
            if (Critters.UfoOn) Ufo.Schedule(dt);
            if (Critters.Testing) Keys();
        }

        void Keys()
        {
            Keyboard k = Keyboard.current;
            if (k == null) return;
            if (Birds && k.f6Key.wasPressedThisFrame) Say(CritterBirds.Call(spawner, 0), "Seagulls are on their way.", "No seagulls on this map.");
            if (Birds && k.f7Key.wasPressedThisFrame) Say(CritterBirds.Call(spawner, 1), "A parrot is on its way.", "No parrots on this map.");
            if (Critters.UfoOn && k.f8Key.wasPressedThisFrame) Say(Ufo.Summon(), "The flying saucer is on its way.", "The flying saucer cannot come now.");
        }

        static void Say(bool done, string yes, string no) { HuntHud.Notice(done ? yes : no); Critters.Trace(done ? yes : no); }

        void OnDestroy() { CritterBirds.Forget(spawner); }
    }
}
