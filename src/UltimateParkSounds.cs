using System;
using UnityEngine;

namespace PuckUltimateFrisbeeMod
{
    // =========================================================================
    // SOUNDS OF THE PARK
    // =========================================================================
    // Made from scratch like the mod's other fallback sounds: struck things are sums of ringing tones, leaves
    // and water are filtered noise. Every sound comes in a few versions so it does not repeat itself.
    // =========================================================================
    public static class ParkSynth
    {
        public const int Rate = 44100;

        private sealed class Dice
        {
            private readonly System.Random _r;
            public Dice(int seed) { _r = new System.Random(seed); }
            public float Range(float a, float b) => a + (float)_r.NextDouble() * (b - a);
            public float Noise() => (float)_r.NextDouble() * 2f - 1f;
        }

        private static float[] Silence(float seconds) => new float[(int)(seconds * Rate)];

        /// <summary>A tone that starts at once and dies away; fade is how fast, per second.</summary>
        private static void Ring(float[] to, float at, float hertz, float fade, float loud, float phase = 0f)
        {
            int start = (int)(at * Rate);
            float w = 2f * Mathf.PI * hertz / Rate, r = Mathf.Exp(-fade / Rate);
            float a = 2f * r * Mathf.Cos(w), b = r * r;
            float y1 = Mathf.Sin(phase) * loud, y2 = Mathf.Sin(phase - w) * loud / r;
            int end = Mathf.Min(to.Length, start + (int)(Rate * 9f / fade));
            for (int i = start; i < end; i++)
            {
                float y = a * y1 - b * y2;
                y2 = y1;
                y1 = y;
                to[i] += y;
            }
        }

        /// <summary>Noise between two frequencies with a short rise and an exponential fall.</summary>
        private static void Hiss(float[] to, Dice dice, float at, float seconds, float low, float high, float rise, float fade, float loud)
        {
            int start = (int)(at * Rate), end = Mathf.Min(to.Length, start + (int)(seconds * Rate));
            float up = 1f - Mathf.Exp(-2f * Mathf.PI * high / Rate), down = 1f - Mathf.Exp(-2f * Mathf.PI * low / Rate);
            float a = 0f, a2 = 0f, b = 0f;
            for (int i = start; i < end; i++)
            {
                float t = (i - start) / (float)Rate;
                a += up * (dice.Noise() - a);
                a2 += up * (a - a2);
                b += down * (a2 - b);
                to[i] += (a2 - b) * loud * Mathf.Min(1f, t / rise) * Mathf.Exp(-t * fade);
            }
        }

        private static float[] Finish(float[] s, float peak)
        {
            float most = 1e-5f;
            for (int i = 0; i < s.Length; i++) most = Mathf.Max(most, Mathf.Abs(s[i]));
            float k = peak / most;
            int tail = Mathf.Min(s.Length, Rate / 100);
            for (int i = 0; i < s.Length; i++) s[i] *= k * Mathf.Min(1f, (s.Length - i) / (float)tail);
            return s;
        }

        /// <summary>A disc crashing into the chains: a thud on the pole, then dozens of links ringing out.</summary>
        public static float[] Chains(int seed)
        {
            var dice = new Dice(seed);
            float[] s = Silence(1.5f);
            Ring(s, 0f, 165f, 34f, 0.9f);
            Ring(s, 0f, 410f, 48f, 0.35f);
            Hiss(s, dice, 0f, 0.09f, 1800f, 9000f, 0.001f, 60f, 1.1f);
            for (int i = 0; i < 62; i++)
            {
                float at = i < 14 ? dice.Range(0f, 0.03f) : -Mathf.Log(1f - dice.Range(0f, 0.985f)) * 0.17f;
                if (at > 1.2f) continue;
                float loud = 0.30f * Mathf.Exp(-at * 3.4f) * dice.Range(0.4f, 1f), f = dice.Range(2300f, 5200f), fade = dice.Range(16f, 46f);
                Ring(s, at, f, fade, loud);
                Ring(s, at, f * dice.Range(1.46f, 1.63f), fade * 1.3f, loud * 0.7f);
                Ring(s, at, Mathf.Min(f * dice.Range(2.05f, 2.35f), 12500f), fade * 1.8f, loud * 0.45f);
            }
            return Finish(s, 0.85f);
        }

