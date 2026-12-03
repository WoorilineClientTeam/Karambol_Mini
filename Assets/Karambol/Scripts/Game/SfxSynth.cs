using System;
using UnityEngine;

namespace Karambol.Game
{
    /// <summary>
    /// Builds sound effects in code (short decaying tones and filtered noise). <see cref="GameAudio"/> uses
    /// them for any event that has no recorded clip assigned.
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

        /// <summary>
        /// Discs sliding over a powdered board: a soft, airy hiss with a little low rumble of wood and a slow, faint
        /// grain, made to loop without a seam (its end crossfades into its start). Played under a shot, louder the
        /// faster the discs move.
        /// </summary>
        public static AudioClip PowderSlide(int sampleRate)
        {
            int n = (int)(1.6 * sampleRate);
            int f = (int)(0.25 * sampleRate);
            var hiss = new double[n + f];
            var rumble = new double[n + f];
            var random = new System.Random(91);
            double Coef(double hz) => 1 - Math.Exp(-2 * Math.PI * hz / sampleRate);
            double aHigh = Coef(700), aTop = Coef(5200), aLow = Coef(120), aGrain = Coef(14);
            double low700 = 0, top1 = 0, top2 = 0, low = 0, grain = 0;
            for (int i = 0; i < hiss.Length; i++)
            {
                double white = random.NextDouble() * 2 - 1;
                low700 += (white - low700) * aHigh;          // high-pass at ~700 Hz: the noise minus its lows
                top1 += (white - low700 - top1) * aTop;      // and two gentle low-passes at ~5 kHz: "shh", not "sss"
                top2 += (top1 - top2) * aTop;
                low += (white - low) * aLow;
                grain += (random.NextDouble() * 2 - 1 - grain) * aGrain;
                hiss[i] = top2 * (1 + 0.6 * grain);
                rumble[i] = low;
            }

            double Rms(double[] a) { double s = 0; foreach (double v in a) s += v * v; return Math.Sqrt(s / a.Length) + 1e-9; }
            double hRms = Rms(hiss), rRms = Rms(rumble);
            var mix = new double[hiss.Length];
            for (int i = 0; i < mix.Length; i++) mix[i] = hiss[i] / hRms + 0.35 * rumble[i] / rRms;

            // Equal-power crossfade of the tail into the head, so the loop point is the same noise either side.
            var data = new float[n];
            double peak = 1e-6;
            for (int i = 0; i < n; i++)
            {
                double v = mix[i];
                if (i < f)
                {
                    double w = (double)i / f;
                    v = mix[i] * Math.Sqrt(w) + mix[i + n] * Math.Sqrt(1 - w);
                }

                data[i] = (float)v;
                peak = Math.Max(peak, Math.Abs(v));
            }

            for (int i = 0; i < n; i++) data[i] = (float)(data[i] / peak * 0.9);
            AudioClip clip = AudioClip.Create("Powder Slide", n, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>
        /// The room around the table: a low, soft rumble with a faint murmur in the voice range that swells and fades
        /// slowly, like a hall heard from a quiet corner. Eight seconds that loop without a seam (the swells repeat
        /// exactly every loop and the noise crossfades). Meant to sit far under the music.
        /// </summary>
        public static AudioClip RoomTone(int sampleRate)
        {
            const double seconds = 8;
            int n = (int)(seconds * sampleRate);
            int f = (int)(0.5 * sampleRate);
            var raw = new double[n + f];
            var random = new System.Random(57);
            double Coef(double hz) => 1 - Math.Exp(-2 * Math.PI * hz / sampleRate);
            double aRumble = Coef(160), aLow = Coef(260), aHigh1 = Coef(1000);
            double rumble = 0, low = 0, high1 = 0, high2 = 0;
            var hum = new double[n + f];
            var murmur = new double[n + f];
            for (int i = 0; i < raw.Length; i++)
            {
                double white = random.NextDouble() * 2 - 1;
                rumble += (white - rumble) * aRumble;
                low += (white - low) * aLow;
                high1 += (white - low - high1) * aHigh1;   // band of about 260 Hz to 1 kHz
                high2 += (high1 - high2) * aHigh1;
                hum[i] = rumble;
                murmur[i] = high2;
            }

            double Rms(double[] a) { double s = 0; foreach (double v in a) s += v * v; return Math.Sqrt(s / a.Length) + 1e-9; }
            double hRms = Rms(hum), mRms = Rms(murmur);
            var data = new float[n];
            double peak = 1e-6;
            for (int i = 0; i < n; i++)
            {
                // Swells at whole multiples of 1/8 Hz, so they line up again at the loop point.
                double t = (double)i / sampleRate;
                double swell = 0.55 + 0.25 * Math.Sin(2 * Math.PI * 0.125 * t + 1)
                                    + 0.12 * Math.Sin(2 * Math.PI * 0.375 * t + 2)
                                    + 0.08 * Math.Sin(2 * Math.PI * 0.875 * t + 0.5);
                double Mix(int k) => hum[k] / hRms + 0.7 * swell * murmur[k] / mRms;
                double v = Mix(i);
                if (i < f)
                {
                    double w = (double)i / f;
                    v = Mix(i) * Math.Sqrt(w) + Mix(i + n) * Math.Sqrt(1 - w);
                }

                data[i] = (float)v;
                peak = Math.Max(peak, Math.Abs(v));
            }

            for (int i = 0; i < n; i++) data[i] = (float)(data[i] / peak * 0.9);
            AudioClip clip = AudioClip.Create("Room Tone", n, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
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
