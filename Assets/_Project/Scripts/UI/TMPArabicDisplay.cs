using TMPro;
using UnityEngine;

namespace CardboardXR.UI
{
    /// <summary>
    /// Shows Arabic typed into a TMP_InputField with joined letters and right-to-left direction.
    /// The input's value stays the plain characters (so typing and backspace still work); only the
    /// display text is shaped through ArabicText. Runs after TMP_InputField's own LateUpdate.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public class TMPArabicDisplay : MonoBehaviour
    {
        [SerializeField] TMP_InputField m_Input;
        [SerializeField] TMP_Text m_Text;
        TextAlignmentOptions m_DefaultAlignment = TextAlignmentOptions.Left;
        string m_LastRaw;

        public void Initialize(TMP_InputField input, TMP_Text text)
        {
            m_Input = input;
            m_Text = text;
            if (m_Text != null)
                m_DefaultAlignment = m_Text.alignment;
            m_LastRaw = null;
        }

        void LateUpdate()
        {
            if (m_Input == null || m_Text == null)
                return;
            // Password fields show asterisks made by TMP_InputField. Never replace them with the real
            // value (that would reveal an API key) and do not shape a masked value.
            if (m_Input.contentType == TMP_InputField.ContentType.Password)
                return;
            var raw = m_Input.text ?? string.Empty;
            if (raw == m_LastRaw)
                return;
            m_LastRaw = raw;
            if (!ArabicText.ContainsArabic(raw))
            {
                m_Text.isRightToLeftText = false;
                m_Text.alignment = m_DefaultAlignment;
                m_Text.text = raw;
                m_Text.ForceMeshUpdate();
                return;
            }
            // TMP does not mirror alignment by itself when RTL is on: right-align the Arabic line.
            m_Text.isRightToLeftText = true;
            m_Text.alignment = TextAlignmentOptions.Right;
            m_Text.text = ArabicText.Shape(raw);
            m_Text.ForceMeshUpdate();
        }
    }
}
