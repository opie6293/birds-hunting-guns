using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // The sound of full auto. The first shot is the whole gunshot, as always. When the next one follows at once, it cuts the one before off at the
    // very moment its own crack begins, so there is never more than one gunshot to be heard: no pile of tails, and a burst is no louder than its shots.
    // The shots that follow have a shorter body. Nobody knows which shot is the last one, so each of them has its tail and its echo: the last one keeps them.
    // Only our full auto guns and only when playing alone. If anything here fails, the shots sound as they did without it.
    public static class AutoFire
    {
        class Take { public AudioClip Whole, Short; public float Hit; }                 // Hit: seconds to the crack
        class Set { public readonly List<Take> Takes = new List<Take>(); public List<AudioClip> From; public int Last = -1; public bool Done; }

        const int Variations = 6;
        const float Bed = 0.2f;                  // how loud the body may still be next to the crack once the bolt is half way (-14 dB)
        const float Late = 0.06f;                // a shot this much later than the gun can fire is still part of the burst (slow frames)

        static ConfigEntry<bool> on;
        static ConfigEntry<float> follow;
        static FieldInfo gunSource, shaping;
        static Func<GunVisual, bool> isQuiet;
        static Func<AudioClip, float, float, bool, AudioClip> shape;
        static readonly Dictionary<PackGun, Set[]> sets = new Dictionary<PackGun, Set[]>();

        static GunVisual firing, lastGun;        // firing: only while one of the full auto guns fires
        static SemiAutoShotgun shooter;
        static bool quiet, first;                // first: the shot that is heard is the first of a burst, or a single one
        static float lastShot = -10f, nextLook;
        static double strike;                    // when the last crack is heard, on the audio clock

        static AudioSource copied, playing;
        static readonly AudioSource[] voices = new AudioSource[8];
        static int voice;
        static double block;                     // the audio is made in pieces this long

        static int echoFrom = -1, echoVoice = -1;
        static double echoUntil;

        public static void Install(Harmony h, ConfigFile config)
        {
            on = config.Bind("Sounds", "CleanBursts", true, "Full auto: every shot ends the sound of the one before, one tail and one echo follow the last shot. Off: every shot rings out in full.");
            follow = config.Bind("Sounds", "BurstVolume", 0.8f, "Full auto: how loud the shots after the first one are, 0.3 to 1.");
            try
            {
                Type gun = typeof(SemiAutoShotgun);
                gunSource = Need(AccessTools.Field(gun, "audioSource"), "SemiAutoShotgun.audioSource");
                shaping = Need(AccessTools.Field(typeof(Feel), "firing"), "Feel.firing");
                isQuiet = (Func<GunVisual, bool>)Delegate.CreateDelegate(typeof(Func<GunVisual, bool>), Need(AccessTools.Method(typeof(Feel), "Quiet", new Type[] { typeof(GunVisual) }), "Feel.Quiet"));
                shape = (Func<AudioClip, float, float, bool, AudioClip>)Delegate.CreateDelegate(typeof(Func<AudioClip, float, float, bool, AudioClip>), Need(AccessTools.Method(typeof(Feel), "Shape"), "Feel.Shape"));
                MethodInfo fire = Need(AccessTools.Method(gun, "Fire"), "SemiAutoShotgun.Fire"), update = Need(AccessTools.Method(gun, "Update"), "SemiAutoShotgun.Update");
                MethodInfo pick = Need(AccessTools.Method(typeof(HuntAudio), "GunshotOf"), "HuntAudio.GunshotOf"), own = Need(AccessTools.Method(typeof(HuntAudio), "OwnShot"), "HuntAudio.OwnShot");
                h.Patch(own, Mine("BeforeOwnShot"), Mine("AfterOwnShot"));
                h.Patch(update, null, Mine("AfterUpdate"));
                h.Patch(pick, Mine("BeforeGunshot"));
                h.Patch(fire, Mine("BeforeFire"), null, null, Mine("AfterFire"), null);     // last: without it the others do nothing
            }
            catch (Exception e) { Plugin.Log.LogError("Full auto sounds as before, every shot rings out: " + e); }
        }

        static HarmonyMethod Mine(string name) { return new HarmonyMethod(typeof(AutoFire).GetMethod(name)); }

        static T Need<T>(T member, string name) where T : class
        {
            if (member == null) throw new MissingMemberException("there is no " + name);
            return member;
        }

        static GunVisual Held(SemiAutoShotgun gun)
        {
            if (!on.Value || Online.Plain) return null;
            GunVisual v = Cards.Of(gun.EquippedSlot);
            return v != null && v.Gun.Info.fullAuto ? v : null;
        }

        // ---- one shot

        public static void BeforeFire(SemiAutoShotgun __instance) { firing = Held(__instance); shooter = __instance; }
        public static void AfterFire() { firing = null; }

        // The game asks which gunshot to play. We play it ourselves and answer: none.
        public static bool BeforeGunshot(ref AudioClip __result)
        {
            if (firing == null) return true;
            try { if (!Shoot(firing)) return true; }
            catch (Exception e) { Plugin.Once("full auto sound", e); return true; }
            __result = null;
            return false;
        }

        static bool Shoot(GunVisual v)
        {
            float cycle = v.Rig.cycleTime;
            bool again = v == lastGun && playing != null && Time.time - lastShot < cycle + Late;
            lastShot = Time.time; lastGun = v;
            if (!again) quiet = isQuiet(v);
            Set s = Of(v.Gun, quiet);
            if (s.Takes.Count == 0) Build(s, v);                                      // fired before anything was ready
            AudioSource from = gunSource.GetValue(shooter) as AudioSource;
            if (s.Takes.Count == 0 || from == null) return false;

            int n = UnityEngine.Random.Range(0, s.Takes.Count);
            if (n == s.Last) n = (n + 1) % s.Takes.Count;                              // never the same twice running
            s.Last = n;
            Take t = s.Takes[n];
            if (t.Whole == null) { s.Takes.Clear(); s.From = null; s.Done = false; return false; }     // one of the game's own, gone with its map

            Voices(from);
            AudioSource before = playing, a = voices[voice = (voice + 1) % voices.Length];
            a.Stop();
            a.clip = again ? t.Short : t.Whole;
            a.pitch = UnityEngine.Random.Range(0.97f, 1.03f) * (1f - 0.07f * SemiAutoShotgun.LastShotPower);
            a.volume = from.volume * GameSettings.GunshotVolume * (again ? Mathf.Clamp(follow.Value, 0.3f, 1f) * UnityEngine.Random.Range(0.94f, 1f) : 1f);
            double now = AudioSettings.dspTime, hit = t.Hit / a.pitch;
            if (again)
            {
                // Frames and audio blocks come unevenly. The cracks are put exactly one cycle apart, as early as that can be done.
                double soonest = now + block + 0.005 + hit, even = strike + cycle;
                strike = even > soonest && even < soonest + 0.05 ? even : soonest;
                a.PlayScheduled(strike - hit);
                before.SetScheduledEndTime(strike);
                if (first) before.volume *= 0.35f;                                     // the whole shot is still loud: makes room for the second crack
            }
            else
            {
                strike = now + hit;
                a.Play();
            }
            a.SetScheduledEndTime(strike - hit + a.clip.length / a.pitch + 1.0);       // forget the end this voice was given the last time
            playing = a; first = !again;

            if (again) StopEcho();
            else echoVoice = -1;                                                       // the echo of an earlier burst or shot is left alone
            return true;
        }

        // Our own voices, set up like the gun's: each shot has its own pitch, volume and end.
        static void Voices(AudioSource from)
        {
            if (from == copied && voices[0] != null) return;
            copied = from; playing = null;
            int size, count;
            AudioSettings.GetDSPBufferSize(out size, out count);
            block = size / (double)Mathf.Max(8000, AudioSettings.outputSampleRate);
            for (int i = 0; i < voices.Length; i++)
            {
                AudioSource s = voices[i] = from.gameObject.AddComponent<AudioSource>();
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
            }
        }

        // ---- one echo for a burst: every shot takes back the one before, which has not come back from the hills yet

        public static void BeforeOwnShot(int ___next) { echoFrom = firing != null ? ___next : -1; }

        public static void AfterOwnShot(AudioSource[] ___pool, double[] ___busyUntil, int ___next)
        {
            if (firing == null || echoFrom < 0 || ___next == echoFrom || ___pool == null) return;      // a suppressed shot has no echo
            pool = ___pool; busy = ___busyUntil;
            echoVoice = (___next + pool.Length - 1) % pool.Length;
            echoUntil = busy[echoVoice];
        }

        static AudioSource[] pool;
        static double[] busy;

        static void StopEcho()
        {
            // still the same sound in that voice?
            if (echoVoice >= 0 && pool[echoVoice] != null && busy[echoVoice] == echoUntil) { pool[echoVoice].Stop(); busy[echoVoice] = 0.0; }
            echoVoice = -1;
        }

        // ---- the clips, made while the gun is taken in hand: one every few frames, none while it fires

        public static void AfterUpdate(SemiAutoShotgun __instance)
        {
            if (Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 0.1f;
            GunVisual v = Held(__instance);
            if (v == null || HuntAudio.Instance == null || Time.time - lastShot < 0.6f) return;
            try
            {
                Set s = Of(v.Gun, isQuiet(v));
                AudioSource from = gunSource.GetValue(__instance) as AudioSource;
                if (from != null) Voices(from);
                if (!s.Done) Build(s, v);
            }
            catch (Exception e) { nextLook = float.MaxValue; Plugin.Once("full auto clips", e); }
        }

        static Set Of(PackGun g, bool suppressed)
        {
            Set[] two;
            if (!sets.TryGetValue(g, out two)) sets[g] = two = new Set[] { new Set(), new Set() };
            return two[suppressed ? 1 : 0];
        }

        // One more variation. The whole shot is made by Feel, just as for the other guns.
        static void Build(Set s, GunVisual v)
        {
            GunVisual was = firing;
            object shaped = shaping.GetValue(null);
            try
            {
                if (s.From == null)
                {
                    // the game picks one of its gunshots at random: ask until all were seen
                    firing = null; shaping.SetValue(null, null);
                    List<AudioClip> all = new List<AudioClip>();
                    for (int i = 0; i < 40; i++) { AudioClip c = HuntAudio.Instance.GunshotOf(HunterProfile.KindOf(v.Gun.Info.gunId)); if (c != null && !all.Contains(c)) all.Add(c); }
                    if (all.Count == 0) { s.Done = true; return; }
                    s.From = all;
                }
                shaping.SetValue(null, v);
                GunInfo g = v.Gun.Info;
                bool suppressed = s == Of(v.Gun, true);
                AudioClip from = s.From[s.Takes.Count % s.From.Count];
                if (from == null) { s.From = null; return; }                           // gone with its map: ask again
                Take t = new Take();
                if (suppressed || g.shotPitch > 0f) t.Whole = shape(from, g.shotPitch > 0f ? g.shotPitch : 1f, g.shotTail > 0f ? g.shotTail : 1f, suppressed);
                if (t.Whole == null) t.Whole = from;                                   // cannot be read: played as it is
                t.Short = Shorten(t.Whole, g.cycleTime > 0f ? g.cycleTime : 0.1f, out t.Hit);
                s.Takes.Add(t);
                s.Done = s.Takes.Count >= Variations;
            }
            finally { firing = was; shaping.SetValue(null, shaped); }
        }

        // The same shot with a short body: after the crack it falls to the bed within half a cycle and stays there until its own tail is lower.
        // Never louder than the whole shot, and the tail is the same.
        static AudioClip Shorten(AudioClip whole, float cycle, out float hit)
        {
            hit = 0f;
            int channels = whole.channels, rate = whole.frequency, n = whole.samples, step = Mathf.Max(1, rate / 200), steps = n / step;     // 5 ms
            float[] a = new float[n * channels];
            if (steps < 8 || !whole.GetData(a, 0)) return whole;
            float peak = 0f;
            for (int i = 0; i < a.Length; i++) peak = Mathf.Max(peak, Mathf.Abs(a[i]));
            if (peak < 0.001f) return whole;
            int first = 0;
            while (Mathf.Abs(a[first]) < 0.25f * peak) first++;
            first /= channels;
            hit = Mathf.Max(0f, first / (float)rate - 0.001f);

            float[] level = new float[steps];                                          // loudness of 15 ms around each step
            float top = 0f;
            int at = first / step;
            for (int k = 0; k < steps; k++)
            {
                int low = Mathf.Max(0, k - 1) * step * channels, high = Mathf.Min(steps, k + 2) * step * channels;
                float sum = 0f;
                for (int i = low; i < high; i++) sum += a[i] * a[i];
                level[k] = Mathf.Sqrt(sum / (high - low));
                if (k <= at + 4) top = Mathf.Max(top, level[k]);
            }
            float keep = 0.01f, fall = Mathf.Max(0.02f, 0.5f * cycle - keep), least = 1f;
            float[] gain = new float[steps];
            for (int k = 0; k < steps; k++)
            {
                float t = (k - at) * step / (float)rate - keep;
                float most = t <= 0f ? float.MaxValue : top * Mathf.Pow(Bed, Mathf.Min(1f, t / fall));
                gain[k] = level[k] > most ? most / level[k] : 1f;
                least = Mathf.Min(least, gain[k]);
            }
            if (least > 0.9f) return whole;                                            // short enough as it is
            for (int i = 0; i < n; i++)
            {
                float x = i / (float)step - 0.5f;
                int k = Mathf.Clamp((int)x, 0, steps - 1);
                float g = Mathf.Lerp(gain[k], gain[Mathf.Min(k + 1, steps - 1)], x - k);
                for (int c = 0; c < channels; c++) a[i * channels + c] *= g;
            }
            AudioClip clip = AudioClip.Create(whole.name + " short", n, channels, rate, false);
            clip.SetData(a, 0);
            clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return clip;
        }
    }
}