        /// <summary>Plastic on a tree trunk.</summary>
        public static float[] Trunk(int seed)
        {
            var dice = new Dice(seed);
            float[] s = Silence(0.32f);
            float k = dice.Range(0.88f, 1.14f);
            Hiss(s, dice, 0f, 0.05f, 700f, 4200f, 0.0006f, 120f, 2.4f);
            Ring(s, 0f, 212f * k, 30f, 0.80f);
            Ring(s, 0f, 385f * k, 44f, 0.62f);
            Ring(s, 0f, 742f * k, 74f, 0.42f);
            Ring(s, 0.001f, 1260f * k, 120f, 0.24f);
            return Finish(s, 0.88f);
        }

        public static float[] Stone(int seed)
        {
            var dice = new Dice(seed);
            float[] s = Silence(0.2f);
            float k = dice.Range(0.9f, 1.12f);
            Hiss(s, dice, 0f, 0.03f, 1500f, 8000f, 0.0004f, 170f, 2.0f);
            Ring(s, 0f, 980f * k, 95f, 0.6f);
            Ring(s, 0f, 1730f * k, 120f, 0.45f);
            Ring(s, 0f, 2890f * k, 160f, 0.28f);
            Ring(s, 0f, 240f * k, 70f, 0.4f);
            return Finish(s, 0.8f);
        }

        public static float[] Metal(int seed)
        {
            var dice = new Dice(seed);
            float[] s = Silence(0.9f);
            float k = dice.Range(0.9f, 1.12f);
            Hiss(s, dice, 0f, 0.03f, 1500f, 9000f, 0.0004f, 150f, 0.9f);
            float[] tones = { 487f, 1034f, 1791f, 2712f, 3890f };
            for (int i = 0; i < tones.Length; i++) Ring(s, 0f, tones[i] * k * dice.Range(0.99f, 1.01f), 7f + i * 4.5f, 0.5f / (1f + i * 0.45f));
            return Finish(s, 0.72f);
        }

        /// <summary>Through the leaves: hundreds of tiny ticks inside a soft rush.</summary>
        public static float[] Leaves(int seed)
        {
            var dice = new Dice(seed);
            float[] s = Silence(0.75f);
            Hiss(s, dice, 0f, 0.7f, 1300f, 6500f, 0.035f, 7.5f, 0.8f);
            for (int i = 0; i < 150; i++)
            {
                float at = Mathf.Pow(dice.Range(0f, 1f), 1.7f) * 0.55f;
                float loud = Mathf.Min(1f, at / 0.03f + 0.25f) * Mathf.Exp(-at * 5f) * dice.Range(0.2f, 1.1f);
                Hiss(s, dice, at, 0.012f, 2200f, 9500f, 0.0006f, dice.Range(300f, 700f), loud * 1.6f);
            }
            return Finish(s, 0.62f);
        }

        public static float[] Splash(int seed)
        {
            var dice = new Dice(seed);
            float[] s = Silence(1.15f);
            float k = dice.Range(0.9f, 1.15f), phase = 0f;
            for (int i = 0; i < (int)(0.12f * Rate); i++) // the plop
            {
                float t = i / (float)Rate;
                phase += 2f * Mathf.PI * Mathf.Lerp(330f, 120f, t / 0.12f) * k / Rate;
                s[i] += Mathf.Sin(phase) * Mathf.Exp(-t * 26f) * 0.7f;
            }
            Hiss(s, dice, 0.004f, 0.5f, 500f, 7500f, 0.006f, 9.5f, 1.5f);
            Hiss(s, dice, 0.07f, 0.95f, 300f, 2600f, 0.09f, 5.0f, 1.0f);
            for (int i = 0; i < 16; i++) // drops falling back
            {
                float at = dice.Range(0.16f, 0.85f), f = dice.Range(620f, 1700f), loud = dice.Range(0.05f, 0.16f) * (1f - at * 0.7f), p = 0f;
                int start = (int)(at * Rate), length = (int)(dice.Range(0.018f, 0.04f) * Rate);
                for (int n = 0; n < length && start + n < s.Length; n++)
                {
                    float u = n / (float)length;
                    p += 2f * Mathf.PI * f * (1f + u * 0.7f) / Rate;
                    s[start + n] += Mathf.Sin(p) * Mathf.Sin(u * Mathf.PI) * loud;
                }
            }
            return Finish(s, 0.8f);
        }

