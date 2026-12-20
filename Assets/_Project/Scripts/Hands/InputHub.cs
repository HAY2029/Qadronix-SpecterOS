using System;
using System.Globalization;
using CardboardXR.Stereo;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>Collects air input and forwards it to the active remote desktop when enabled.</summary>
    public class InputHub : MonoBehaviour
    {
        [SerializeField] AirTouchpad m_Touchpad;
        [SerializeField] AirKeyboard m_Keyboard;

        static object s_RemoteOwner;
        static Func<string, bool> s_SendRemote;
        static Action<bool> s_SetRemoteControl;
        static Func<bool> s_ToggleDragLock;
        static bool s_HasPendingControlRequest;
        static bool s_PendingControlEnabled;

        public static InputHub Instance { get; private set; }
        public static bool RemoteControlRegistered => s_RemoteOwner != null;

        void Awake()
        {
            Instance = this;
            if (m_Touchpad == null)
                m_Touchpad = GetComponent<AirTouchpad>() ?? FindAnyObjectByType<AirTouchpad>();
            if (m_Keyboard == null)
                m_Keyboard = GetComponent<AirKeyboard>() ?? FindAnyObjectByType<AirKeyboard>();
            SetPanelsVisible(false);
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

        void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        public void SetPanelsVisible(bool visible)
        {
            m_Touchpad?.SetVisible(visible);
            m_Keyboard?.SetVisible(visible);
        }

        public static void RegisterRemoteControl(object owner, Func<string, bool> send, Action<bool> setControl, Func<bool> toggleDrag)
        {
            s_RemoteOwner = owner;
            s_SendRemote = send;
            s_SetRemoteControl = setControl;
            s_ToggleDragLock = toggleDrag;
            if (s_HasPendingControlRequest)
            {
                s_SetRemoteControl?.Invoke(s_PendingControlEnabled);
                s_HasPendingControlRequest = false;
            }
        }

        public static void UnregisterRemoteControl(object owner)
        {
            if (!ReferenceEquals(s_RemoteOwner, owner))
                return;
            s_RemoteOwner = null;
            s_SendRemote = null;
            s_SetRemoteControl = null;
            s_ToggleDragLock = null;
        }

        public static void RequestRemoteControl(bool enabled)
        {
            if (s_SetRemoteControl == null)
            {
                s_HasPendingControlRequest = true;
                s_PendingControlEnabled = enabled;
                return;
            }
            s_SetRemoteControl.Invoke(enabled);
        }

        public static bool RequestDragLock() => s_ToggleDragLock != null && s_ToggleDragLock();

        public static bool SendRemoteCommand(string command)
        {
            if (s_RemoteOwner == null || s_SendRemote == null)
                return false;
            return s_SendRemote(command);
        }

        void OnTap()
        {
            Debug.Log("[Input] Touchpad tap");
            SendRemoteCommand("CLICK_LEFT");
        }

        void OnDrag(Vector2 position)
        {
            Debug.Log($"[Input] Touchpad drag at {position.x:F2}, {position.y:F2}");
            SendRemoteCommand("MOUSE_MOVE " + position.x.ToString("F4", CultureInfo.InvariantCulture) + " " +
                              (1f - position.y).ToString("F4", CultureInfo.InvariantCulture));
        }

        void OnKeyPressed(char key)
        {
            Debug.Log($"[Input] Key pressed: {(char.IsControl(key) ? (int)key : key)}");
            if (key == '\b')
                SendRemoteCommand("KEY backspace");
            else if (key == '\n' || key == '\r')
                SendRemoteCommand("KEY enter");
            else
                SendRemoteCommand("TYPE_TEXT " + key);
        }
    }
}
