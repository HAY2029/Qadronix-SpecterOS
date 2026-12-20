using System;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>Builds a small world-space QWERTY keyboard whose keys use the app's gaze and pinch input.</summary>
    public class AirKeyboard : MonoBehaviour
    {
        const float k_KeyWidth = 40f;
        const float k_KeyGap = 4f;

        [SerializeField] Transform m_Head;
        [SerializeField] Vector2 m_HeadOffset = new(0.18f, -0.2f);
        [SerializeField, Min(0.25f)] float m_Distance = 0.7f;
        [SerializeField, Min(20f)] float m_KeyWidth = k_KeyWidth;

        RectTransform m_Surface;

        public event Action<char> OnKeyPressed;

        void Awake()
        {
            if (m_Head == null)
            {
                var head = FindAnyObjectByType<HeadPoseFusion>();
                if (head != null)
                    m_Head = head.transform;
            }
            m_KeyWidth = Mathf.Max(20f, m_KeyWidth);
            m_Surface = M3.Canvas("Air Keyboard", transform, new Vector2(448f, 252f), m_Distance,
                M3Theme.SurfaceContainerHigh);
            m_Surface.gameObject.AddComponent<GazeCanvas>();
            BuildRow("QWERTYUIOP", 54f);
            BuildRow("ASDFGHJKL", 0f);
            BuildRow("ZXCVBNM", -54f);
            BuildSpecialKeys();
            PositionSurface();
        }

        void BuildSpecialKeys()
        {
            var y = -102f;
            M3.Button("Key Space", m_Surface, "Space", M3Button.Variant.Tonal, new Vector2(-102f, y),
                () => OnKeyPressed?.Invoke(' '), width: 112f);
            M3.Button("Key Backspace", m_Surface, "Backspace", M3Button.Variant.Tonal, new Vector2(30f, y),
                () => OnKeyPressed?.Invoke('\b'), width: 112f);
            M3.Button("Key Enter", m_Surface, "Enter", M3Button.Variant.Filled, new Vector2(162f, y),
                () => OnKeyPressed?.Invoke('\n'), width: 76f);
        }

        public void SetVisible(bool visible)
        {
            if (m_Surface != null)
                m_Surface.gameObject.SetActive(visible);
        }

        void BuildRow(string keys, float y)
        {
            var width = keys.Length * m_KeyWidth + (keys.Length - 1) * k_KeyGap;
            var left = -width * 0.5f + m_KeyWidth * 0.5f;
            for (var i = 0; i < keys.Length; i++)
            {
                var key = keys[i];
                var position = new Vector2(left + i * (m_KeyWidth + k_KeyGap), y);
                M3.Button($"Key {key}", m_Surface, key.ToString(), M3Button.Variant.Tonal, position,
                    () => OnKeyPressed?.Invoke(key), width: m_KeyWidth);
            }
        }

        void PositionSurface()
        {
            if (m_Head == null || m_Surface == null)
                return;
            var position = m_Head.TransformPoint(new Vector3(m_HeadOffset.x, m_HeadOffset.y, m_Distance));
            m_Surface.SetPositionAndRotation(position, m_Head.rotation);
        }
    }
}