        /// <summary>The Nine O'Clock Gun: a crack, a deep boom, and the mountains answering.</summary>
        public static float[] Gun(int seed)
        {
            var dice = new Dice(seed);
            float[] s = Silence(4.2f);
            Hiss(s, dice, 0f, 0.12f, 400f, 7000f, 0.0005f, 38f, 2.6f);
            Hiss(s, dice, 0f, 2.6f, 24f, 190f, 0.004f, 2.6f, 17f);
            Hiss(s, dice, 0.01f, 1.2f, 90f, 700f, 0.01f, 5.5f, 3.2f);
            Ring(s, 0f, 47f, 3.2f, 0.9f);
            Ring(s, 0f, 71f, 5f, 0.5f);
            Hiss(s, dice, 0.62f, 2.0f, 40f, 420f, 0.14f, 2.6f, 2.4f);
            Hiss(s, dice, 1.45f, 2.6f, 35f, 260f, 0.30f, 1.9f, 1.7f);
            for (int i = 0; i < s.Length; i++) s[i] = s[i] / (1f + Mathf.Abs(s[i]) * 0.55f);
            return Finish(s, 0.95f);
        }

        /// <summary>A small bird: two to five short whistles.</summary>
        public static float[] Bird(int seed)
        {
            var dice = new Dice(seed);
            int notes = 2 + (int)dice.Range(0f, 3.99f);
            float[] s = Silence(0.25f * notes + 0.2f);
            float at = 0.01f, home = dice.Range(2900f, 4700f);
            for (int i = 0; i < notes; i++)
            {
                float length = dice.Range(0.06f, 0.16f), from = home * dice.Range(0.86f, 1.18f), to = home * dice.Range(0.8f, 1.25f), trill = dice.Range(0f, 1f) < 0.3f ? dice.Range(28f, 44f) : 0f, p = 0f;
                int start = (int)(at * Rate), count = (int)(length * Rate);
                for (int n = 0; n < count && start + n < s.Length; n++)
                {
                    float u = n / (float)count, f = Mathf.Lerp(from, to, u) * (1f + (trill > 0f ? 0.05f * Mathf.Sin(2f * Mathf.PI * trill * n / Rate) : 0f));
                    p += 2f * Mathf.PI * f / Rate;
                    s[start + n] += (Mathf.Sin(p) + 0.12f * Mathf.Sin(2f * p)) * Mathf.Sin(u * Mathf.PI);
                }
                at += length + dice.Range(0.03f, 0.09f);
            }
            return Finish(s, 0.5f);
        }
    }

    public static partial class UltimateAudioManager
    {
        private static void BuildParkSounds()
        {
            for (int v = 0; v < 4; v++)
            {
                AddParkSound(UltimateSoundType.Chains, ParkSynth.Chains(7100 + v));
                AddParkSound(UltimateSoundType.TrunkHit, ParkSynth.Trunk(7200 + v));
                AddParkSound(UltimateSoundType.Leaves, ParkSynth.Leaves(7300 + v));
                AddParkSound(UltimateSoundType.Bird, ParkSynth.Bird(7400 + v));
                AddParkSound(UltimateSoundType.Bird, ParkSynth.Bird(7450 + v));
                if (v == 3) break;
                AddParkSound(UltimateSoundType.Splash, ParkSynth.Splash(7500 + v));
                AddParkSound(UltimateSoundType.StoneHit, ParkSynth.Stone(7600 + v));
                AddParkSound(UltimateSoundType.MetalHit, ParkSynth.Metal(7700 + v));
            }
            AddParkSound(UltimateSoundType.Gun, ParkSynth.Gun(7800));
        }

        private static void AddParkSound(UltimateSoundType type, float[] samples)
        {
            AudioClip clip = AudioClip.Create("Ult_" + type, samples.Length, 1, ParkSynth.Rate, false);
            clip.SetData(samples, 0);
            _soundPools[type].Add(clip);
        }
    }
}
