using System;
using UnityEngine;

namespace HuntGuns
{
    // The few sounds the game has nothing for. Made from sums once and kept.
    static class PropsSounds
    {
        const int Rate = 22050;
        static AudioClip pot, pop, engine, burner;

        static AudioClip Clip(string name, float[] s)
        {
            float most = 0.001f;
            foreach (float v in s) most = Mathf.Max(most, Mathf.Abs(v));
            for (int i = 0; i < s.Length; i++) s[i] *= 0.9f / most;
            AudioClip c = AudioClip.Create(name, s.Length, 1, Rate, false);
            c.SetData(s, 0);
            c.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return c;
        }

        // a clay pot breaking: a crack and a handful of ringing shards
        public static AudioClip Pot
        {
            get
            {
                if (pot != null) return pot;
                System.Random r = new System.Random(5);
                float[] s = new float[(int)(Rate * 0.55f)];
                float low = 0f;
                for (int i = 0; i < s.Length; i++)
                {
                    float t = i / (float)Rate, n = (float)r.NextDouble() * 2f - 1f;
                    low += (n - low) * 0.45f;
                    s[i] = low * 1.3f * Mathf.Exp(-t * 38f);
                }
                for (int k = 0; k < 11; k++)
                {
                    float f = 1500f + 3800f * (float)r.NextDouble(), at = k < 3 ? 0f : 0.02f + 0.26f * (float)r.NextDouble(), loud = (k < 3 ? 0.5f : 0.28f) * (0.6f + 0.4f * (float)r.NextDouble()), fall = 26f + 30f * (float)r.NextDouble();
                    for (int i = (int)(at * Rate); i < s.Length; i++)
                    {
                        float t = i / (float)Rate - at;
                        s[i] += loud * Mathf.Exp(-t * fall) * (Mathf.Sin(6.2832f * f * t) + 0.5f * Mathf.Sin(6.2832f * f * 1.71f * t));
                    }
                }
                return pot = Clip("Gnome breaks", s);
            }
        }

        // the envelope bursts: a dull bang, then the air rushing out
        public static AudioClip Pop
        {
            get
            {
                if (pop != null) return pop;
                System.Random r = new System.Random(9);
                float[] s = new float[(int)(Rate * 2.4f)];
                float a = 0f, b = 0f;
                for (int i = 0; i < s.Length; i++)
                {
                    float t = i / (float)Rate, n = (float)r.NextDouble() * 2f - 1f;
                    a += (n - a) * 0.22f;
                    b += (n - b) * 0.05f;
                    float flap = 0.7f + 0.3f * Mathf.Sin(6.2832f * (13f - 3f * t) * t);
                    s[i] = Mathf.Sin(6.2832f * (95f - 60f * Mathf.Min(t, 0.5f)) * t) * Mathf.Exp(-t * 14f) * 0.9f + n * 0.5f * Mathf.Exp(-t * 60f)
                        + (a - b) * 0.55f * flap * Mathf.Min(1f, t * 12f) * Mathf.Exp(-t * 1.9f);
                }
                return pop = Clip("Balloon bursts", s);
            }
        }

        public static AudioClip Burner
        {
            get
            {
                if (burner != null) return burner;
                System.Random r = new System.Random(3);
                float[] s = new float[(int)(Rate * 2.2f)];
                float a = 0f, b = 0f;
                for (int i = 0; i < s.Length; i++)
                {
                    float t = i / (float)s.Length, n = (float)r.NextDouble() * 2f - 1f;
                    a += (n - a) * 0.16f;
                    b += (a - b) * 0.3f;
                    s[i] = b * Mathf.Min(1f, t * 9f) * Mathf.Min(1f, (1f - t) * 5f);
                }
                return burner = Clip("Balloon burner", s);
            }
        }

        // An old aircraft engine, 1 s long, whole turns only so that it can be repeated without a click.
        public static AudioClip Engine
        {
            get
            {
                if (engine != null) return engine;
                System.Random r = new System.Random(7);
                float[] s = new float[Rate];
                const int Bangs = 70;                                            // a second: seven cylinders, ten rounds
                float[] own = new float[7];
                for (int i = 0; i < own.Length; i++) own[i] = 0.75f + 0.5f * (float)r.NextDouble();
                float[] hiss = new float[Rate];
                float low = 0f;
                for (int i = 0; i < 2 * Rate; i++) { low += ((float)r.NextDouble() * 2f - 1f - low) * 0.3f; if (i >= Rate) hiss[i - Rate] = low; }
                for (int k = 0; k < Bangs; k++)
                {
                    int from = (int)((long)k * Rate / Bangs);
                    float loud = own[k % 7];
                    for (int i = 0; i < Rate / 20; i++)
                    {
                        float t = i / (float)Rate;
                        int at = (from + i) % Rate;
                        s[at] += loud * (Mathf.Sin(6.2832f * 105f * t) * Mathf.Exp(-t * 90f) + 0.45f * Mathf.Sin(6.2832f * 233f * t) * Mathf.Exp(-t * 130f) + 0.5f * hiss[(i * 3 + k * 997) % Rate] * Mathf.Exp(-t * 150f));
                    }
                }
                // the propeller's own hum
                for (int i = 0; i < Rate; i++) { float t = i / (float)Rate; s[i] += 0.16f * Mathf.Sin(6.2832f * 40f * t) + 0.09f * Mathf.Sin(6.2832f * 80f * t); }
                return engine = Clip("Biplane engine", s);
            }
        }
    }
}
