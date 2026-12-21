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
        const float Gap = 5f;
        const float k_ShiftDoubleTapSeconds = 0.4f;
        const string k_DigitKeys = "1234567890";
        const string k_DigitShiftedKeys = "!@#$%^&*()";

        [SerializeField] Transform m_Head;
        [SerializeField] Vector2 m_HeadOffset = new(0f, -0.34f);
        [SerializeField, Min(0.25f)] float m_Distance = 0.88f;
        [SerializeField, Min(1f)] float m_KeyWidth = 48f;
        [Tooltip("Play a short click sound on each key press (rate-limited).")]
        [SerializeField] bool m_ClickSound = true;

        RectTransform m_Surface;
        WindowManipulator m_Window;
        readonly Dictionary<string, M3Button> m_ModifierButtons = new();
        readonly List<PrintableKey> m_PrintableKeys = new();
        M3Button m_ShiftButton;
        bool m_Shift, m_CapsLock, m_Ctrl, m_Alt, m_Win;
        float m_LastShiftTap = -10f;
        bool m_IsVisible = true;

        public bool IsVisible => m_IsVisible;
        public bool ShiftActive => m_Shift;
        public bool CapsLockActive => m_CapsLock;

        /// <summary>Raised with a DesktopStreamer control protocol command.</summary>
        public event Action<string> OnCommand;
        // Compatibility for clients which only consume printable characters.
        public event Action<char> OnKeyPressed;

        /// <summary>
        /// Maps a key face to the character that key types. Letters follow Shift and Caps Lock; digits
        /// and symbols give their shifted character only while Shift is held.
        /// </summary>
        public static char ResolveKeyChar(char key, bool shift, bool capsLock)
        {
            if (key >= 'a' && key <= 'z')
                return shift ^ capsLock ? char.ToUpperInvariant(key) : key;
            if (key >= 'A' && key <= 'Z')
                return shift ^ capsLock ? key : char.ToLowerInvariant(key);

            var digitIndex = k_DigitKeys.IndexOf(key);
            if (digitIndex >= 0)
                return shift ? k_DigitShiftedKeys[digitIndex] : key;

            if (!shift)
                return key;
            return key switch
            {
                '-' => '_',
                '=' => '+',
                '[' => '{',
                ']' => '}',
                '\\' => '|',
                ';' => ':',
                '\'' => '"',
                ',' => '<',
                '.' => '>',
                '/' => '?',
                '`' => '~',
                _ => key,
            };
        }

        void Awake()
        {
            if (m_Head == null && FindAnyObjectByType<HeadPoseFusion>() is { } head)
                m_Head = head.transform;
            m_Surface = M3.Canvas("Air Keyboard", transform, new Vector2(760f, 452f), m_Distance,
                M3Theme.SurfaceContainerHigh);
            m_Surface.gameObject.AddComponent<GazeCanvas>();
            m_Window = m_Surface.gameObject.AddComponent<WindowManipulator>();
            m_Window.SetReferenceScale(Vector3.one * M3Theme.DpToMeters(1f, m_Distance));
            Build();
            PositionSurface();
        }

        void Build()
        {
            var top = M3.Group("Keyboard Controls", m_Surface, new Vector2(0f, 184f), new Vector2(720f, 56f));
            AddModifier(top, "Ctrl", "CTRL", -262f);
            AddModifier(top, "Alt", "ALT", -176f);
            AddModifier(top, "Win", "WIN", -90f);
            AddKey(top, "Minimize", "Hide", 274f, 0f, 84f, () => SetVisible(false));

            BuildRow("1234567890", 122f, m_KeyWidth);
            BuildRow("QWERTYUIOP", 60f, m_KeyWidth);
            BuildRow("ASDFGHJKL", -2f, m_KeyWidth, 24f);
            AddSpecial("Tab", "TAB", -306f, -64f, 68f);
            BuildRow("ZXCVBNM", -64f, m_KeyWidth, 12f);
            AddSpecial("Esc", "ESC", 306f, -64f, 68f);
            m_ShiftButton = AddKey(m_Surface, "Shift", "Shift", -298f, -126f, 96f, ToggleShift);
            AddSpecial("Space", "SPACE", -98f, -126f, 280f);
            AddSpecial("Backspace", "BACKSPACE", 132f, -126f, 156f);
            AddSpecial("Enter", "ENTER", 282f, -126f, 120f);
            AddSpecial("<", "LEFT", -96f, -188f, 58f);
            AddSpecial("^", "UP", -32f, -188f, 58f);
            AddSpecial("v", "DOWN", 32f, -188f, 58f);
            AddSpecial(">", "RIGHT", 96f, -188f, 58f);
            RefreshKeyLabels();
        }

        void BuildRow(string keys, float y, float width, float offset = 0f)
        {
            var total = keys.Length * width + (keys.Length - 1) * Gap;
            var x = -total * 0.5f + width * 0.5f + offset;
            for (var i = 0; i < keys.Length; i++)
            {
                var key = keys[i].ToString();
                var button = AddKey(m_Surface, key, key, x + i * (width + Gap), y, width, () => SendKey(key));
                m_PrintableKeys.Add(new PrintableKey { Button = button, Face = keys[i] });
            }
        }

        void AddModifier(RectTransform parent, string label, string id, float x)
        {
            var button = AddKey(parent, label, label, x, 0f, 78f, () => ToggleModifier(id));
            m_ModifierButtons[id] = button;
        }

        void AddSpecial(string label, string command, float x, float y, float width)
        {
            AddKey(m_Surface, label, label, x, y, width, () => SendKey(command));
        }

        M3Button AddKey(RectTransform parent, string name, string label, float x, float y, float width, Action action)
        {
            var button = M3.Button("Air Key " + name, parent, label, M3Button.Variant.Tonal, new Vector2(x, y),
                () => action(), width: width);
            if (button != null && button.Button != null)
            {
                button.Button.onClick.AddListener(() =>
                {
                    button.Flash();
                    if (m_ClickSound)
                        ClickFeedback.Play();
                });
            }
            return button;
        }

        void ToggleModifier(string id)
        {
            switch (id)
            {
                case "CTRL": m_Ctrl = !m_Ctrl; break;
                case "ALT": m_Alt = !m_Alt; break;
                case "WIN": m_Win = !m_Win; break;
            }
            var active = id == "CTRL" ? m_Ctrl : id == "ALT" ? m_Alt : m_Win;
            if (m_ModifierButtons.TryGetValue(id, out var button)) button.Selected = active;
        }

        // One tap arms Shift for the next key only. A second tap within k_ShiftDoubleTapSeconds turns
        // Caps Lock on; another tap turns it off.
        void ToggleShift()
        {
            var now = Time.unscaledTime;
            if (m_CapsLock)
            {
                m_CapsLock = false;
                m_Shift = false;
            }
            else if (m_Shift)
            {
                if (now - m_LastShiftTap <= k_ShiftDoubleTapSeconds)
                {
                    m_CapsLock = true;
                    m_Shift = false;
                }
                else
                {
                    m_Shift = false;
                }
            }
            else
            {
                m_Shift = true;
            }
            m_LastShiftTap = m_Shift ? now : -10f;
            RefreshKeyLabels();
        }

        void RefreshKeyLabels()
        {
            for (var i = 0; i < m_PrintableKeys.Count; i++)
            {
                var entry = m_PrintableKeys[i];
                if (entry.Button != null)
                    entry.Button.Text = ResolveKeyChar(entry.Face, m_Shift, m_CapsLock).ToString();
            }
            if (m_ShiftButton != null)
            {
                m_ShiftButton.Selected = m_Shift || m_CapsLock;
                m_ShiftButton.Text = m_CapsLock ? "Caps" : "Shift";
            }
        }

        void SendKey(string key)
        {
            // The protocol command keeps the key face as it was ("KEY Q"), so DesktopStreamer is unchanged.
            var modifiers = new List<string>(4);
            if (m_Ctrl) modifiers.Add("CTRL");
            if (m_Alt) modifiers.Add("ALT");
            if (m_Win) modifiers.Add("WIN");
            if (m_Shift) modifiers.Add("SHIFT");
            var command = modifiers.Count > 0 ? "KEY_COMBO " + string.Join("+", modifiers) + "+" + key : "KEY " + key;
            OnCommand?.Invoke(command);
            if (key.Length == 1)
            {
                var typed = ResolveKeyChar(key[0], m_Shift, m_CapsLock);
                if (!char.IsControl(typed))
                    OnKeyPressed?.Invoke(typed);
            }
            if (m_Shift) m_Shift = false;
            if (m_Ctrl) ToggleModifier("CTRL");
            if (m_Alt) ToggleModifier("ALT");
            if (m_Win) ToggleModifier("WIN");
            RefreshKeyLabels();
        }

        public void SetVisible(bool visible)
        {
            var wasVisible = m_IsVisible;
            m_IsVisible = visible;
            if (m_Surface != null)
            {
                if (visible && !wasVisible)
                    PositionSurface();
                m_Surface.gameObject.SetActive(visible);
            }
        }

        public void RecenterInFrontOfUser()
        {
            m_Window?.StopActiveTransition();
            PositionSurface();
        }

        void PositionSurface()
        {
            if (m_Head == null && FindAnyObjectByType<HeadPoseFusion>() is { } head)
                m_Head = head.transform;
            if (m_Head == null || m_Surface == null)
                return;

            var flatForward = Vector3.ProjectOnPlane(m_Head.forward, Vector3.up);
            if (flatForward.sqrMagnitude < 1e-4f)
                flatForward = Vector3.forward;
            flatForward.Normalize();
            var yawRotation = Quaternion.LookRotation(flatForward, Vector3.up);
            var offset = SpatialStability.ClampHeadOffset(new Vector3(m_HeadOffset.x, m_HeadOffset.y, m_Distance));
            var position = m_Head.position + yawRotation * offset;
            var lookDirection = position - m_Head.position;
            var rotation = lookDirection.sqrMagnitude > 1e-4f
                ? Quaternion.LookRotation(lookDirection.normalized, Vector3.up)
                : yawRotation;
            m_Surface.SetPositionAndRotation(position, rotation);
        }

        struct PrintableKey
        {
            public M3Button Button;
            public char Face;
        }
    }
}
