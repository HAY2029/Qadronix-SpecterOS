using CardboardXR.Stereo;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>Collects the air input surfaces' events for future consumers.</summary>
    public class InputHub : MonoBehaviour
    {
        [SerializeField] AirTouchpad m_Touchpad;
        [SerializeField] AirKeyboard m_Keyboard;

        void Awake()
        {
            if (m_Touchpad == null)
                m_Touchpad = GetComponent<AirTouchpad>() ?? FindObjectOfType<AirTouchpad>();
            if (m_Keyboard == null)
                m_Keyboard = GetComponent<AirKeyboard>() ?? FindObjectOfType<AirKeyboard>();
            SessionLog.KeepTag("[Input]");
        }

        void OnEnable()
        {
            if (m_Touchpad != null)
            {
                m_Touchpad.OnTap += OnTap;
                m_Touchpad.OnDrag += OnDrag;
            }
            if (m_Keyboard != null)
                m_Keyboard.OnKeyPressed += OnKeyPressed;
        }

        void OnDisable()
        {
            if (m_Touchpad != null)
            {
                m_Touchpad.OnTap -= OnTap;
                m_Touchpad.OnDrag -= OnDrag;
            }
            if (m_Keyboard != null)
                m_Keyboard.OnKeyPressed -= OnKeyPressed;
        }

        void OnTap() => Debug.Log("[Input] Touchpad tap");

        void OnDrag(Vector2 position) => Debug.Log($"[Input] Touchpad drag at {position.x:F2}, {position.y:F2}");

        void OnKeyPressed(char key) => Debug.Log($"[Input] Key pressed: {key}");
    }
}
