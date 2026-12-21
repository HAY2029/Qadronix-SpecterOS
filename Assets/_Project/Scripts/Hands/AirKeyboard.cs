using System;
using System.Collections.Generic;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>World-space QWERTY keyboard. Buttons are created once and commands are emitted on clicks.</summary>
    public class AirKeyboard : MonoBehaviour
    {
        const float KeyHeight = 48f;
        const float Gap = 5f;
        [SerializeField] Transform m_Head;
        [SerializeField] Vector2 m_HeadOffset = new(0f, -0.2f);
        [SerializeField, Min(0.25f)] float m_Distance = 0.85f;
        [SerializeField, Min(1f)] float m_KeyWidth = 48f;

        RectTransform m_Surface;
        readonly Dictionary<string, M3Button> m_ModifierButtons = new();
        bool m_Shift, m_Ctrl, m_Alt, m_Win;
        bool m_IsVisible = true;
        public bool IsVisible => m_IsVisible;

        /// <summary>Raised with a DesktopStreamer control protocol command.</summary>
        public event Action<string> OnCommand;
        // Compatibility for clients which only consume printable characters.
        public event Action<char> OnKeyPressed;

        void Awake()
        {
            if (m_Head == null && FindAnyObjectByType<HeadPoseFusion>() is { } head)
                m_Head = head.transform;
            m_Surface = M3.Canvas("Air Keyboard", transform, new Vector2(760f, 382f), m_Distance,
                M3Theme.SurfaceContainerHigh);
            m_Surface.gameObject.AddComponent<GazeCanvas>();
            m_Surface.gameObject.AddComponent<WindowManipulator>();
            Build();
            PositionSurface();
        }

        void Build()
        {
            var top = M3.Group("Keyboard Controls", m_Surface, new Vector2(0, 153), new Vector2(720, 48));
            AddModifier(top, "Ctrl", "CTRL", -252);
            AddModifier(top, "Alt", "ALT", -168);
            AddModifier(top, "Win", "WIN", -84);
            AddKey(top, "Minimize", "Hide", 220, 0, 74, () => SetVisible(false));

            BuildRow("1234567890", 96, m_KeyWidth);
            BuildRow("QWERTYUIOP", 42, m_KeyWidth);
            BuildRow("ASDFGHJKL", -12, m_KeyWidth, 24);
            AddSpecial("Tab", "TAB", -306, -66, 60);
            BuildRow("ZXCVBNM", -66, m_KeyWidth, 12);
            AddSpecial("Esc", "ESC", 306, -66, 60);
            AddKey(m_Surface, "Shift", "Shift", -270, -120, 82, () => ToggleModifier("SHIFT"));
            AddSpecial("Space", "SPACE", -90, -120, 260);
            AddSpecial("Backspace", "BACKSPACE", 168, -120, 116, true);
            AddSpecial("Enter", "ENTER", 294, -120, 92);
            AddSpecial("←", "LEFT", -70, -174, 52);
            AddSpecial("↑", "UP", 0, -174, 52);
            AddSpecial("↓", "DOWN", 56, -174, 52);
            AddSpecial("→", "RIGHT", 112, -174, 52);
        }

        void BuildRow(string keys, float y, float width, float offset = 0)
        {
            var total = keys.Length * width + (keys.Length - 1) * Gap;
            var x = -total * 0.5f + width * 0.5f + offset;
            for (var i = 0; i < keys.Length; i++)
            {
                var key = keys[i].ToString();
                AddKey(m_Surface, key, key, x + i * (width + Gap), y, width, () => SendKey(key));
            }
        }

        void AddModifier(RectTransform parent, string label, string id, float x)
        {
            var button = AddKey(parent, label, label, x, 0, 74, () => ToggleModifier(id));
            m_ModifierButtons[id] = button;
        }

        void AddSpecial(string label, string command, float x, float y, float width, bool repeatable = false)
        {
            AddKey(m_Surface, label, command, x, y, width,
                command == "SHIFT" ? () => ToggleModifier("SHIFT") : () => SendKey(command));
        }

        M3Button AddKey(RectTransform parent, string name, string label, float x, float y, float width, Action action)
        {
            return M3.Button("Air Key " + name, parent, label, M3Button.Variant.Tonal, new Vector2(x, y),
                () => action(), width: width);
        }

        void ToggleModifier(string id)
        {
            switch (id)
            {
                case "SHIFT": m_Shift = !m_Shift; break;
                case "CTRL": m_Ctrl = !m_Ctrl; break;
                case "ALT": m_Alt = !m_Alt; break;
                case "WIN": m_Win = !m_Win; break;
            }
            var active = id == "SHIFT" ? m_Shift : id == "CTRL" ? m_Ctrl : id == "ALT" ? m_Alt : m_Win;
            if (m_ModifierButtons.TryGetValue(id, out var button)) button.Selected = active;
        }

        void SendKey(string key)
        {
            var modifiers = new List<string>(4);
            if (m_Ctrl) modifiers.Add("CTRL");
            if (m_Alt) modifiers.Add("ALT");
            if (m_Win) modifiers.Add("WIN");
            if (m_Shift) modifiers.Add("SHIFT");
            var command = modifiers.Count > 0 ? "KEY_COMBO " + string.Join("+", modifiers) + "+" + key : "KEY " + key;
            OnCommand?.Invoke(command);
            if (key.Length == 1 && !char.IsControl(key[0])) OnKeyPressed?.Invoke(key[0]);
            if (m_Shift) ToggleModifier("SHIFT");
            if (m_Ctrl) ToggleModifier("CTRL");
            if (m_Alt) ToggleModifier("ALT");
            if (m_Win) ToggleModifier("WIN");
        }

        public void SetVisible(bool visible)
        {
            m_IsVisible = visible;
            if (m_Surface != null) m_Surface.gameObject.SetActive(visible);
        }

        void PositionSurface()
        {
            if (m_Head == null || m_Surface == null) return;
            var position = m_Head.TransformPoint(new Vector3(m_HeadOffset.x, m_HeadOffset.y, m_Distance));
            m_Surface.SetPositionAndRotation(position, m_Head.rotation);
        }
    }
}
