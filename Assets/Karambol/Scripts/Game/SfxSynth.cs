using System;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Builds the game's sound effects in code (short decaying tones and filtered noise), so there are no audio
    /// files to license or ship. Placeholder until recorded sounds replace them.
    /// </summary>
    public static class SfxSynth
    {
        /// <summary>Hard, bright click of two discs hitting. A few variants so repeated hits do not sound identical.</summary>
        public static AudioClip DiscClick(int variant, int sampleRate)
        {
            double detune = 1 + 0.06 * (variant - 1);
            return Build($"Disc Click {variant}", 0.07, sampleRate, variant * 17 + 3, (t, noise) =>
                  0.9 * Math.Sin(2 * Math.PI * 2350 * detune * t) * Math.Exp(-t / 0.007)
                + 0.55 * Math.Sin(2 * Math.PI * 3900 * detune * t + 1.3) * Math.Exp(-t / 0.005)
                + 0.3 * Math.Sin(2 * Math.PI * 5600 * detune * t + 0.4) * Math.Exp(-t / 0.003)
                + 0.6 * noise * Math.Exp(-t / 0.0015));
        }

        /// <summary>Duller knock of a disc against the wooden frame.</summary>
        public static AudioClip CushionThud(int sampleRate)
        {
            double low = 0;
            return Build("Cushion Thud", 0.14, sampleRate, 41, (t, noise) =>
            {
                low += (noise - low) * 0.08;
                return 0.8 * Math.Sin(2 * Math.PI * 190 * t) * Math.Exp(-t / 0.035)
                     + 0.45 * Math.Sin(2 * Math.PI * 460 * t + 0.7) * Math.Exp(-t / 0.02)
                     + 0.25 * Math.Sin(2 * Math.PI * 1150 * t) * Math.Exp(-t / 0.008)
                     + 1.6 * low * Math.Exp(-t / 0.012);
            });
        }

        /// <summary>A coin dropping into a pocket: a low knock, then a few small rattles in the net.</summary>
        public static AudioClip Pocket(int sampleRate)
        {
            double low = 0;
            double[] rattles = { 0.07, 0.13, 0.2, 0.26 };
            return Build("Pocket", 0.42, sampleRate, 77, (t, noise) =>
            {
                low += (noise - low) * 0.05;
                double v = 0.9 * Math.Sin(2 * Math.PI * 115 * t) * Math.Exp(-t / 0.07)
                         + 0.5 * Math.Sin(2 * Math.PI * 255 * t + 0.5) * Math.Exp(-t / 0.04)
                         + 1.2 * low * Math.Exp(-t / 0.03);
                for (int i = 0; i < rattles.Length; i++)
                {
                    double dt = t - rattles[i];
                    if (dt > 0)
                    {
                        double a = 0.35 * Math.Pow(0.7, i);
                        v += a * Math.Sin(2 * Math.PI * (1800 - 150 * i) * dt) * Math.Exp(-dt / 0.006);
                    }
                }

                return v;
            });
        }

        /// <summary>Finger flicking the striker.</summary>
        public static AudioClip Flick(int sampleRate)
        {
            return Build("Flick", 0.06, sampleRate, 5, (t, noise) =>
                  0.6 * Math.Sin(2 * Math.PI * 1500 * t) * Math.Exp(-t / 0.006)
                + 0.5 * noise * Math.Exp(-t / 0.004));
        }

        /// <summary>Soft UI tap.</summary>
        public static AudioClip UiTap(int sampleRate)
        {
            return Build("UI Tap", 0.05, sampleRate, 9, (t, noise) =>
                0.7 * Math.Sin(2 * Math.PI * 880 * t) * Math.Exp(-t / 0.012) * Math.Min(1, t / 0.002));
        }

        /// <summary>Two quick high beeps: the turn timer is running low.</summary>
        public static AudioClip TimeWarning(int sampleRate)
        {
            return Build("Time Warning", 0.3, sampleRate, 13, (t, noise) =>
            {
                double v = 0;
                foreach (double start in new[] { 0.0, 0.16 })
                {
                    double dt = t - start;
                    if (dt <= 0 || dt > 0.11) continue;
                    double env = Math.Min(1, dt / 0.004) * Math.Min(1, (0.11 - dt) / 0.02);
                    v += env * (0.7 * Math.Sin(2 * Math.PI * 1320 * dt) + 0.2 * Math.Sin(2 * Math.PI * 2640 * dt));
                }

                return v;
            });
        }

        /// <summary>Rising (win) or falling (loss) three-note phrase for the end of a board.</summary>
        public static AudioClip Jingle(bool win, int sampleRate)
        {
            double[] notes = win ? new[] { 523.25, 659.25, 783.99 } : new[] { 392.0, 329.63, 261.63 };
            return Build(win ? "Win" : "Lose", 0.9, sampleRate, 1, (t, noise) =>
            {
                double v = 0;
                for (int i = 0; i < notes.Length; i++)
                {
                    double dt = t - i * 0.14;
                    if (dt <= 0) continue;
                    double env = Math.Min(1, dt / 0.01) * Math.Exp(-dt / 0.25);
                    v += 0.35 * env * (Math.Sin(2 * Math.PI * notes[i] * dt) + 0.3 * Math.Sin(2 * Math.PI * notes[i] * 2 * dt));
                }

                return v;
            });
        }

        private static AudioClip Build(string name, double seconds, int sampleRate, int seed, Func<double, double, double> sample)
        {
            int count = (int)(seconds * sampleRate);
            var data = new float[count];
            var random = new System.Random(seed);
            double peak = 1e-6;
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / sampleRate;
                double v = sample(t, random.NextDouble() * 2 - 1);
                data[i] = (float)v;
                peak = Math.Max(peak, Math.Abs(v));
            }

            // Normalise, and fade the last 5 ms so clips never end on a click.
            int fade = Math.Min(count, sampleRate / 200);
            for (int i = 0; i < count; i++)
            {
                float f = i >= count - fade ? (count - i) / (float)fade : 1;
                data[i] = (float)(data[i] / peak * 0.9 * f);
            }

            AudioClip clip = AudioClip.Create(name, count, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
