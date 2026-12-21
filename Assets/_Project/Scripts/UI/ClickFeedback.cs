using UnityEngine;

namespace CardboardXR.UI
{
    /// <summary>
    /// Short click sound for world-space buttons. The clip is generated in code (no audio asset),
    /// and playback is rate-limited so fast typing does not stack noisy repeats.
    /// </summary>
    public static class ClickFeedback
    {
        public const float MinIntervalSeconds = 0.06f;
        const int k_SampleRate = 44100;
        const float k_DurationSeconds = 0.025f;

        static AudioSource s_Source;
        static AudioClip s_Clip;
        static float s_LastPlayed = float.NegativeInfinity;

        public static void Play(float volume = 0.35f)
        {
            if (!Application.isPlaying)
                return;
            var now = Time.unscaledTime;
            if (now - s_LastPlayed < MinIntervalSeconds)
                return;
            s_LastPlayed = now;
            if (s_Source == null)
                Create();
            if (s_Source != null && s_Clip != null)
                s_Source.PlayOneShot(s_Clip, Mathf.Clamp01(volume));
        }

        static void Create()
        {
            var host = new GameObject("CardboardXR Click Sound");
            host.hideFlags = HideFlags.HideAndDontSave;
            Object.DontDestroyOnLoad(host);
            s_Source = host.AddComponent<AudioSource>();
            s_Source.playOnAwake = false;
            s_Source.spatialBlend = 0f;
            var samples = Mathf.Max(1, Mathf.RoundToInt(k_SampleRate * k_DurationSeconds));
            s_Clip = AudioClip.Create("Click", samples, 1, k_SampleRate, false);
            var data = new float[samples];
            for (var i = 0; i < samples; i++)
            {
                var t = (float)i / samples;
                var envelope = 1f - t;
                data[i] = Mathf.Sin(2f * Mathf.PI * 1100f * i / k_SampleRate) * envelope * envelope * 0.5f;
            }
            s_Clip.SetData(data, 0);
        }
    }
}
