using System;
using CardboardXR.Stereo;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>Collects air input and forwards it to the active remote desktop when enabled.</summary>
    public class InputHub : MonoBehaviour
    {
        [SerializeField] AirTouchpad m_Touchpad;
        [SerializeField] AirKeyboard m_Keyboard;
        [SerializeField] HandTracker m_Tracker;
        readonly HandGestureDetector m_Gestures = new();

        static object s_RemoteOwner;
        static Func<string, bool> s_SendRemote;
        static Action<bool> s_SetRemoteControl;
        static Func<bool> s_ToggleDragLock;
        static bool s_HasPendingControlRequest;
        static bool s_PendingControlEnabled;
        static bool s_RemoteControlEnabled;

        /// <summary>
        /// True while a local text field (HUD, browser URL bar or the AI key panel) or a remote desktop
        /// owns the keyboard. Set by CoreServices. Keeps AirKeyboard commands from reaching the remote
        /// desktop while the user types in a spatial window.
        /// </summary>
        public static bool LocalKeyboardOwned { get; set; }

        public static InputHub Instance { get; private set; }
        public static bool RemoteControlRegistered => s_RemoteOwner != null;
        public static bool RemoteControlEnabled => s_RemoteControlEnabled && s_RemoteOwner != null;

        void Awake()
        {
            Instance = this;
            if (m_Touchpad == null)
                m_Touchpad = GetComponent<AirTouchpad>() ?? FindAnyObjectByType<AirTouchpad>();
            if (m_Keyboard == null)
                m_Keyboard = GetComponent<AirKeyboard>() ?? FindAnyObjectByType<AirKeyboard>();
            if (m_Tracker == null)
                m_Tracker = FindAnyObjectByType<HandTracker>();
            SetPanelsVisible(false);
            SessionLog.KeepTag("[Input]");
        }

        void OnEnable()
        {
            if (m_Keyboard != null)
                m_Keyboard.OnCommand += OnKeyboardCommand;
        }

        void OnDisable()
        {
            if (m_Keyboard != null)
                m_Keyboard.OnCommand -= OnKeyboardCommand;
        }

        void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        void Update()
        {
            var tracking = m_Tracker != null && m_Tracker.isActiveAndEnabled && m_Tracker.IsTracking;
            m_Gestures.Update(tracking ? m_Tracker.Joints : null, tracking, Time.unscaledDeltaTime);
            // A fist hides or shows the air touchpad and keyboard together: a quick, reversible
            // way to clear the view without touching the voice or dock state.
            if (m_Gestures.FistStarted)
                TogglePanels();
            // Thumb + middle pinch sends a right click to Windows while remote control is on.
            if (m_Gestures.ThumbMiddlePinchStarted && RemoteControlEnabled)
                SendRemoteCommand("CLICK_RIGHT");
        }

        public void TogglePanels()
        {
            var anyVisible = (m_Touchpad != null && m_Touchpad.IsVisible) ||
                             (m_Keyboard != null && m_Keyboard.IsVisible);
            SetPanelsVisible(!anyVisible);
        }

        public void SetPanelsVisible(bool visible)
        {
            if (!visible)
            {
                m_Touchpad?.SetVisible(false);
                m_Keyboard?.SetVisible(false);
                return;
            }
            // Keyboard and touchpad share one WindowDeck input group, so only one can show at a
            // time. While remote control is on show the touchpad (it moves the PC cursor);
            // otherwise show the keyboard. Both stay reachable from the tray and Quick menu.
            if (RemoteControlEnabled && m_Touchpad != null)
                m_Touchpad.SetVisible(true);
            else
                m_Keyboard?.SetVisible(true);
        }

        public void SetKeyboardVisible(bool visible) => m_Keyboard?.SetVisible(visible);

        public void ToggleKeyboard() => m_Keyboard?.SetVisible(!m_Keyboard.IsVisible);

        public static void RegisterRemoteControl(object owner, Func<string, bool> send, Action<bool> setControl, Func<bool> toggleDrag)
        {
            s_RemoteOwner = owner;
            s_SendRemote = send;
            s_SetRemoteControl = setControl;
            s_ToggleDragLock = toggleDrag;
            if (s_HasPendingControlRequest)
            {
                s_RemoteControlEnabled = s_PendingControlEnabled;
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
            s_RemoteControlEnabled = false;
        }

        public static void RequestRemoteControl(bool enabled)
        {
            if (s_SetRemoteControl == null)
            {
                s_HasPendingControlRequest = true;
                s_PendingControlEnabled = enabled;
                return;
            }
            s_RemoteControlEnabled = enabled;
            s_SetRemoteControl.Invoke(enabled);
        }

        public static bool RequestDragLock() => s_ToggleDragLock != null && s_ToggleDragLock();

        public static bool SendRemoteCommand(string command)
        {
            if (s_RemoteOwner == null || s_SendRemote == null)
                return false;
            return s_SendRemote(command);
        }

        // The touchpad sends its own cursor, click and scroll commands (see AirTouchpad).
        void OnKeyboardCommand(string command)
        {
            // While a spatial text field owns the keyboard, or remote control is off, the command stays local.
            if (LocalKeyboardOwned || !RemoteControlEnabled)
                return;
            SendRemoteCommand(command);
        }
    }
}
