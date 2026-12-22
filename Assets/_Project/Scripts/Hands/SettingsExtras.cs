using CardboardXR.UI;
using TMPro;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Runtime behaviour of the extra controls on the app's settings panel (the gaze toolbar), wired
    /// by StereoBuilder: the Wake Word toggle. The panel is saved in the Core scene, so its click
    /// handling lives here rather than in a lambda created while building the scene.
    /// </summary>
    public class SettingsExtras : MonoBehaviour
    {
        [SerializeField] M3Button m_WakeWordButton;
        [SerializeField] M3Slider m_TransparencySlider;
        [SerializeField] TMP_Text m_TransparencyLabel;
        [SerializeField] M3Button[] m_BackgroundButtons = new M3Button[0];
        [SerializeField] M3Button m_RoomSetupButton;
        [SerializeField] M3Button m_VisionButton;

        public void ToggleWakeWord()
        {
            WakeWordSettings.Toggle();
            RefreshWakeWord();
        }

        void OnEnable()
        {
            WakeWordSettings.Changed += RefreshWakeWord;
            VisionSettings.Changed += RefreshVision;
            GlassTheme.Changed += RefreshGlass;
            HudBackgrounds.Changed += RefreshBackground;
            if (m_TransparencySlider != null)
                m_TransparencySlider.Clicked += OnTransparencyClicked;
            RefreshWakeWord();
            RefreshVision();
            RefreshGlass();
            RefreshBackground();
        }

        void OnDisable()
        {
            WakeWordSettings.Changed -= RefreshWakeWord;
            VisionSettings.Changed -= RefreshVision;
            GlassTheme.Changed -= RefreshGlass;
            HudBackgrounds.Changed -= RefreshBackground;
            if (m_TransparencySlider != null)
                m_TransparencySlider.Clicked -= OnTransparencyClicked;
        }

        public void SelectGlassBackground() => SelectBackground(HudBackgroundStyle.Glass);
        public void SelectDarkBackground() => SelectBackground(HudBackgroundStyle.Dark);
        public void SelectGradientBackground() => SelectBackground(HudBackgroundStyle.Gradient);
        public void SelectAuroraBackground() => SelectBackground(HudBackgroundStyle.Aurora);
        public void SelectWavesBackground() => SelectBackground(HudBackgroundStyle.Waves);
        public void SelectNebulaBackground() => SelectBackground(HudBackgroundStyle.Nebula);

        public void SelectBackground(HudBackgroundStyle style) => HudBackgrounds.Set(style);

        void RefreshBackground()
        {
            if (m_BackgroundButtons == null)
                return;
            var current = (int)HudBackgrounds.Current;
            for (var i = 0; i < m_BackgroundButtons.Length; i++)
            {
                if (m_BackgroundButtons[i] != null)
                    m_BackgroundButtons[i].Selected = i == current;
            }
        }

        void OnTransparencyClicked(float fraction) =>
            GlassTheme.SetTransparency(GlassTheme.TransparencyFromSlider(fraction));

        /// <summary>The Reset button beside the glass slider: back to the readable default.</summary>
        public void ResetGlass() => GlassTheme.ResetToDefault();

        /// <summary>The "إعادة إعداد الغرفة" button: runs the first-run room setup again.</summary>
        public void ResetRoomSetup()
        {
            if (!RoomSetup.RequestBegin())
                Debug.LogWarning("[Room] Setup is not available");
        }

        void RefreshGlass()
        {
            if (m_TransparencyLabel != null)
                m_TransparencyLabel.text = $"Glass {Mathf.RoundToInt(GlassTheme.Transparency * 100f)}%";
            if (m_TransparencySlider != null)
                m_TransparencySlider.Value = GlassTheme.SliderFromTransparency(GlassTheme.Transparency);
        }

        /// <summary>The "المساعد البصري (Vision AI)" toggle in settings: on by default, saved in PlayerPrefs.</summary>
        public void ToggleVision()
        {
            VisionSettings.Toggle();
            RefreshVision();
        }

        void RefreshVision()
        {
            if (m_VisionButton == null)
                return;
            var on = VisionSettings.Enabled;
            m_VisionButton.Selected = on;
            m_VisionButton.Icon = "visibility";
            var label = on ? "المساعد البصري (Vision AI): مفعّل" : "المساعد البصري (Vision AI): متوقف";
            if (m_VisionButton.Label != null)
            {
                m_VisionButton.Label.isRightToLeftText = ArabicText.ContainsArabic(label);
                m_VisionButton.Label.text = ArabicText.Shape(label);
            }
        }

        void RefreshWakeWord()
        {
            if (m_WakeWordButton == null)
                return;
            m_WakeWordButton.Selected = WakeWordSettings.Enabled;
            m_WakeWordButton.Text = WakeWordSettings.Enabled ? "Wake On" : "Wake Word";
        }
    }
}
