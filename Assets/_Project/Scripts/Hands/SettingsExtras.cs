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

        public void ToggleWakeWord()
        {
            WakeWordSettings.Toggle();
            RefreshWakeWord();
        }

        void OnEnable()
        {
            WakeWordSettings.Changed += RefreshWakeWord;
            GlassTheme.Changed += RefreshGlass;
            if (m_TransparencySlider != null)
                m_TransparencySlider.Clicked += OnTransparencyClicked;
            RefreshWakeWord();
            RefreshGlass();
        }

        void OnDisable()
        {
            WakeWordSettings.Changed -= RefreshWakeWord;
            GlassTheme.Changed -= RefreshGlass;
            if (m_TransparencySlider != null)
                m_TransparencySlider.Clicked -= OnTransparencyClicked;
        }

        void OnTransparencyClicked(float fraction) =>
            GlassTheme.SetTransparency(GlassTheme.TransparencyFromSlider(fraction));

        /// <summary>The Reset button beside the glass slider: back to the readable default.</summary>
        public void ResetGlass() => GlassTheme.ResetToDefault();

        void RefreshGlass()
        {
            if (m_TransparencyLabel != null)
                m_TransparencyLabel.text = $"Glass {Mathf.RoundToInt(GlassTheme.Transparency * 100f)}%";
            if (m_TransparencySlider != null)
                m_TransparencySlider.Value = GlassTheme.SliderFromTransparency(GlassTheme.Transparency);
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
