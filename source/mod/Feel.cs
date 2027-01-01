using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // Recoil, sound and carrying pose of the new guns.
    static class Feel
    {
        static GunVisual firing;                 // only while one of our guns fires
        internal static PackGun Others;          // only while another hunter fires one
        static FieldInfo lowOffset, lowEuler, muzzleLight;
        static Vector3 usualLow, usualTurn;
        static bool known;
        static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();

        public static void Install(Harmony h)
        {
            Type me = typeof(Feel), gun = typeof(SemiAutoShotgun), view = typeof(ViewmodelAnimator);
            lowOffset = AccessTools.Field(view, "lowOffset"); lowEuler = AccessTools.Field(view, "lowEuler"); muzzleLight = AccessTools.Field(gun, "muzzleLight");
            h.Patch(AccessTools.Method(gun, "Fire"), Mine("BeforeFire"), null, null, Mine("AfterFire"), null);
            h.Patch(AccessTools.Method(view, "Fire"), Mine("BeforeKick"));
            h.Patch(AccessTools.Method(typeof(HunterLook), "AddRecoil"), Mine("BeforeRecoil"));
            h.Patch(AccessTools.Method(typeof(HunterLook), "Jolt"), Mine("BeforeJolt"));
            h.Patch(AccessTools.Method(typeof(HuntAudio), "GunshotOf"), null, Mine("AfterGunshot"));
            h.Patch(AccessTools.Method(typeof(HuntEffects), "EmitMuzzleFire", new Type[] { typeof(ParticleSystem), typeof(ParticleSystem), typeof(Vector3), typeof(Vector3), typeof(float) }), Mine("BeforeFlash"));
            h.Patch(AccessTools.Method(typeof(HuntAudio), "OwnShot"), Mine("BeforeFlash"));
            h.Patch(AccessTools.Method(view, "SetRig"), null, Mine("AfterRig"));
            h.Patch(AccessTools.Method(typeof(GunRig), "SetTrigger"), null, Mine("AfterTrigger"));
        }

        static HarmonyMethod Mine(string name) { return new HarmonyMethod(typeof(Feel).GetMethod(name)); }

        static float Kick { get { return firing != null && !Online.Plain ? firing.Gun.Info.kick : 1f; } }

        static PackGun Sounding { get { return firing != null ? firing.Gun : Others; } }

        static bool Quiet(GunVisual g) { return Quiet(g.Gun); }
        static bool Quiet(PackGun g)
        {
            PartData m = g.Part("Muzzle");
            return m != null && m.name != null && m.name.IndexOf("suppressor", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // a crossbow makes no flash and no light either
        static bool Hushed { get { PackGun g = Sounding; return g != null && (Quiet(g) || g.Info.silent && !Online.Plain); } }

        public static void BeforeFire(SemiAutoShotgun __instance) { firing = Cards.Of(__instance.EquippedSlot); }

        public static void AfterFire(SemiAutoShotgun __instance)
        {
            if (Hushed)
            {
                Light l = muzzleLight != null ? muzzleLight.GetValue(__instance) as Light : null;
                if (l != null) l.enabled = false;
            }
            firing = null;
        }

        // the gun's own jump: a big gun may hit the shoulder hard without coming through the eye
        public static void BeforeKick(ref float strength) { strength *= firing != null && firing.Gun.Info.kickBack > 0f && !Online.Plain ? firing.Gun.Info.kickBack : Kick; }
        public static void BeforeRecoil(ref float pitchKick, ref float yawKick) { float k = Kick; pitchKick *= k; yawKick *= k; }
        public static void BeforeJolt(ref float strength) { strength *= Kick; }
        public static bool BeforeFlash() { return !Hushed; }

        // a 1911's trigger slides straight back
        public static void AfterTrigger(GunRig __instance, float pull)
        {
            if (__instance.trigger == null || __instance.triggerPull != 0f) return;
            GunVisual g = __instance.GetComponent<GunVisual>();
            if (g != null && g.triggerSlide != 0f) __instance.trigger.localPosition = g.triggerRest + new Vector3(0f, 0f, g.triggerSlide * pull);
        }

        // the shared "carried low" pose is made for long guns
        public static void AfterRig(ViewmodelAnimator __instance, GunRig next)
        {
            if (lowOffset == null || lowEuler == null) return;
            if (!known) { usualLow = (Vector3)lowOffset.GetValue(__instance); usualTurn = (Vector3)lowEuler.GetValue(__instance); known = true; }
            GunVisual g = next != null ? next.GetComponent<GunVisual>() : null;
            GunInfo i = g != null && g.Gun != null ? g.Gun.Info : null;
            lowOffset.SetValue(__instance, i != null ? PackGun.V(i.low, usualLow) : usualLow);
            lowEuler.SetValue(__instance, i != null ? PackGun.V(i.lowTurn, usualTurn) : usualTurn);
        }

        public static void AfterGunshot(ref AudioClip __result)
        {
            PackGun g = Sounding;
            if (g == null || __result == null) return;
            GunInfo i = g.Info;
            bool quiet = Quiet(g);
            if (!quiet && i.shotPitch <= 0f) return;
            string key = i.id + "/" + quiet + "/" + UnityEngine.Random.Range(0, 3) + "/" + __result.GetInstanceID();
            AudioClip ours;
            if (!clips.TryGetValue(key, out ours))
            {
                try { ours = Shape(__result, i.shotPitch > 0f ? i.shotPitch : 1f, i.shotTail > 0f ? i.shotTail : 1f, quiet); }
                catch (Exception e) { Plugin.Once("gunshot", e); }
                clips[key] = ours;
            }
            if (ours != null) __result = ours;
        }

        // The game's own gunshot, played faster for a smaller bore and faded sooner. A suppressor takes off the crack: dull, short and quiet.
        static AudioClip Shape(AudioClip from, float pitch, float tail, bool quiet)
        {
            int channels = from.channels, rate = from.frequency;
            float[] a = new float[from.samples * channels];
            if (from.samples == 0 || !from.GetData(a, 0)) return null;
            int n = (int)(from.samples / pitch);
            float[] b = new float[n * channels];
            float peak = 0f, loud = 0f;
            foreach (float v in a) loud = Mathf.Max(loud, Mathf.Abs(v));
            if (loud < 0.001f) return null;
            float hold = quiet ? 0.02f : 0.10f, fade = (quiet ? 0.09f : 0.55f) * tail;
            float smooth = quiet ? 1f - Mathf.Exp(-2f * Mathf.PI * 1100f / rate) : 1f;
            for (int c = 0; c < channels; c++)
            {
                float low = 0f, low2 = 0f;
                for (int i = 0; i < n; i++)
                {
                    float at = i * pitch;
                    int k = Mathf.Min((int)at, from.samples - 1), k1 = Mathf.Min(k + 1, from.samples - 1);
                    float v = Mathf.Lerp(a[k * channels + c], a[k1 * channels + c], at - k), t = i / (float)rate;
                    low += (v - low) * smooth; low2 += (low - low2) * smooth;
                    v = low2 * (t < hold ? 1f : Mathf.Exp(-(t - hold) / fade));
                    b[i * channels + c] = v;
                    peak = Mathf.Max(peak, Mathf.Abs(v));
                }
            }
            peak = Sounds.Layer(Sounding.Info, quiet, b, channels, rate, peak);
            float gain = peak > 0f ? loud * (quiet ? 0.30f : 1f) / peak : 1f;
            for (int i = 0; i < b.Length; i++) b[i] *= gain;
            AudioClip clip = AudioClip.Create(from.name + (quiet ? " quiet" : " shaped"), n, channels, rate, false);
            clip.SetData(b, 0);
            clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return clip;
        }
    }
}
