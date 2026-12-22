using CardboardXR.UI;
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

        public void ToggleWakeWord()
        {
            WakeWordSettings.Toggle();
            RefreshWakeWord();
        }

        void OnEnable()
        {
            WakeWordSettings.Changed += RefreshWakeWord;
            RefreshWakeWord();
        }

        void OnDisable()
        {
            WakeWordSettings.Changed -= RefreshWakeWord;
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
