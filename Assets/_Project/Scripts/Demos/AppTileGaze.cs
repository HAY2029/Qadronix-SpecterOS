using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace CardboardXR.Demos
{
    /// <summary>
    /// Shows an app's tagline under the library's grid while the gaze is on its tile. Each tile also
    /// fades and grows in with a small stagger when its page appears, and grows a little more while
    /// the gaze is on it. Uses a cached CanvasGroup and its own transform, so no allocations.
    /// </summary>
    public class AppTileGaze : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        const float k_AppearSeconds = 0.22f;
        const float k_AppearScale = 0.88f;
        const float k_StaggerSeconds = 0.035f;
        const float k_HoverScale = 1.06f;
        const float k_HoverRate = 18f;
        const int k_StaggerSlots = 6;

        [SerializeField] TMP_Text m_Target;
        [SerializeField] string m_Tagline;
        [SerializeField] string m_Prompt;
        [SerializeField] int m_Index;

        CanvasGroup m_Group;
        bool m_Hovered;
        bool m_Initialized;
        bool m_Appearing;
        bool m_ShowingTagline;
        float m_AppearStart;

        public void Initialize(TMP_Text target, string tagline, string prompt, int index = 0)
        {
            m_Target = target;
            m_Tagline = tagline;
            m_Prompt = prompt;
            m_Index = Mathf.Max(0, index);
            m_Initialized = true;
            EnsureGroup();
            if (isActiveAndEnabled)
                RestartAppear();
        }

        void EnsureGroup()
        {
            if (m_Group == null)
                m_Group = GetComponent<CanvasGroup>();
            if (m_Group == null)
                m_Group = gameObject.AddComponent<CanvasGroup>();
        }

        void OnEnable()
        {
            if (m_Initialized)
                RestartAppear();
        }

        void RestartAppear()
        {
            EnsureGroup();
            m_Group.alpha = 0f;
            transform.localScale = Vector3.one * k_AppearScale;
            m_AppearStart = Time.unscaledTime + (m_Index % k_StaggerSlots) * k_StaggerSeconds;
            m_Appearing = true;
        }

        void Update()
        {
            if (!m_Initialized || m_Group == null)
                return;
            if (m_Appearing)
            {
                var t = (Time.unscaledTime - m_AppearStart) / k_AppearSeconds;
                if (t < 0f)
                    return;
                if (t >= 1f)
                {
                    m_Appearing = false;
                    m_Group.alpha = 1f;
                    transform.localScale = Vector3.one * (m_Hovered ? k_HoverScale : 1f);
                    return;
                }
                var eased = 1f - (1f - t) * (1f - t);
                m_Group.alpha = eased;
                transform.localScale = Vector3.one * Mathf.Lerp(k_AppearScale, 1f, eased);
                return;
            }
            var target = m_Hovered ? k_HoverScale : 1f;
            var current = transform.localScale.x;
            if (Mathf.Abs(current - target) > 0.001f)
            {
                var next = Mathf.Lerp(current, target, 1f - Mathf.Exp(-k_HoverRate * Time.unscaledDeltaTime));
                transform.localScale = Vector3.one * next;
            }
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            m_Hovered = true;
            m_ShowingTagline = true;
            SetTargetText(m_Tagline);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            m_Hovered = false;
            if (m_ShowingTagline)
            {
                m_ShowingTagline = false;
                SetTargetText(m_Prompt);
            }
        }

        // App taglines can be Arabic: join the letters, set the RTL flag, and clear it again for
        // the English prompt so the prompt is never drawn reversed.
        void SetTargetText(string value)
        {
            if (m_Target == null)
                return;
            var shown = value ?? string.Empty;
            m_Target.isRightToLeftText = ArabicText.ContainsArabic(shown);
            m_Target.text = ArabicText.Shape(shown);
        }
    }
}
