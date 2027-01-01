using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace HuntGuns
{
    // What is seen and heard of explosions, and everything that flies or lies about until it goes off. One per map, made when first needed.
    // Smoke, fire and dust are drawn with the game's own particle materials, and the bang is made from its own gunshot, so they look and sound
    // the same on every map: the meteor's and the eagle's own effects exist only where those live.
    public class BoomWorld : MonoBehaviour
    {
        static BoomWorld now;
        static FieldInfo dustField, flameField, gunshotsField;
        static AudioClip bang, hiss;

        ParticleSystem smoke, fire, sparks, dirt, spray;
        Light flash;
        float flashLeft, flashFor, flashPower;

        struct Sound { public AudioClip Clip; public Vector3 At; public float Volume, Pitch, Near, Due; }
        struct Next { public Vector3 At; public float Radius, Power, Due; }
        readonly List<Sound> sounds = new List<Sound>();
        readonly List<Next> chain = new List<Next>();
        internal readonly List<Round> rounds = new List<Round>();
        internal readonly List<Thrown> thrown = new List<Thrown>();

        public static BoomWorld Get()
        {
            if (now == null) now = new GameObject("HuntGuns Explosions").AddComponent<BoomWorld>();
            return now;
        }

        void Awake()
        {
            try
            {
                if (dustField == null) dustField = Explosives.Need(AccessTools.Field(typeof(HuntEffects), "impactDust"), "HuntEffects.impactDust");
                if (flameField == null) flameField = Explosives.Need(AccessTools.Field(typeof(HuntEffects), "muzzleFlames"), "HuntEffects.muzzleFlames");
                HuntEffects fx = HuntEffects.Instance;
                Material dust = fx != null ? MaterialOf(dustField.GetValue(fx)) : null, flame = fx != null ? MaterialOf(flameField.GetValue(fx)) : null;
                if (dust != null)
                {
                    smoke = Make("Smoke", dust, 900, -0.03f, 1.6f, 0.07f, 0);
                    spray = Make("Water", dust, 400, 1f, 0f, 0f, 1);
                    dirt = Make("Dirt", dust, 300, 1.3f, 0f, 0f, 2);
                }
                if (flame != null && dust != null)
                {
                    // the flame's glow with the smoke's soft round picture: a ball of fire instead of a tongue
                    Material glow = new Material(flame);
                    foreach (string map in new string[] { "_BaseMap", "_MainTex" })
                        if (glow.HasProperty(map) && dust.HasProperty(map)) glow.SetTexture(map, dust.GetTexture(map));
                    fire = Make("Fire", glow, 400, -0.1f, 2.5f, 0.12f, 0);
                    sparks = Make("Sparks", glow, 300, 0.9f, 0f, 0f, 2);
                    ParticleSystemRenderer r = sparks.GetComponent<ParticleSystemRenderer>();
                    r.renderMode = ParticleSystemRenderMode.Stretch;
                    r.velocityScale = 0.035f; r.lengthScale = 1f;
                    // the fire shines through the smoke and the spray
                    r.sortingFudge = -40f;
                    fire.GetComponent<ParticleSystemRenderer>().sortingFudge = -30f;
                }
                GameObject light = new GameObject("Flash");
                light.transform.SetParent(transform, false);
                flash = light.AddComponent<Light>();
                flash.type = LightType.Point;
                flash.color = new Color(1f, 0.72f, 0.40f);
                flash.shadows = LightShadows.None;
                flash.enabled = false;
            }
            catch (Exception e) { Plugin.Once("the look of explosions", e); }
        }

        // The path of a grenade that is about to be thrown: a row of soft dots that look equally big near and far.
        ParticleSystem path;
        readonly ParticleSystem.Particle[] dots = new ParticleSystem.Particle[130];
        internal void Path(Vector3[] at, int n, Vector3 eye)
        {
            if (smoke == null) return;
            if (path == null)
            {
                path = Make("Path", smoke.GetComponent<ParticleSystemRenderer>().sharedMaterial, 130, 0f, 0f, 0f, 2);
                ParticleSystem.ColorOverLifetimeModule colour = path.colorOverLifetime; colour.enabled = false;
                ParticleSystem.RotationOverLifetimeModule turn = path.rotationOverLifetime; turn.enabled = false;
            }
            int k = 0;
            for (int i = 1; i < n; i++)
            {
                bool last = i == n - 1;
                ParticleSystem.Particle p = new ParticleSystem.Particle();
                p.position = at[i];
                p.startLifetime = p.remainingLifetime = 1f;
                p.startSize = Vector3.Distance(at[i], eye) * (last ? 0.050f : 0.014f);
                p.startColor = last ? new Color32(255, 196, 70, 255) : new Color32(255, 255, 255, 255);
                dots[k++] = p; dots[k++] = p;    // the picture is thin: twice is easier to see
            }
            path.SetParticles(dots, k);
        }

        internal void NoPath() { if (path != null) path.Clear(); }

        static Material MaterialOf(object system)
        {
            ParticleSystem p = system as ParticleSystem;
            ParticleSystemRenderer r = p != null ? p.GetComponent<ParticleSystemRenderer>() : null;
            return r != null ? r.sharedMaterial : null;
        }

        // shape 0: a cloud that swells and thins out, 1: drops that spread a little, 2: bits that keep their size. The numbers follow the game's own meteor smoke.
        ParticleSystem Make(string name, Material material, int most, float gravity, float limit, float dampen, int shape)
        {
            GameObject go = new GameObject("Explosion " + name);
            go.transform.SetParent(transform, false);
            ParticleSystem p = go.AddComponent<ParticleSystem>();
            p.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = p.main;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = most;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.gravityModifier = gravity;
            ParticleSystem.EmissionModule emission = p.emission; emission.enabled = false;
            ParticleSystem.ShapeModule form = p.shape; form.enabled = false;
            if (limit > 0f)
            {
                ParticleSystem.LimitVelocityOverLifetimeModule slow = p.limitVelocityOverLifetime;
                slow.enabled = true; slow.limit = limit; slow.dampen = dampen;
            }
            if (shape < 2)
            {
                ParticleSystem.SizeOverLifetimeModule size = p.sizeOverLifetime;
                size.enabled = true;
                size.size = new ParticleSystem.MinMaxCurve(1f, shape == 0
                    ? new AnimationCurve(new Keyframe(0f, 0.35f), new Keyframe(0.25f, 0.75f), new Keyframe(1f, 1.35f))
                    : new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(1f, 1.3f)));
            }
            ParticleSystem.ColorOverLifetimeModule colour = p.colorOverLifetime;
            colour.enabled = true;
            Gradient g = new Gradient();
            g.SetKeys(new GradientColorKey[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                shape == 0 ? new GradientAlphaKey[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.06f), new GradientAlphaKey(0.7f, 0.5f), new GradientAlphaKey(0f, 1f) }
                           : new GradientAlphaKey[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.6f), new GradientAlphaKey(0f, 1f) });
            colour.color = g;
            ParticleSystem.RotationOverLifetimeModule turn = p.rotationOverLifetime;
            turn.enabled = true;
            turn.z = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);
            ParticleSystemRenderer r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = material;
            r.maxParticleSize = 3f;
            r.sortMode = ParticleSystemSortMode.OldestInFront;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return p;
        }

        static void Puff(ParticleSystem p, Vector3 at, Vector3 speed, float size, float life, Color colour)
        {
            if (p == null) return;
            ParticleSystem.EmitParams e = new ParticleSystem.EmitParams();
            e.position = at; e.velocity = speed; e.startSize = size; e.startLifetime = life; e.startColor = colour;
            e.rotation = UnityEngine.Random.Range(0f, 360f);
            p.Emit(e, 1);
        }

        static float Any(float low, float high) { return UnityEngine.Random.Range(low, high); }
        static Color Grey(float low, float high, float alpha) { float g = Any(low, high); return new Color(g, g * 0.97f, g * 0.93f, alpha); }

        internal void Smoke(Vector3 at, Vector3 speed, float size, float life, Color colour) { Puff(smoke, at, speed, size, life, colour); }
        internal void Flame(Vector3 at, Vector3 speed, float size, float life) { Puff(fire, at, speed, size, life, Color.Lerp(new Color(1f, 0.46f, 0.10f, 0.7f), new Color(1f, 0.22f, 0.03f, 0.7f), UnityEngine.Random.value)); }

        // ---- the bang. deep: how far under the water it went off, negative above it

        internal void Bang(Vector3 at, float radius, float power, bool water, float deep)
        {
            float s = Mathf.Clamp(radius / 6.5f, 0.4f, 2f);
            bool under = water && deep > 0.2f, wet = water && deep > -1.2f;
            Vector3 top = under ? at + Vector3.up * deep : at;
            RaycastHit floor;
            Vector3 foot = at;
            bool ground = Physics.Raycast(at + Vector3.up * 0.5f, Vector3.down, out floor, 0.5f + radius * 0.3f, Explosives.Ground & ~(1 << 4), QueryTriggerInteraction.Ignore) && !wet;
            if (ground) foot = floor.point;
            if (!under)
            {
                // light adds up to white where many overlap: a small bright heart, the rest spread out
                for (int i = 0; i < 4; i++) Puff(fire, at, Vector3.zero, s * Any(2.2f, 3.2f), Any(0.07f, 0.12f), new Color(1f, 0.85f, 0.6f, 1f));
                for (int i = 0; i < 22; i++)
                {
                    // thick and orange below the glow: light alone would be yellow in front of grass
                    Vector3 w = UnityEngine.Random.onUnitSphere;
                    if (ground) w.y = Mathf.Abs(w.y);
                    Puff(smoke, at + w * Any(0.3f, 1.5f) * s, w * Any(3f, 9f) * s, s * Any(2.4f, 4.2f), Any(0.3f, 0.65f), new Color(1f, Any(0.34f, 0.52f), Any(0.06f, 0.14f), 1f));
                }
                for (int i = 0; i < 26; i++)
                {
                    Vector3 w = UnityEngine.Random.onUnitSphere;
                    if (ground) w.y = Mathf.Abs(w.y);
                    Flame(at + w * Any(0.5f, 1.7f) * s, w * Any(3f, 10f) * s, s * Any(1.8f, 3.6f), Any(0.25f, 0.7f));
                }
                for (int i = 0; i < 26; i++)
                {
                    Vector3 w = UnityEngine.Random.onUnitSphere;
                    if (ground) w.y = Mathf.Abs(w.y) + 0.15f;
                    Puff(sparks, at, w * Any(10f, 26f) * s, Any(0.05f, 0.12f), Any(0.25f, 0.8f), new Color(1f, Any(0.55f, 0.85f), 0.30f, 1f));
                }
                for (int i = 0; i < 60; i++)
                {
                    Vector3 w = UnityEngine.Random.onUnitSphere;
                    if (ground) w.y = Mathf.Abs(w.y) * 1.4f + 0.3f;
                    Puff(smoke, at + w * Any(0.3f, 1.4f) * s, w * Any(1f, 9f) * s, s * Any(3f, 6f), Any(2.5f, 6f), Grey(0.20f, 0.46f, 0.85f));
                }
                Lit(at + Vector3.up * 0.8f, 34f * power, radius * 5f, 0.30f);
            }
            if (ground)
            {
                for (int i = 0; i < 30; i++)
                {
                    float a = i * Mathf.PI * 2f / 30f;
                    Vector3 w = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Puff(smoke, foot + w * 0.7f * s + Vector3.up * 0.3f, w * Any(6f, 12f) * s + Vector3.up * Any(0.3f, 1.6f), s * Any(2f, 3.8f), Any(1.4f, 3f), new Color(0.62f, 0.52f, 0.38f, 1f));
                }
                for (int i = 0; i < 36; i++)
                {
                    Vector3 w = UnityEngine.Random.onUnitSphere;
                    w.y = Mathf.Abs(w.y) + 0.5f;
                    float k = Any(0.55f, 1f);
                    Puff(dirt, foot + Vector3.up * 0.2f, w.normalized * Any(5f, 13f) * s, Any(0.07f, 0.24f), Any(0.9f, 2f), new Color(0.42f * k, 0.31f * k, 0.20f * k, 1f));
                }
                if (HuntEffects.Instance != null)
                    for (int i = 0; i < 10; i++)
                    {
                        Vector2 c = UnityEngine.Random.insideUnitCircle.normalized * Any(0.5f, 1.4f) * s;
                        HuntEffects.Instance.EmitImpact(foot + new Vector3(c.x, 0.03f, c.y), (Vector3.up * 2f + new Vector3(c.x, 0f, c.y)).normalized, true);
                    }
            }
            if (wet)
            {
                // a column of water, a ring of spray around its foot, and the game's own splashes
                float tall = (under ? 1.15f : 0.8f) * s;
                Vector3 face = new Vector3(at.x, Pond.Instance != null ? Pond.Instance.SurfaceHeight(at) : at.y, at.z);
                for (int i = 0; i < 150; i++)
                {
                    // the faster, the nearer the middle: a column that gets thin towards the top
                    Vector2 c = UnityEngine.Random.insideUnitCircle;
                    float up = Mathf.Lerp(1f, 0.25f, c.magnitude) * Any(0.35f, 1f);
                    Puff(spray, face + new Vector3(c.x, 0f, c.y) * 0.9f * s, new Vector3(c.x * 2.6f, 16f * up * tall, c.y * 2.6f), s * Any(1.1f, 2.4f), Mathf.Lerp(1f, 2.6f, up), new Color(0.88f, 0.93f, 0.97f, 1f));
                }
                for (int i = 0; i < 28; i++)
                {
                    float a = i * Mathf.PI * 2f / 28f;
                    Vector3 w = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Puff(smoke, face + w * 0.8f * s + Vector3.up * 0.2f, w * Any(4f, 8f) * s + Vector3.up * 0.8f, s * Any(1.6f, 3f), Any(1f, 2f), new Color(0.88f, 0.93f, 0.97f, 1f));
                }
                HuntEffects fx = HuntEffects.Instance;
                if (fx != null)
                {
                    for (int i = 0; i < 5; i++)
                    {
                        Vector2 c = i == 0 ? Vector2.zero : UnityEngine.Random.insideUnitCircle.normalized * 1.1f * s;
                        fx.EmitSplash(face + new Vector3(c.x, 0f, c.y), 1f);
                    }
                    fx.EmitRipple(face, 5f * s);
                }
                HuntAudio a2 = HuntAudio.Instance;
                if (a2 != null) Hear(a2.BigSplash, face, 1f, Any(0.65f, 0.8f), 14f);
            }
            Sounded(under ? top : at, radius, power, under);
        }

        void Sounded(Vector3 at, float radius, float power, bool under)
        {
            HuntAudio audio = HuntAudio.Instance;
            float loud = GameSettings.GunshotVolume * Mathf.Clamp(0.65f + 0.3f * power, 0.5f, 1f) * (under ? 0.6f : 1f);
            Hear(Report(), at, loud, (under ? 0.7f : 1f) * Mathf.Lerp(1.12f, 0.88f, Mathf.InverseLerp(4f, 11f, radius)) * Any(0.97f, 1.03f), 45f);
            HunterLook look = Explosives.Look;
            if (look == null || look.WorldCamera == null) return;
            float far = Vector3.Distance(look.WorldCamera.transform.position, at), close = Mathf.InverseLerp(radius * 12f, radius * 1.2f, far);
            if (close > 0f) { look.Jolt(Mathf.Lerp(0.15f, 2.2f, close) * (under ? 0.6f : 1f)); look.Quake(Mathf.Lerp(0.05f, 0.9f, close)); }
            if (audio != null && far < radius * 2.2f && !under) audio.OwnShot(at, 1f + power);       // the ears ring, as after a shot
        }

        // Sound needs a third of a second for a hundred metres.
        internal void Hear(AudioClip clip, Vector3 at, float volume, float pitch, float near)
        {
            if (clip == null) return;
            Sound s = new Sound();
            s.Clip = clip; s.At = at; s.Volume = volume; s.Pitch = pitch; s.Near = near; s.Due = Time.time;
            HunterLook look = Explosives.Look;
            if (look != null && look.WorldCamera != null) s.Due += Vector3.Distance(look.WorldCamera.transform.position, at) / 343f;
            sounds.Add(s);
        }

        void Lit(Vector3 at, float power, float range, float time)
        {
            if (flash == null) return;
            flash.transform.position = at;
            flash.range = range;
            flashPower = power; flashFor = flashLeft = time;
            flash.intensity = power;
            flash.enabled = true;
        }

        internal void Later(Vector3 at, float radius, float power)
        {
            if (chain.Count > 20) return;
            Next n = new Next();
            n.At = at; n.Radius = radius; n.Power = power; n.Due = Time.time + Any(0.08f, 0.16f);
            chain.Add(n);
        }

        // ---- every frame

        void Update()
        {
            float dt = Time.deltaTime, time = Time.time;
            if (flashLeft > 0f && flash != null)
            {
                flashLeft -= dt;
                float k = Mathf.Clamp01(flashLeft / flashFor);
                flash.intensity = flashPower * k * k;
                if (flashLeft <= 0f) flash.enabled = false;
            }
            for (int i = sounds.Count - 1; i >= 0; i--)
                if (time >= sounds[i].Due)
                {
                    Sound s = sounds[i];
                    sounds.RemoveAt(i);
                    if (HuntAudio.Instance != null) HuntAudio.Instance.PlayAt(s.Clip, s.At, s.Volume, s.Pitch, s.Near);
                }
            for (int i = chain.Count - 1; i >= 0; i--)
                if (time >= chain[i].Due)
                {
                    Next n = chain[i];
                    chain.RemoveAt(i);
                    Explosives.Blast(n.At, n.Radius, n.Power);
                }
            if (dt <= 0f) return;
            for (int i = rounds.Count - 1; i >= 0; i--)
            {
                bool going = false;
                try { going = rounds[i].Step(this, dt); }
                catch (Exception e) { Plugin.Once("a round in flight", e); }
                if (!going && i < rounds.Count) { rounds[i].End(); rounds.RemoveAt(i); }
            }
            for (int i = thrown.Count - 1; i >= 0; i--)
            {
                bool going = false;
                try { going = thrown[i].Step(this, dt); }
                catch (Exception e) { Plugin.Once("a thrown grenade", e); }
                if (!going && i < thrown.Count) { thrown[i].End(); thrown.RemoveAt(i); }
            }
        }

        // ---- sounds made from the game's own

        // The game's gunshot slowed down to half, duller and duller, over a low thump and a rumble.
        static AudioClip Report()
        {
            if (bang != null) return bang;
            AudioClip from = null;
            try
            {
                if (gunshotsField == null) gunshotsField = Explosives.Need(AccessTools.Field(typeof(HuntAudio), "gunshots"), "HuntAudio.gunshots");
                AudioClip[] shots = HuntAudio.Instance != null ? gunshotsField.GetValue(HuntAudio.Instance) as AudioClip[] : null;
                if (shots != null) foreach (AudioClip c in shots) if (c != null && from == null) from = c;
                if (from == null || from.samples == 0) return null;
                int channels = from.channels, rate = from.frequency;
                float[] a = new float[from.samples * channels];
                if (!from.GetData(a, 0)) return from;
                bang = AudioClip.Create("HuntGuns explosion", (int)(rate * 3.2f), 1, rate, false);
                bang.SetData(Shape(a, channels, rate, 3.2f), 0);
                bang.hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            catch (Exception e) { Plugin.Once("the sound of explosions", e); return from; }
            return bang;
        }

        internal static float[] Shape(float[] shot, int channels, int rate, float seconds)
        {
            int n = (int)(rate * seconds), have = shot.Length / channels;
            float[] b = new float[n];
            System.Random dice = new System.Random(7);
            float low = 0f, low2 = 0f, rumble = 0f, rumble2 = 0f, phase = 0f, loud = 0f, peak = 0f;
            for (int i = 0; i < shot.Length; i++) loud = Mathf.Max(loud, Mathf.Abs(shot[i]));
            if (loud < 0.001f) loud = 1f;
            float deep = 1f - Mathf.Exp(-2f * Mathf.PI * 170f / rate);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float v = (At(shot, channels, have, i * 0.45f) + 0.5f * At(shot, channels, have, i * 0.8f)) / loud;
                float open = 1f - Mathf.Exp(-2f * Mathf.PI * (280f + 3200f * Mathf.Exp(-t * 4f)) / rate);
                low += (v - low) * open; low2 += (low - low2) * open;
                phase += 2f * Mathf.PI * (36f + 34f * Mathf.Exp(-t * 9f)) / rate;
                float noise = (float)dice.NextDouble() * 2f - 1f;
                rumble += (noise - rumble) * deep; rumble2 += (rumble - rumble2) * deep;
                float all = low2 * Mathf.Exp(-t * 1.1f) + 0.75f * Mathf.Sin(phase) * Mathf.Exp(-t * 3.4f) * Mathf.Min(1f, t * 400f) + 3.2f * rumble2 * Mathf.Exp(-t * 1.5f);
                all *= Mathf.Min(1f, (seconds - t) * 5f);                        // no click at the end
                b[i] = all;
                peak = Mathf.Max(peak, Mathf.Abs(all));
            }
            for (int i = 0; i < n; i++) b[i] *= 0.95f / Mathf.Max(0.001f, peak);
            return b;
        }

        static float At(float[] a, int channels, int have, float at)
        {
            int k = (int)at;
            if (k + 1 >= have) return 0f;
            float f = at - k, v = 0f;
            for (int c = 0; c < channels; c++) v += Mathf.Lerp(a[k * channels + c], a[(k + 1) * channels + c], f);
            return v / channels;
        }

        // A rocket motor or a smoke grenade: one second of hiss that runs on without a seam.
        static AudioClip Hiss()
        {
            if (hiss != null) return hiss;
            const int rate = 44100, n = rate, join = 4410;
            float[] a = new float[n + join], b = new float[n];
            System.Random dice = new System.Random(3);
            float low = 0f, slow = 0f;
            for (int i = 0; i < a.Length; i++)
            {
                float v = (float)dice.NextDouble() * 2f - 1f;
                low += (v - low) * 0.42f; slow += (low - slow) * 0.05f;
                a[i] = (low - slow * 0.6f) * 0.5f;
            }
            for (int i = 0; i < n; i++) b[i] = i < join ? Mathf.Lerp(a[n + i], a[i], i / (float)join) : a[i];
            hiss = AudioClip.Create("HuntGuns hiss", n, 1, rate, false);
            hiss.SetData(b, 0);
            hiss.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return hiss;
        }

        internal static AudioSource Voice(Transform on, float volume, float pitch, float near)
        {
            AudioSource s = on.gameObject.AddComponent<AudioSource>();
            s.clip = Hiss();
            s.loop = true;
            s.spatialBlend = 1f;
            s.dopplerLevel = 0.6f;
            s.minDistance = near;
            s.maxDistance = 400f;
            s.pitch = pitch;
            s.volume = volume * GameSettings.GunshotVolume;
            s.Play();
            return s;
        }
    }
}
