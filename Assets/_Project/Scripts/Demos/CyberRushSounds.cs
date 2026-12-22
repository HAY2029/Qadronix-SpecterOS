using UnityEngine;

namespace CardboardXR.Demos
{
    // Short procedural sounds for Qadronix Cyber Rush XR, made in code with AudioClip.Create so no
    // audio files are bundled or downloaded: shot, explosion, combo up, boss alert, Overdrive,
    // victory and defeat.
    public static class CyberRushSounds
    {
        const int k_Rate = 44100;

        // A bright laser shot: a sine sweeping down quickly.
        public static AudioClip Shot()
        {
            return Bake("Shot", 0.1f, (t, i) => Sweep(t, 0.1f, 1500f, 480f) * Mathf.Exp(-7f * t) * 0.5f);
        }

        // A burst of noise with a low thump under it.
        public static AudioClip Explosion()
        {
            var random = new System.Random(11);
            return Bake("Explosion", 0.38f, (t, i) =>
            {
                var noise = (float)(random.NextDouble() * 2.0 - 1.0);
                var low = Sweep(t, 0.38f, 150f, 45f);
                return (noise * 0.5f + low * 0.6f) * Mathf.Exp(-6.5f * t) * Mathf.Min(1f, i / 60f) * 0.8f;
            });
        }

        // A rising sparkle when the combo multiplier steps up.
        public static AudioClip ComboUp()
        {
            return Bake("ComboUp", 0.24f, (t, i) =>
                (Sweep(t, 0.24f, 660f, 1320f) + 0.35f * Sweep(t, 0.24f, 1320f, 2640f)) * Mathf.Exp(-4.5f * t) * 0.4f);
        }

        // A two-tone alarm when a boss wave starts.
        public static AudioClip BossAlert()
        {
            return Bake("BossAlert", 0.7f, (t, i) =>
            {
                var frequency = Mathf.Repeat(t * 4f, 1f) < 0.5f ? 440f : 330f;
                var fade = Mathf.Min(1f, (1f - t) * 6f) * Mathf.Min(1f, t * 40f);
                return Mathf.Sin(2f * Mathf.PI * frequency * i / k_Rate) * fade * 0.45f;
            });
        }

        // A whoosh rising into Overdrive.
        public static AudioClip Overdrive()
        {
            var random = new System.Random(23);
            return Bake("Overdrive", 0.55f, (t, i) =>
            {
                var noise = (float)(random.NextDouble() * 2.0 - 1.0) * 0.15f;
                return (Sweep(t, 0.55f, 180f, 1400f) * 0.4f + noise) * Mathf.Exp(-2f * t) * 0.6f;
            });
        }

        // A short rising arpeggio for a win.
        public static AudioClip Victory()
        {
            var steps = new[] { 523.25f, 659.25f, 783.99f, 1046.5f };
            return Bake("Victory", 0.8f, (t, i) =>
            {
                var step = Mathf.Min(steps.Length - 1, (int)(t * steps.Length));
                var local = Mathf.Repeat(t * steps.Length, 1f);
                return Mathf.Sin(2f * Mathf.PI * steps[step] * i / k_Rate) * Mathf.Exp(-3.2f * local) * 0.45f;
            });
        }

        // A long falling tone for a defeat.
        public static AudioClip Defeat()
        {
            return Bake("Defeat", 0.75f, (t, i) =>
                (Sweep(t, 0.75f, 440f, 90f) + 0.3f * Sweep(t, 0.75f, 220f, 45f)) * Mathf.Exp(-2.6f * t) * 0.5f);
        }

        // A sine whose pitch glides from one frequency to another over the clip.
        static float Sweep(float t, float seconds, float fromHz, float toHz) =>
            Mathf.Sin(2f * Mathf.PI * (fromHz * t + 0.5f * (toHz - fromHz) * t * t) * seconds);

        static AudioClip Bake(string name, float seconds, System.Func<float, int, float> sample)
        {
            var count = Mathf.Max(1, (int)(k_Rate * seconds));
            var samples = new float[count];
            for (var i = 0; i < count; i++)
            {
                var t = i / (float)count;
                samples[i] = Mathf.Clamp(sample(t, i), -1f, 1f);
            }
            var clip = AudioClip.Create(name, count, 1, k_Rate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
