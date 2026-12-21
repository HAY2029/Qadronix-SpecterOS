using System;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Orion Vision OS-inspired floating bottom dock with Home/Apps, Mic Mute/Voice toggle,
    /// Display/View mode toggle, Quick Menu popover, Settings, and a compact show/hide handle.
    /// </summary>
    public class SpecterDockBar : MonoBehaviour
    {
        static readonly Vector2 k_CanvasSize = new(680f, 372f);
        static readonly Color k_DockBorder = new(0.82f, 0.74f, 1f, 0.22f);
        static readonly Color k_DockFill = new(0.06f, 0.07f, 0.10f, 0.88f);
        static readonly Color k_PopoverFill = new(0.08f, 0.09f, 0.13f, 0.94f);

        [SerializeField] Transform m_Head;
        [SerializeField] Vector2 m_HeadOffset = new(0f, -0.34f);
        [SerializeField, Min(0.35f)] float m_Distance = 0.88f;
        [SerializeField] bool m_StartVisible = true;

        AICommandController m_AICommands;
        PassthroughController m_Passthrough;
        BackgroundModeController m_Background;
        StereoRig m_Rig;
        SpecterWindowHud m_Hud;
        SpatialBrowserWindow m_Browser;
        AirKeyboard m_Keyboard;
        Action m_OpenAppHub;

        RectTransform m_Surface;
        GameObject m_DockPanel;
        GameObject m_QuickMenuPanel;
        M3Button m_MicButton;
        M3Button m_ViewButton;
        M3Button m_QuickButton;
        M3Button m_DockToggleButton;
        M3Button m_StereoButton;
        M3Button m_BrowserButton;
        M3Button m_HudButton;
        M3Button m_KeyboardButton;

        bool m_DockVisible = true;
        bool m_QuickMenuOpen;
        bool m_MicMuted;

        public bool IsDockVisible => m_DockVisible;
        public bool IsQuickMenuOpen => m_QuickMenuOpen;
        public bool IsMicMuted => m_MicMuted;

        public void Bind(
            AICommandController aiCommands,
            PassthroughController passthrough,
            StereoRig rig,
            SpecterWindowHud hud,
            SpatialBrowserWindow browser,
            AirKeyboard keyboard,
            Action openAppHub)
        {
            m_AICommands = aiCommands;
            m_Passthrough = passthrough;
            m_Rig = rig;
            m_Hud = hud;
            m_Browser = browser;
            m_Keyboard = keyboard;
            m_OpenAppHub = openAppHub;
            if (m_Background == null)
                m_Background = FindAnyObjectByType<BackgroundModeController>();
            RefreshStates();
        }

        public void SetDockVisible(bool visible)
        {
            m_DockVisible = visible;
            if (m_DockPanel != null)
                m_DockPanel.SetActive(visible);
            if (!visible)
                SetQuickMenuOpen(false);
            if (m_DockToggleButton != null)
                m_DockToggleButton.Text = visible ? "Hide Dock" : "Show Dock";
        }

        public void ToggleDockVisible() => SetDockVisible(!m_DockVisible);

        public void SetQuickMenuOpen(bool open)
        {
            m_QuickMenuOpen = open && m_DockVisible;
            if (m_QuickMenuPanel != null)
                m_QuickMenuPanel.SetActive(m_QuickMenuOpen);
            if (m_QuickButton != null)
                m_QuickButton.Selected = m_QuickMenuOpen;
        }

        public void ToggleQuickMenu() => SetQuickMenuOpen(!m_QuickMenuOpen);

        public void SetMicMuted(bool muted)
        {
            m_MicMuted = muted;
            if (m_MicMuted && m_AICommands != null && m_AICommands.IsListening)
                _ = m_AICommands.StopAndTranscribe();
            RefreshStates();
        }

        public void ToggleMicOrVoice()
        {
            if (m_MicMuted)
            {
                m_MicMuted = false;
                if (m_AICommands != null)
                    m_AICommands.ToggleListening();
            }
            else if (m_AICommands != null && m_AICommands.IsListening)
            {
                m_AICommands.ToggleListening();
            }
            else
            {
                m_MicMuted = true;
            }
            RefreshStates();
        }

        public void ToggleViewMode()
        {
            if (m_Passthrough != null)
            {
                m_Passthrough.Toggle();
            }
            else if (m_Background != null)
            {
                var current = PlayerPrefs.GetInt("BackgroundMode", (int)BackgroundMode.Virtual);
                var next = current == (int)BackgroundMode.Passthrough
                    ? BackgroundMode.Virtual
                    : BackgroundMode.Passthrough;
                m_Background.SetMode(next);
            }
            RefreshStates();
        }

        public void ToggleStereoPresentation()
        {
            if (m_Rig != null)
                m_Rig.ToggleMono();
            RefreshStates();
        }

        public void RecenterAllWindows()
        {
            if (m_Hud != null)
                m_Hud.RecenterWindow();
            if (m_Browser != null && m_Browser.IsVisible)
                m_Browser.RecenterWindow();
        }

        public void CancelVoicePipeline()
        {
            if (m_Hud != null)
                m_Hud.CancelActiveCommand();
            RefreshStates();
        }

        void Awake()
        {
            SessionLog.KeepTag("[Dock]");
            if (m_Head == null && FindAnyObjectByType<HeadPoseFusion>() is { } head)
                m_Head = head.transform;
            if (m_Background == null)
                m_Background = FindAnyObjectByType<BackgroundModeController>();
            BuildDock();
            PositionSurface();
            SetDockVisible(m_StartVisible);
            RefreshStates();
        }

        void Update()
        {
            RefreshStates();
        }

        void BuildDock()
        {
            m_Surface = M3.Canvas("Specter Dock", transform, k_CanvasSize, m_Distance);
            m_Surface.gameObject.AddComponent<GazeCanvas>();

            // Floating Quick Menu popover above the dock bar.
            var popBorder = M3.Surface("Quick Menu Border", m_Surface, new Vector2(0f, 78f),
                new Vector2(564f, 176f), k_DockBorder, M3Theme.k_ShapeDialog);
            var popFill = M3.Surface("Quick Menu", popBorder.rectTransform, Vector2.zero,
                new Vector2(560f, 172f), k_PopoverFill, M3Theme.k_ShapeDialog - 1f).rectTransform;
            m_QuickMenuPanel = popBorder.gameObject;

            m_BrowserButton = M3.Button("Quick Browser", popFill, "Browser", M3Button.Variant.Tonal,
                new Vector2(-172f, 38f), () => { m_Browser?.ToggleVisible(); RefreshStates(); }, "open_with", 156f);
            m_HudButton = M3.Button("Quick HUD", popFill, "Command HUD", M3Button.Variant.Tonal,
                new Vector2(0f, 38f), () => { m_Hud?.ToggleVisible(); RefreshStates(); }, "auto_awesome", 156f);
            m_KeyboardButton = M3.Button("Quick Keyboard", popFill, "Keyboard", M3Button.Variant.Tonal,
                new Vector2(172f, 38f), ToggleKeyboard, "edit", 156f);

            m_StereoButton = M3.Button("Quick Stereo", popFill, "Stereo / Mono", M3Button.Variant.Outlined,
                new Vector2(-172f, -32f), ToggleStereoPresentation, "aspect_ratio", 156f);
            M3.Button("Quick Recenter", popFill, "Recenter", M3Button.Variant.Outlined,
                new Vector2(0f, -32f), RecenterAllWindows, "my_location", 156f);
            M3.Button("Quick Cancel AI", popFill, "Cancel AI", M3Button.Variant.Outlined,
                new Vector2(172f, -32f), CancelVoicePipeline, "stop", 156f);
            m_QuickMenuPanel.SetActive(false);

            // Main floating dock pill.
            var dockBorder = M3.Surface("Dock Border", m_Surface, new Vector2(0f, -62f),
                new Vector2(524f, 88f), k_DockBorder, M3Theme.k_ShapeFull);
            var dockFill = M3.Surface("Dock Pill", dockBorder.rectTransform, Vector2.zero,
                new Vector2(520f, 84f), k_DockFill, M3Theme.k_ShapeFull).rectTransform;
            m_DockPanel = dockBorder.gameObject;

            M3.ToolbarItem("Dock Apps", dockFill, "apps", "Apps", new Vector2(-192f, 0f), 88f, OpenApps);
            m_MicButton = M3.ToolbarItem("Dock Mic", dockFill, "auto_awesome", "Mic", new Vector2(-96f, 0f), 88f, ToggleMicOrVoice);
            m_ViewButton = M3.ToolbarItem("Dock View", dockFill, "view_in_ar", "View", new Vector2(0f, 0f), 88f, ToggleViewMode);
            m_QuickButton = M3.ToolbarItem("Dock Quick", dockFill, "view_agenda", "Quick", new Vector2(96f, 0f), 88f, ToggleQuickMenu);
            M3.ToolbarItem("Dock Settings", dockFill, "settings", "Settings", new Vector2(192f, 0f), 88f, SettingsPanelHub.Open);

            // Show/hide handle stays accessible even when the dock is hidden.
            m_DockToggleButton = M3.Button("Dock Handle", m_Surface, "Hide Dock", M3Button.Variant.Tonal,
                new Vector2(0f, -146f), ToggleDockVisible, width: 136f);
        }

        void OpenApps()
        {
            if (m_OpenAppHub != null)
                m_OpenAppHub();
            else
                SettingsPanelHub.Open();
        }

        void ToggleKeyboard()
        {
            if (m_Keyboard == null)
                m_Keyboard = FindAnyObjectByType<AirKeyboard>();
            if (m_Keyboard != null)
                m_Keyboard.SetVisible(!m_Keyboard.IsVisible);
            RefreshStates();
        }

        void RefreshStates()
        {
            var isListening = m_AICommands != null && m_AICommands.IsListening;
            if (m_MicButton != null)
            {
                m_MicButton.Selected = isListening && !m_MicMuted;
                m_MicButton.Icon = isListening ? "stop" : "auto_awesome";
                m_MicButton.Text = isListening ? "Stop" : (m_MicMuted ? "Muted" : "Mic");
            }
            if (m_ViewButton != null && m_Passthrough != null)
            {
                m_ViewButton.Selected = m_Passthrough.IsOn;
                m_ViewButton.Text = m_Passthrough.IsOn ? "AR Pass" : "Virtual";
            }
            if (m_StereoButton != null && m_Rig != null)
                m_StereoButton.Text = m_Rig.IsMono ? "Mono View" : "Stereo View";
            if (m_BrowserButton != null && m_Browser != null)
                m_BrowserButton.Selected = m_Browser.IsVisible;
            if (m_HudButton != null && m_Hud != null)
                m_HudButton.Selected = m_Hud.IsVisible;
            if (m_KeyboardButton != null && m_Keyboard != null)
                m_KeyboardButton.Selected = m_Keyboard.IsVisible;
        }

        void PositionSurface()
        {
            if (m_Head == null || m_Surface == null)
                return;
            var pos = m_Head.TransformPoint(new Vector3(m_HeadOffset.x, m_HeadOffset.y, m_Distance));
            m_Surface.SetPositionAndRotation(pos, m_Head.rotation);
        }
    }
}
