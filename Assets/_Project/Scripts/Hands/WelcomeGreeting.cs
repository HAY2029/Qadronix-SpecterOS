using System;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// The launch greeting: after Test Connection succeeds, and on every later launch while the key
    /// is verified (GroqKeyStore.IsVerified), shows "مرحبًا بك في Qadronix" in a small glass banner
    /// with a short chime. On Android it also speaks the phrase with the system TextToSpeech engine
    /// (Arabic locale); on iOS and other platforms there is no speech (the banner and chime stay).
    /// </summary>
    public class WelcomeGreeting : MonoBehaviour
    {
        public const string GreetingArabic = "مرحبًا بك في";
        public const string GreetingBrand = "Qadronix";
        public const string SpokenPhrase = "مرحبًا بك في Qadronix";
        public const float ShowSeconds = 4.5f;

        static readonly Vector2 k_CanvasSize = new(560f, 170f);
        static readonly Color k_BorderColor = new(0.82f, 0.74f, 1f, 0.42f);
        static readonly Color k_BodyColor = new(0.06f, 0.07f, 0.10f, 0.92f);

        [SerializeField] Transform m_Head;
        [SerializeField, Min(0.4f)] float m_Distance = 0.95f;

        RectTransform m_Surface;
        AudioSource m_Audio;
        AudioClip m_Chime;
        float m_HideAt = -1f;
        bool m_Built;

#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJavaObject m_Tts;
        AndroidJavaObject m_TtsListener;
#endif

        public void Bind(Transform head) => m_Head = head;

        void Awake()
        {
            if (m_Head == null && FindAnyObjectByType<HeadPoseFusion>() is { } head)
                m_Head = head.transform;
            Build();
            if (m_Surface != null)
                m_Surface.gameObject.SetActive(false);
        }

        void Build()
        {
            if (m_Built)
                return;
            m_Built = true;
            m_Surface = M3.Canvas("Welcome Greeting", transform, k_CanvasSize, m_Distance);
            var border = M3.Surface("Greeting Border", m_Surface, Vector2.zero, k_CanvasSize,
                GlassTheme.BorderColor(k_BorderColor), M3Theme.k_ShapeDialog);
            GlassTheme.ApplyRing(border, M3Theme.k_ShapeDialog);
            GlassTheme.AddSoftShadow(border.rectTransform, M3Theme.k_ShapeDialog);
            var bodyFill = M3.Surface("Greeting Body", border.rectTransform, Vector2.zero,
                new Vector2(k_CanvasSize.x - 4f, k_CanvasSize.y - 4f), k_BodyColor, M3Theme.k_ShapeDialog - 1f);
            GlassTheme.Register(bodyFill, k_BodyColor);
            var body = bodyFill.rectTransform;

            var arabic = M3.Text("Greeting Arabic", body, GreetingArabic, M3Theme.Type.TitleLarge,
                new Vector2(0f, 26f), new Vector2(500f, 40f), M3Theme.OnSurface, TextAlignmentOptions.Center);
            arabic.textWrappingMode = TextWrappingModes.NoWrap;
            arabic.overflowMode = TextOverflowModes.Overflow;
            var brand = M3.Text("Greeting Brand", body, GreetingBrand, M3Theme.Type.HeadlineSmall,
                new Vector2(0f, -24f), new Vector2(500f, 44f), M3Theme.Primary, TextAlignmentOptions.Center);
            brand.textWrappingMode = TextWrappingModes.NoWrap;
            brand.overflowMode = TextOverflowModes.Overflow;
        }

        /// <summary>Shows the banner, plays the chime and (on Android) speaks the phrase.</summary>
        public void ShowGreeting()
        {
            if (!m_Built)
                Build();
            if (m_Surface == null)
                return;
            PositionInFrontOfHead();
            M3Fade.Show(m_Surface.gameObject);
            m_HideAt = Time.unscaledTime + ShowSeconds;
            PlayChime();
            Speak();
        }

        void Update()
        {
            if (m_HideAt > 0f && Time.unscaledTime >= m_HideAt)
            {
                m_HideAt = -1f;
                if (m_Surface != null)
                    M3Fade.Hide(m_Surface.gameObject);
            }
        }

        void PositionInFrontOfHead()
        {
            if (m_Head == null)
            {
                if (FindAnyObjectByType<HeadPoseFusion>() is { } head)
                    m_Head = head.transform;
                else
                    return;
            }
            var flatForward = Vector3.ProjectOnPlane(m_Head.forward, Vector3.up);
            if (flatForward.sqrMagnitude < 1e-4f)
                flatForward = Vector3.forward;
            flatForward.Normalize();
            var yaw = Quaternion.LookRotation(flatForward, Vector3.up);
            m_Surface.SetPositionAndRotation(m_Head.position + yaw * new Vector3(0f, 0f, m_Distance), yaw);
        }

        void PlayChime()
        {
            if (m_Audio == null)
            {
                m_Audio = gameObject.AddComponent<AudioSource>();
                m_Audio.playOnAwake = false;
                m_Audio.spatialBlend = 0f;
            }
            if (m_Chime == null)
                m_Chime = CreateChimeClip();
            if (m_Audio != null && m_Chime != null)
                m_Audio.PlayOneShot(m_Chime, 0.5f);
        }

        // Three rising soft notes, about half a second: a welcome without being loud.
        static AudioClip CreateChimeClip()
        {
            const int rate = 44100;
            const float seconds = 0.55f;
            var count = Mathf.Max(1, Mathf.RoundToInt(rate * seconds));
            var clip = AudioClip.Create("Welcome Chime", count, 1, rate, false);
            var data = new float[count];
            var notes = new[] { 523.25f, 659.25f, 783.99f };
            for (var i = 0; i < count; i++)
            {
                var time = i / (float)rate;
                var note = Mathf.Min(notes.Length - 1, (int)(time / (seconds / notes.Length)));
                var local = time - note * (seconds / notes.Length);
                var noteSeconds = seconds / notes.Length;
                var envelope = Mathf.Clamp01(local / 0.015f) * Mathf.Clamp01(1f - local / noteSeconds);
                data[i] = Mathf.Sin(2f * Mathf.PI * notes[note] * time) * envelope * 0.35f;
            }
            clip.SetData(data, 0);
            return clip;
        }

        void Speak()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (m_Tts != null)
                {
                    m_Tts.Call<int>("speak", SpokenPhrase, 0, null, "qadronix_welcome");
                    return;
                }
                var activity = new AndroidJavaClass("com.unity3d.player.UnityPlayer")
                    .GetStatic<AndroidJavaObject>("currentActivity");
                m_TtsListener = new TtsInitListener(HandleTtsInit);
                m_Tts = new AndroidJavaObject("android.speech.tts.TextToSpeech", activity, m_TtsListener);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Welcome] TextToSpeech unavailable: " + e.Message);
                m_Tts = null;
            }
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        void HandleTtsInit(int status)
        {
            if (status != 0 || m_Tts == null)
            {
                Debug.LogWarning("[Welcome] TextToSpeech did not start (" + status + ")");
                return;
            }
            try
            {
                var locale = new AndroidJavaObject("java.util.Locale", "ar");
                m_Tts.Call<int>("setLanguage", locale);
                m_Tts.Call<int>("speak", SpokenPhrase, 0, null, "qadronix_welcome");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Welcome] TextToSpeech speak failed: " + e.Message);
            }
        }

        sealed class TtsInitListener : AndroidJavaProxy
        {
            readonly Action<int> m_OnInit;

            public TtsInitListener(Action<int> onInit)
                : base("android.speech.tts.TextToSpeech$OnInitListener")
            {
                m_OnInit = onInit;
            }

            public void onInit(int status) => m_OnInit?.Invoke(status);
        }

        void OnDestroy()
        {
            if (m_Tts == null)
                return;
            try
            {
                m_Tts.Call("shutdown");
                m_Tts.Dispose();
            }
            catch (Exception)
            {
                // The engine may already be gone with the activity.
            }
            m_Tts = null;
            m_TtsListener = null;
        }
#endif
    }
}
