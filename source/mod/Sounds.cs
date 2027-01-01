using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // The new guns' own sounds, from WAV files in the "sounds" folder next to the plugin: <what>_<rifle|pistol>_<1..9>.wav.
    // Any file can be replaced by a real recording of the same name (16 or 24 bit). What is missing is played with the game's sounds.
    // Volumes: the master volume is the AudioListener's, so it counts by itself; shots also follow the game's gunshot volume.
    public static class Sounds
    {
        class Take { public AudioClip Clip; public float[] Data; public int Rate; public float Hit; public string Name; }  // Hit: seconds to the loudest knock

        static readonly Dictionary<string, List<Take>> takes = new Dictionary<string, List<Take>>();
        static readonly Dictionary<string, int> last = new Dictionary<string, int>();
        static readonly FieldInfo chosenKind = typeof(GunInfo).GetField("sounds");     // optional "sounds" in gun.json
        static FieldInfo gunSource, chamberEmpty, stageShown, modelRig, stageEar;
        static ConfigEntry<float> handling, crack;
        static AudioSource copied, menu;
        static AudioSource[] voices;
        static readonly double[] starts = new double[6];                                // when each voice begins, on the audio clock
        static int next;
        static float level;                      // loudness of ours next to the game's bolt; 0 = not measured yet
        static bool takingOut, cyclePlayed;
        static float cycleAt;

        // ---- what the rest of the mod calls

        // A sound of the gun in the player's hands. hitIn: seconds from now until its main knock should be heard; below 0 = start it now.
        // mag_release, mag_out, mag_in, bolt_back, bolt_forward, lock_open, dry; for the guns in Actions: lever_open, lever_close, rbolt_open, rbolt_close,
        // round_in, clip_in, cylinder_open, cylinder_eject, cylinder_load, cylinder_close, hammer, string_draw, string_shot, arrow_in, pour, shot_in, rod_out, ram
        public static void Hands(SemiAutoShotgun gun, string what, float hitIn = -1f)
        {
            try
            {
                if (gun == null) return;
                GunVisual v = Cards.Of(gun.EquippedSlot);
                if (v != null && Own(gun, v.Gun.Info, what, 1f, hitIn)) return;
                AudioSource s = gunSource != null ? gunSource.GetValue(gun) as AudioSource : null;
                float volume;
                AudioClip c = Usual(what, out volume);
                if (s != null && c != null) s.PlayOneShot(c, volume);
            }
            catch (Exception e) { Plugin.Once("sound " + what, e); }
        }

        static AudioSource hum;

        // The motor of a minigun: one loop, higher and louder the faster the barrels turn. No gun, or speed 0: silence.
        public static void Hum(SemiAutoShotgun gun, GunInfo info, float speed)
        {
            try
            {
                if (gun == null || info == null || speed <= 0f) { if (hum != null) hum.Stop(); return; }
                AudioSource from = gunSource != null ? gunSource.GetValue(gun) as AudioSource : null;
                Take t = from != null ? Pick("spin_loop_" + Weight(KindOf(info))) : null;
                if (t == null) return;
                if (hum == null) { hum = Like(from); hum.loop = true; }
                if (hum.clip == null || !hum.isPlaying) { hum.clip = t.Clip; hum.Play(); }
                hum.pitch = 0.35f + 0.65f * speed;
                hum.volume = from.volume * 0.25f * Level() * speed * (handling != null ? Mathf.Clamp(handling.Value, 0f, 2f) : 1f);
            }
            catch (Exception e) { Plugin.Once("sound of the motor", e); }
        }

        // Anywhere in the world, through the game's own voices (distance, echo filter behind the player). The full name, as in "bolt_back_rifle".
        public static bool Play(string name, Vector3 at, float volume, float pitch = 1f)
        {
            Take t = Pick(name);
            if (t == null || HuntAudio.Instance == null) return false;
            HuntAudio.Instance.PlayAt(t.Clip, at, volume, pitch);
            return true;
        }

        // In menus: not in the world, works while the game is paused. The game's own click when there is no file.
        public static void Menu(string name = "part", float volume = 0.3f)
        {
            Take t = Pick(name);
            if (t == null) { UiSound.Click(); return; }
            if (menu == null)
            {
                GameObject o = new GameObject("HuntGuns Menu Sound");
                UnityEngine.Object.DontDestroyOnLoad(o);
                menu = o.AddComponent<AudioSource>();
                menu.playOnAwake = false;
                menu.spatialBlend = 0f;
                menu.ignoreListenerPause = true;
                menu.bypassListenerEffects = true;
            }
            menu.pitch = UnityEngine.Random.Range(0.97f, 1.03f);
            menu.PlayOneShot(t.Clip, volume);
        }

        // Mixes a crack (or a suppressor's thump and the working action) into a gunshot made from the game's shotgun. Returns the new peak.
        public static float Layer(GunInfo gun, bool quiet, float[] mix, int channels, int rate, float peak)
        {
            try
            {
                string kind = KindOf(gun);
                float amount = crack != null ? Mathf.Clamp01(crack.Value) : 0.7f;
                if (peak <= 0f || amount <= 0f || kind == "shotgun" && !quiet) return peak;
                Take t = Pick((quiet ? "quiet_" : "crack_") + Weight(kind));
                if (t == null) return peak;
                int frames = mix.Length / channels, start = 0;
                while (start < frames - 1 && Mathf.Abs(mix[start * channels]) < 0.25f * peak && Mathf.Abs(mix[start * channels + channels - 1]) < 0.25f * peak) start++;
                float step = Tone(gun) * t.Rate / rate;                              // a big bore is deeper
                start = Mathf.Max(0, start - (int)(t.Hit * t.Rate / step));
                float ours = (quiet ? 1.1f : 1.0f) * amount / 0.7f, theirs = (1f - (quiet ? 0.8f : 0.5f) * amount) / peak;
                float cut = 1f - Mathf.Exp(-2f * Mathf.PI * (kind == "pistol" ? 210f : 130f) / rate), less = quiet ? 0f : 0.8f * amount, now = 0f;
                for (int c = 0; c < channels; c++)
                {
                    float low = 0f;
                    for (int i = 0; i < frames; i++)
                    {
                        float v = mix[i * channels + c] * theirs;
                        low += (v - low) * cut;
                        v -= low * less;                                             // less of the shotgun's boom
                        float at = (i - start) * step;
                        int k = (int)at;
                        if (i >= start && k + 1 < t.Data.Length) v += Mathf.Lerp(t.Data[k], t.Data[k + 1], at - k) * ours;
                        v = Mathf.Clamp(v, -3f, 3f);
                        v = v * (27f + v * v) / (27f + 9f * v * v);                  // rounds off the peaks, so the whole shot stays as loud as before
                        mix[i * channels + c] = v;
                        now = Mathf.Max(now, Mathf.Abs(v));
                    }
                }
                return now;
            }
            catch (Exception e) { Plugin.Once("gunshot layer", e); return peak; }
        }

        // "rifle", "pistol" or "shotgun" (the game's gunshot as it is). From gun.json, or worked out.
        public static string KindOf(GunInfo g)
        {
            string said = chosenKind != null ? chosenKind.GetValue(g) as string : null;
            if (!string.IsNullOrEmpty(said)) return said;
            if (g.cartridge == null) return "shotgun";
            return PackGun.Has(g.muzzle) && g.muzzle[2] < 0.25f ? "pistol" : "rifle";
        }

        // The parts of the game that make sounds themselves: dry fire, the bolt after a cancelled reload, the last shot, the shop page.
        public static void Install(Harmony h, ConfigFile config)
        {
            try
            {
                handling = config.Bind("Sounds", "Handling", 1f, "How loud magazines, bolts and slides of the new guns are, 0 to 2.");
                crack = config.Bind("Sounds", "ShotCrack", 0.7f, "How much of our own crack is mixed into the new guns' shots, 0 to 1. 0 = only the game's shotgun, reshaped. Changes count after a restart.");
                Type gun = typeof(SemiAutoShotgun), stage = typeof(GunStage);
                gunSource = AccessTools.Field(gun, "audioSource"); chamberEmpty = AccessTools.Field(gun, "chamberEmpty");
                stageShown = AccessTools.Field(stage, "shown"); stageEar = AccessTools.Field(stage, "ear"); modelRig = AccessTools.Field(AccessTools.Inner(stage, "Model"), "rig");
                h.Patch(AccessTools.Method(gun, "Play"), Mine("BeforePlay"));
                h.Patch(AccessTools.Method(gun, "TakeOut"), Mine("BeforeTakeOut"), null, null, Mine("AfterTakeOut"), null);
                h.Patch(AccessTools.Method(gun, "Fire"), Mine("BeforeFire"), Mine("AfterFire"));
                h.Patch(AccessTools.Method(gun, "CancelReload"), Mine("BeforeCancel"));
                h.Patch(AccessTools.Method(gun, "Interrupt"), Mine("BeforeCancel"));
                h.Patch(AccessTools.Method(stage, "Hear"), Mine("BeforeHear"));
            }
            catch (Exception e) { Plugin.Log.LogError("Some of the new guns keep the game's sounds: " + e); }
        }

        static HarmonyMethod Mine(string name) { return new HarmonyMethod(typeof(Sounds).GetMethod(name)); }

        // ---- patches

        public static bool BeforePlay(SemiAutoShotgun __instance, AudioClip clip, float volume)
        {
            try
            {
                if (clip == null || HuntAudio.Instance == null) return true;
                GunVisual v = Cards.Of(__instance.EquippedSlot);
                if (v == null || !v.Gun.Info.magazine && string.IsNullOrEmpty(v.Gun.Info.action)) return true;
                if (takingOut) return false;                                          // the magazine is heard, not each round
                if (clip == HuntAudio.Instance.PumpRack) return Pick((v.Gun.Info.action == "bolt" ? "rbolt_open_" : "lever_open_") + Weight(KindOf(v.Gun.Info))) == null;     // heard in Actions
                if (clip == HuntAudio.Instance.DryFire) return !Own(__instance, v.Gun.Info, "dry", 1f, -1f);
                if (clip == HuntAudio.Instance.BoltRelease) return !Own(__instance, v.Gun.Info, "bolt_forward", volume, 0.05f);
            }
            catch (Exception e) { Plugin.Once("gun sounds", e); }
            return true;
        }

        // what was about to be heard of a reload that is given up
        public static void BeforeCancel()
        {
            if (voices == null) return;
            for (int i = 0; i < voices.Length; i++) if (voices[i] != null && starts[i] > AudioSettings.dspTime) voices[i].Stop();
        }

        public static void BeforeTakeOut() { takingOut = true; }
        public static void AfterTakeOut() { takingOut = false; }

        public static void BeforeFire(SemiAutoShotgun __instance, out bool __state) { __state = Empty(__instance); }

        // the bolt or slide stays back after the last round
        public static void AfterFire(SemiAutoShotgun __instance, bool __state)
        {
            if (__state || !Empty(__instance)) return;
            GunVisual v = Cards.Of(__instance.EquippedSlot);
            if (v != null && v.Gun.Info.magazine && v.Gun.Info.boltStaysOpen) Hands(__instance, "lock_open", 0.07f);
        }

        static bool Empty(SemiAutoShotgun gun)
        {
            bool[] empty = chamberEmpty != null ? chamberEmpty.GetValue(gun) as bool[] : null;
            int slot = gun.EquippedSlot;
            return empty != null && slot >= 0 && slot < empty.Length && empty[slot];
        }

        // the shop page works the action of the gun it shows: back at 0..0.14 s, forward at 0.42..0.48 s
        public static void BeforeHear(GunStage __instance, int which, float t, float at, ref AudioClip clip)
        {
            try
            {
                GunRig rig = modelRig.GetValue(stageShown.GetValue(__instance)) as GunRig;
                GunInfo g = null;
                if (rig != null) foreach (PackGun p in GunCatalog.Packs) if (p.Info.name == rig.gunName) g = p.Info;
                if (g == null || !g.magazine && string.IsNullOrEmpty(g.action)) return;
                if (t < cycleAt) cyclePlayed = false;
                cycleAt = t;
                string weight = Weight(KindOf(g));
                if (!g.magazine)
                {
                    string first, second;
                    switch (g.action)
                    {
                        case "lever": first = "lever_open_"; second = "lever_close_"; break;
                        case "bolt": first = "rbolt_open_"; second = "rbolt_close_"; break;
                        case "revolver": first = "cylinder_open_"; second = "cylinder_close_"; break;
                        case "crossbow": first = "string_shot_"; second = "arrow_in_"; break;
                        default: first = second = "hammer_"; break;
                    }
                    // a pump is one sound in the game, here it is two
                    if (which == 0 && (g.action == "lever" || g.action == "bolt") && !cyclePlayed && t >= 0.26f)
                    {
                        cyclePlayed = true;
                        if (t < 0.5f) Play(second + weight, (Vector3)stageEar.GetValue(__instance), 0.5f, Tone(g));
                    }
                    Take own = t >= at ? Pick((which == 0 ? first : second) + weight) : null;
                    if (own != null) clip = own.Clip;
                    return;
                }
                if (!cyclePlayed && t >= 0.04f)
                {
                    cyclePlayed = true;
                    if (t < 0.2f) Play("bolt_back_" + weight, (Vector3)stageEar.GetValue(__instance), 0.35f, Tone(g));
                }
                if (t < at) return;
                Take forward = Pick("bolt_forward_" + weight);
                if (forward != null) clip = forward.Clip;
            }
            catch (Exception e) { Plugin.Once("shop sounds", e); }
        }

        // ---- playing

        static string Weight(string kind) { return kind == "pistol" ? "pistol" : "rifle"; }

        // the same recording a little higher or lower, so that two guns of a kind do not sound alike
        static float Tone(GunInfo g)
        {
            switch (g.id)
            {
                case "ak": return 0.94f;
                case "ar15": return 1.05f;
                case "saiga": return 0.90f;
                case "glock": return 1.07f;
                case "m1911": return 0.96f;
                case "deagle": return 0.84f;
                case "henry": return 1.03f;
                case "kar98k": return 0.98f;
                case "barrett": return 0.76f;
                case "ppsh": return 1.10f;
                case "m134": return 0.97f;
                case "python": return 0.90f;
                case "blunderbuss": return 0.92f;
                default: return 1f;
            }
        }

        // next to the bolt slamming home
        static float Loudness(string what)
        {
            switch (what)
            {
                case "mag_release": return 0.30f;
                case "mag_out": return 0.42f;
                case "mag_in": return 0.70f;
                case "bolt_back": return 0.70f;
                case "lock_open": return 0.55f;
                case "dry": return 0.45f;
                case "lever_open": case "rbolt_open": return 0.75f;
                case "lever_close": case "rbolt_close": return 0.85f;
                case "round_in": case "arrow_in": return 0.50f;
                case "clip_in": case "cylinder_load": case "cylinder_close": return 0.70f;
                case "cylinder_open": case "cylinder_eject": return 0.50f;
                case "hammer": return 0.32f;
                case "string_draw": case "rod_out": return 0.45f;
                case "string_shot": return 1.10f;
                case "pour": case "shot_in": return 0.35f;
                case "ram": return 0.55f;
                default: return 1f;
            }
        }

        // what the mod played before it had sounds of its own
        static AudioClip Usual(string what, out float volume)
        {
            HuntAudio a = HuntAudio.Instance;
            volume = 1f;
            if (a == null) return null;
            switch (what)
            {
                case "mag_out": volume = 0.22f; return a.ShellInsert;
                case "mag_in": volume = 0.30f; return a.ShellInsert;
                case "bolt_forward": return a.BoltRelease;
                case "dry": case "string_shot": volume = 0.8f; return a.DryFire;
                case "round_in": case "clip_in": case "cylinder_load": case "arrow_in": case "shot_in": volume = 0.30f; return a.ShellInsert;
                case "cylinder_open": volume = 0.6f; return a.BreakOpen;
                case "cylinder_close": volume = 0.6f; return a.BreakClose;
                default: return null;
            }
        }

        static bool Own(SemiAutoShotgun gun, GunInfo info, string what, float volume, float hitIn)
        {
            Take t = Pick(what + "_" + Weight(KindOf(info)));
            AudioSource v = t != null ? Voice(gun) : null;
            if (v == null) return false;
            v.Stop();
            v.clip = t.Clip;
            v.pitch = Tone(info) * UnityEngine.Random.Range(0.97f, 1.03f);
            v.volume = copied.volume * volume * Loudness(what) * Level() * (handling != null ? Mathf.Clamp(handling.Value, 0f, 2f) : 1f);
            float wait = hitIn < 0f ? 0f : hitIn - t.Hit / v.pitch;
            v.timeSamples = wait < 0f ? Mathf.Clamp((int)((-wait * v.pitch - 0.004f) * t.Rate), 0, t.Data.Length - 1) : 0;     // too late for the beginning
            double now = AudioSettings.dspTime;
            starts[next] = now + (hitIn < 0f ? t.Hit / v.pitch : hitIn);       // when it is heard to hit: until then it can be called off
            if (wait > 0f) v.PlayScheduled(now + wait); else v.Play();
            return true;
        }

        // Our own voices beside the gun's, set up like it, because each sound has its own pitch and start.
        static AudioSource Voice(SemiAutoShotgun gun)
        {
            AudioSource from = gunSource != null ? gunSource.GetValue(gun) as AudioSource : null;
            if (from == null) return null;
            if (from != copied || voices == null || voices[0] == null)
            {
                copied = from;
                voices = new AudioSource[starts.Length];
                for (int i = 0; i < voices.Length; i++) voices[i] = Like(from);
            }
            next = (next + 1) % voices.Length;
            return voices[next];
        }

        static AudioSource Like(AudioSource from)
        {
            AudioSource s = from.gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.outputAudioMixerGroup = from.outputAudioMixerGroup;
            s.priority = from.priority;
            s.spatialBlend = from.spatialBlend;
            s.spread = from.spread;
            s.rolloffMode = from.rolloffMode;
            s.minDistance = from.minDistance;
            s.maxDistance = from.maxDistance;
            s.dopplerLevel = from.dopplerLevel;
            s.reverbZoneMix = from.reverbZoneMix;
            s.bypassEffects = from.bypassEffects;
            s.bypassListenerEffects = from.bypassListenerEffects;
            s.bypassReverbZones = from.bypassReverbZones;
            s.ignoreListenerPause = from.ignoreListenerPause;
            return s;
        }

        // Our bolt is made as loud as the game's, and everything else follows it.
        static float Level()
        {
            if (level > 0f) return level;
            level = 0.6f;
            try
            {
                Take ours = Pick("bolt_forward_rifle");
                AudioClip game = HuntAudio.Instance != null ? HuntAudio.Instance.BoltRelease : null;
                if (ours == null || game == null || game.samples == 0) return level;
                float[] a = new float[game.samples * game.channels];
                if (!game.GetData(a, 0)) return level;
                float theirs = Loudest(a, game.frequency * game.channels);
                if (theirs > 0.001f) level = Mathf.Clamp(theirs / Loudest(ours.Data, ours.Rate), 0.12f, 1f);
                Plugin.Log.LogDebug("gun sounds: the game's bolt " + theirs + ", ours plays at " + level);
            }
            catch (Exception e) { Plugin.Once("loudness", e); }
            return level;
        }

        // the loudest 40 ms (RMS)
        static float Loudest(float[] a, int perSecond)
        {
            int w = Mathf.Max(1, Mathf.Min(a.Length, perSecond / 25));
            double sum = 0, most = 0;
            for (int i = 0; i < a.Length; i++)
            {
                sum += (double)a[i] * a[i];
                if (i >= w) sum -= (double)a[i - w] * a[i - w];
                if (sum > most) most = sum;
            }
            return Mathf.Sqrt((float)(most / w));
        }

        // ---- files

        // one of the takes, never the same twice running
        static Take Pick(string name)
        {
            List<Take> list;
            if (!takes.TryGetValue(name, out list)) takes[name] = list = Load(name);
            if (list.Count == 0) return null;
            int before, now = UnityEngine.Random.Range(0, list.Count);
            if (list.Count > 1 && last.TryGetValue(name, out before) && now == before) now = (now + 1) % list.Count;
            last[name] = now;
            Take t = list[now];
            if (t.Clip == null)
            {
                t.Clip = AudioClip.Create("HuntGuns " + t.Name, t.Data.Length, 1, t.Rate, false);
                t.Clip.SetData(t.Data, 0);
                t.Clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            return t;
        }

        static List<Take> Load(string name)
        {
            List<Take> list = new List<Take>();
            string folder = Path.Combine(Path.GetDirectoryName(typeof(Sounds).Assembly.Location), "sounds");
            for (int i = 1; i <= 9; i++)
            {
                string file = Path.Combine(folder, name + "_" + i + ".wav");
                try { if (File.Exists(file)) { Take t = Read(File.ReadAllBytes(file)); t.Name = name + "_" + i; list.Add(t); } }
                catch (Exception e) { Plugin.Log.LogWarning(Path.GetFileName(file) + " cannot be used: " + e.Message); }
            }
            return list;
        }

        // plain PCM, 16 or 24 bit; stereo is made mono
        static Take Read(byte[] b)
        {
            if (b.Length < 44 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WAVE") throw new InvalidDataException("not a WAV file");
            int format = 0, channels = 0, rate = 0, bits = 0;
            for (long at = 12; at + 8 <= b.Length; )
            {
                int p = (int)at;
                string id = Encoding.ASCII.GetString(b, p, 4);
                long size = BitConverter.ToUInt32(b, p + 4);
                p += 8;
                if (id == "fmt " && p + 16 <= b.Length)
                {
                    format = BitConverter.ToUInt16(b, p); channels = BitConverter.ToUInt16(b, p + 2); rate = BitConverter.ToInt32(b, p + 4); bits = BitConverter.ToUInt16(b, p + 14);
                    if (format == 0xFFFE && size >= 26 && p + 26 <= b.Length) format = BitConverter.ToUInt16(b, p + 24);
                }
                else if (id == "data")
                {
                    if (format != 1 || bits != 16 && bits != 24 || channels < 1 || rate < 8000) throw new InvalidDataException("only 16 or 24 bit PCM");
                    int one = bits / 8, frame = one * channels, n = (int)(Math.Min(size, b.Length - p) / frame);
                    if (n < 16) throw new InvalidDataException("empty");
                    Take t = new Take();
                    t.Rate = rate;
                    t.Data = new float[n];
                    float peak = 0f;
                    for (int i = 0; i < n; i++)
                    {
                        float v = 0f;
                        for (int c = 0; c < channels; c++)
                        {
                            int q = p + i * frame + c * one;
                            v += bits == 16 ? BitConverter.ToInt16(b, q) / 32768f : ((sbyte)b[q + 2] << 16 | b[q + 1] << 8 | b[q]) / 8388608f;
                        }
                        t.Data[i] = v /= channels;
                        peak = Mathf.Max(peak, Mathf.Abs(v));
                    }
                    int hit = 0;
                    while (hit < n - 1 && Mathf.Abs(t.Data[hit]) < 0.7f * peak) hit++;
                    t.Hit = hit / (float)rate;
                    return t;
                }
                at = p + size + (size & 1);
            }
            throw new InvalidDataException("no sound in it");
        }
    }
}
