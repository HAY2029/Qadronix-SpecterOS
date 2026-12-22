using System;
using System.Collections.Generic;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Orion Vision OS-inspired floating bottom dock with Home/Apps, clear Voice/Stop control,
    /// AR/Virtual view toggle, Quick Menu popover (with Mute Mic, Tracking status, Cancel AI,
    /// Browser, Command HUD, Keyboard, Stereo/Mono, Recenter), Settings, lazy yaw-following
    /// stability, and a compact show/hide handle.
    /// </summary>
    public class SpecterDockBar : MonoBehaviour
    {
        const float k_FollowMarginDegrees = 12f;
        const float k_PositionSmoothTime = 0.30f;
        const float k_PulseSpeed = 6f;

        static readonly Vector2 k_CanvasSize = new(656f, 416f);
        static readonly Color k_DockBorder = new(0.82f, 0.74f, 1f, 0.42f);
        static readonly Color k_DockFill = new(0.06f, 0.07f, 0.10f, 0.92f);
        static readonly Color k_PopoverFill = new(0.07f, 0.08f, 0.12f, 0.96f);
        static readonly Color k_CancelPillFill = new(0.28f, 0.12f, 0.13f, 0.94f);
        static readonly Color k_CancelPillDisabled = new(0.16f, 0.17f, 0.21f, 0.70f);
        static readonly Color k_RecordingColor = new(1f, 0.45f, 0.42f, 1f);
        static readonly Color k_ConnectedColor = new(0.43f, 0.84f, 0.55f, 1f);
        static readonly Color k_WarningColor = new(0.98f, 0.78f, 0.35f, 1f);

        [SerializeField] Transform m_Head;
        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] Vector2 m_HeadOffset = new(0f, WindowLayout.DockOffsetY);
        [SerializeField, Min(0.35f)] float m_Distance = WindowLayout.DockDistance;
        [SerializeField] bool m_StartVisible = true;
        [SerializeField] bool m_LazyFollowHead = true;
        [Tooltip("Play a short click sound on each dock or quick menu press (rate-limited).")]
        [SerializeField] bool m_ClickSound = true;

        AICommandController m_AICommands;
        PassthroughController m_Passthrough;
        BackgroundModeController m_Background;
        StereoRig m_Rig;
        SpecterWindowHud m_Hud;
        SpatialBrowserWindow m_Browser;
        AirKeyboard m_Keyboard;
        Action m_OpenAppHub;

        RectTransform m_Surface;
        SpatialWindow m_Spatial;
        GameObject m_DockPanel;
        GameObject m_QuickMenuPanel;
        Image m_VoiceStatusDot;
        TMP_Text m_QuickTrackingText;
        TMP_Text m_QuickVoiceText;
        Image m_QuickCancelFill;
        Button m_QuickCancelButton;
        TMP_Text m_QuickCancelLabel;
        M3Button m_MicButton;
        M3Button m_MuteButton;
        M3Button m_ViewButton;
        M3Button m_QuickButton;
        M3Button m_DockToggleButton;
        M3Button m_StereoButton;
        M3Button m_BrowserButton;
        M3Button m_HudButton;
        M3Button m_KeyboardButton;
        M3Button m_AiKeyButton;
        GroqKeyPanel m_KeyPanel;

        bool m_DockVisible = true;
        bool m_QuickMenuOpen;
        bool m_MicMuted;

        // Lazy head-follow state reusing SettingsSummoner.FollowYaw so outer dock items stay easy to target.
        float m_DockYaw;
        bool m_FollowingYaw;
        float m_YawSpeed;
        Vector3 m_Center;
        Vector3 m_CenterVelocity;

        // Cached button states so Update() incurs zero redundant M3Button.Apply() calls or allocations.
        bool m_StatesInitialized;
        bool m_LastListening;
        bool m_LastProcessing;
        bool m_LastMuted;
        bool m_LastPassthroughOn;
        bool m_LastIsMono;
        bool m_LastBrowserVisible;
        bool m_LastHudVisible;
        bool m_LastKeyboardVisible;
        bool m_LastCanCancel;
        bool m_LastHasApiKey;
        SpatialTrackingFallback m_LastTracking;
        VoicePipelineStage m_LastVoiceStage;

        // Minimized windows: one icon per window not showing, in a row between the dock pill and
        // the quick menu. Rebuilt only when the set of windows changes, so no per-frame allocations.
        RectTransform m_Tray;
        readonly List<M3Button> m_TrayButtons = new();
        readonly List<WindowDeck.Entry> m_TrayEntries = new();
        int m_TrayLayoutVersion = -1;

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
            if (m_Fusion == null)
                m_Fusion = FindAnyObjectByType<HeadPoseFusion>();
            if (m_Head == null && m_Fusion != null)
                m_Head = m_Fusion.transform;
            if (m_KeyPanel == null)
                m_KeyPanel = FindAnyObjectByType<GroqKeyPanel>();
            if (m_Hud != null)
                m_Hud.SetMicMuted(m_MicMuted);
            RefreshStates(force: true);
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
            if (m_QuickMenuOpen)
                RefreshStates(force: true);
        }

        public void ToggleQuickMenu() => SetQuickMenuOpen(!m_QuickMenuOpen);

        public void SetMicMuted(bool muted)
        {
            m_MicMuted = muted;
            if (m_MicMuted && m_AICommands != null && m_AICommands.IsListening)
            {
                if (m_Hud != null)
                    m_Hud.CancelActiveCommand();
                else
                    m_AICommands.CancelListening();
            }
            if (m_Hud != null)
                m_Hud.SetMicMuted(m_MicMuted);
            RefreshStates(force: true);
        }

        public void ToggleMicMute() => SetMicMuted(!m_MicMuted);

        /// <summary>Starts voice listening immediately (unmuting if muted), or stops an active recording.</summary>
        public void ToggleMicOrVoice()
        {
            if (m_AICommands != null && m_AICommands.IsListening)
            {
                m_AICommands.ToggleListening();
            }
            else
            {
                if (m_MicMuted)
                {
                    m_MicMuted = false;
                    if (m_Hud != null)
                        m_Hud.SetMicMuted(false);
                }
                if (m_AICommands != null)
                    m_AICommands.ToggleListening();
            }
            RefreshStates(force: true);
        }

        // Reads the saved background mode instead of BackgroundModeController.CurrentMode, which is
        // only filled when that component's Start finishes.
        bool PassthroughActive() =>
            SpatialStability.IsPassthroughActive(m_Passthrough,
                PlayerPrefs.HasKey(SpatialStability.BackgroundModePrefsKey),
                PlayerPrefs.GetInt(SpatialStability.BackgroundModePrefsKey, (int)BackgroundMode.Virtual));

        public void ToggleViewMode()
        {
            if (m_Passthrough != null)
            {
                m_Passthrough.Toggle();
            }
            else if (m_Background != null)
            {
                var next = PassthroughActive() ? BackgroundMode.Virtual : BackgroundMode.Passthrough;
                m_Background.SetMode(next);
            }
            RefreshStates(force: true);
        }

        public void ToggleStereoPresentation()
        {
            if (m_Rig != null)
                m_Rig.ToggleMono();
            RefreshStates(force: true);
        }

        /// <summary>Recenters the Dock and every registered window. Each window moves only itself to
        /// its own default pose, clear of the others; unregistered demo canvases stay where they are.</summary>
        public void RecenterAllWindows()
        {
            WindowRegistry.RecenterAll();
        }

        /// <summary>Returns every window to its default pose, clear of the others (the Arrange button).</summary>
        public void ArrangeWindows()
        {
            WindowDeck.ArrangeAll();
            RefreshStates(force: true);
        }

        /// <summary>Hides every window; each becomes an icon in the Dock tray (the Close All button).</summary>
        public void CloseAllWindows()
        {
            WindowDeck.CloseAll();
            RefreshStates(force: true);
        }

        public void RecenterDock()
        {
            if (m_Head == null)
                ResolveHeadAndFusion();
            if (m_Head == null)
                return;
            m_DockYaw = HeadYaw();
            m_FollowingYaw = false;
            m_YawSpeed = 0f;
            m_Center = m_Head.position;
            m_CenterVelocity = Vector3.zero;
            PlaceSurface();
        }

        public void CancelVoicePipeline()
        {
            if (m_Hud != null)
                m_Hud.CancelActiveCommand();
            else if (m_AICommands != null)
                m_AICommands.CancelListening();
            RefreshStates(force: true);
        }

        void Awake()
        {
            SessionLog.KeepTag("[Dock]");
            ResolveHeadAndFusion();
            if (m_Background == null)
                m_Background = FindAnyObjectByType<BackgroundModeController>();
            BuildDock();
            m_Spatial = m_Surface.gameObject.AddComponent<SpatialWindow>();
            m_Spatial.Configure(WindowRegistry.DockId, m_Surface, m_Head);
            // The dock follows the head by design, so it has no saved pose; it only recenters itself.
            m_Spatial.PersistPose = false;
            m_Spatial.RecenterRequested += RecenterDock;
            RecenterDock();
            SetDockVisible(m_StartVisible);
            RefreshStates(force: true);
        }

        void Update()
        {
            RefreshStates(force: false);
            UpdateVoiceDotPulse();
            RefreshTray();
        }

        void LateUpdate()
        {
            if (!m_LazyFollowHead || m_Head == null || m_Surface == null)
                return;
            var dt = Time.unscaledDeltaTime;
            m_DockYaw = SettingsSummoner.FollowYaw(m_DockYaw, HeadYaw(), DeadZoneDegrees(),
                ref m_FollowingYaw, ref m_YawSpeed, dt);
            m_Center = Vector3.SmoothDamp(m_Center, m_Head.position, ref m_CenterVelocity,
                k_PositionSmoothTime, Mathf.Infinity, dt);
            PlaceSurface();
        }

        void ResolveHeadAndFusion()
        {
            if (m_Fusion == null)
                m_Fusion = FindAnyObjectByType<HeadPoseFusion>();
            if (m_Head == null && m_Fusion != null)
                m_Head = m_Fusion.transform;
        }

        float HeadYaw()
        {
            if (m_Head == null)
                return m_DockYaw;
            var flat = Vector3.ProjectOnPlane(m_Head.forward, Vector3.up);
            return flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat.normalized, Vector3.up).eulerAngles.y : m_DockYaw;
        }

        float DeadZoneDegrees()
        {
            var halfWidth = M3Theme.DpToMeters(k_CanvasSize.x * 0.5f, m_Distance);
            return Mathf.Atan2(halfWidth, m_Distance) * Mathf.Rad2Deg + k_FollowMarginDegrees;
        }

        void BuildDock()
        {
            m_Surface = M3.Canvas("Specter Dock", transform, k_CanvasSize, m_Distance);
            m_Surface.gameObject.AddComponent<GazeCanvas>();

            // Floating Quick Menu popover raised slightly toward the viewer above the dock bar.
            var popBorder = M3.Surface("Quick Menu Border", m_Surface, new Vector2(0f, 140f),
                new Vector2(628f, 272f), k_DockBorder, M3Theme.k_ShapeDialog);
            GlassTheme.ApplyRing(popBorder, M3Theme.k_ShapeDialog);
            popBorder.rectTransform.localPosition = new Vector3(0f, 140f, -M3Theme.k_ElevationPopup);
            GlassTheme.AddSoftShadow(popBorder.rectTransform, M3Theme.k_ShapeDialog);
            var popFillImage = M3.Surface("Quick Menu", popBorder.rectTransform, Vector2.zero,
                new Vector2(624f, 268f), k_PopoverFill, M3Theme.k_ShapeDialog - 1f);
            GlassTheme.Register(popFillImage, k_PopoverFill);
            var popFill = popFillImage.rectTransform;
            m_QuickMenuPanel = popBorder.gameObject;

            BuildQuickMenuHeader(popFill);

            m_BrowserButton = M3.Button("Quick Browser", popFill, "Browser", M3Button.Variant.Tonal,
                new Vector2(-196f, 40f), () => { m_Browser?.ToggleVisible(); RefreshStates(force: true); }, "open_with", 184f);
            m_HudButton = M3.Button("Quick HUD", popFill, "Command HUD", M3Button.Variant.Tonal,
                new Vector2(0f, 40f), () => { m_Hud?.ToggleVisible(); RefreshStates(force: true); }, "auto_awesome", 184f);
            m_KeyboardButton = M3.Button("Quick Keyboard", popFill, "Keyboard", M3Button.Variant.Tonal,
                new Vector2(196f, 40f), ToggleKeyboard, "edit", 184f);

            m_StereoButton = M3.Button("Quick Stereo", popFill, "Stereo View", M3Button.Variant.Outlined,
                new Vector2(-196f, -30f), ToggleStereoPresentation, "aspect_ratio", 184f);
            M3.Button("Quick Recenter", popFill, "Recenter", M3Button.Variant.Outlined,
                new Vector2(0f, -30f), RecenterAllWindows, "my_location", 184f);
            m_MuteButton = M3.Button("Quick Mute", popFill, "Mute Mic", M3Button.Variant.Outlined,
                new Vector2(196f, -30f), ToggleMicMute, "stop", 184f);
            m_AiKeyButton = M3.Button("Quick AI Key", popFill, "AI / Voice", M3Button.Variant.Tonal,
                new Vector2(-196f, -100f), ToggleAiKeyPanel, "key", 184f);
            M3.Button("Quick Arrange", popFill, "Arrange", M3Button.Variant.Outlined,
                new Vector2(0f, -100f), ArrangeWindows, "grid_view", 184f);
            M3.Button("Quick Close All", popFill, "Close All", M3Button.Variant.Outlined,
                new Vector2(196f, -100f), CloseAllWindows, "close", 184f);
            m_QuickMenuPanel.SetActive(false);

            // Main floating dock pill.
            var dockBorder = M3.Surface("Dock Border", m_Surface, new Vector2(0f, -78f),
                new Vector2(568f, 92f), k_DockBorder, M3Theme.k_ShapeFull);
            GlassTheme.ApplyRing(dockBorder, M3Theme.k_ShapeFull);
            GlassTheme.AddSoftShadow(dockBorder.rectTransform, M3Theme.k_ShapeFull, spread: 5f);
            var dockFillImage = M3.Surface("Dock Pill", dockBorder.rectTransform, Vector2.zero,
                new Vector2(564f, 88f), k_DockFill, M3Theme.k_ShapeFull);
            GlassTheme.Register(dockFillImage, k_DockFill);
            var dockFill = dockFillImage.rectTransform;
            m_DockPanel = dockBorder.gameObject;

            M3.ToolbarItem("Dock Apps", dockFill, "apps", "Apps", new Vector2(-208f, 0f), 92f, OpenApps);
            m_MicButton = M3.ToolbarItem("Dock Mic", dockFill, "auto_awesome", "Voice", new Vector2(-104f, 0f), 92f, ToggleMicOrVoice);
            m_VoiceStatusDot = M3.Surface("Voice Status Dot", (RectTransform)m_MicButton.transform,
                new Vector2(22f, 26f), new Vector2(10f, 10f), M3Theme.Outline, M3Theme.k_ShapeFull);
            m_ViewButton = M3.ToolbarItem("Dock View", dockFill, "view_in_ar", "Virtual", new Vector2(0f, 0f), 92f, ToggleViewMode);
            m_QuickButton = M3.ToolbarItem("Dock Quick", dockFill, "view_agenda", "Quick", new Vector2(104f, 0f), 92f, ToggleQuickMenu);
            M3.ToolbarItem("Dock Settings", dockFill, "settings", "Settings", new Vector2(208f, 0f), 92f, SettingsPanelHub.Open);

            // Show/hide handle stays accessible even when the dock is hidden.
            m_DockToggleButton = M3.Button("Dock Handle", m_Surface, "Hide Dock", M3Button.Variant.Tonal,
                new Vector2(0f, -164f), ToggleDockVisible, width: 152f);
            m_Tray = M3.Group("Minimized Windows", m_Surface, new Vector2(0f, -16f), new Vector2(600f, 32f));
            WireClickFeedback();
            RefreshTray();
        }

        // Shows an icon for each window that is minimized or closed, in the order windows registered,
        // centred above the dock pill. Clicking one opens that window (minimizing the other of its group).
        void RefreshTray()
        {
            if (m_Tray == null)
                return;
            if (m_TrayLayoutVersion != WindowDeck.LayoutVersion)
            {
                m_TrayLayoutVersion = WindowDeck.LayoutVersion;
                for (var i = 0; i < m_TrayButtons.Count; i++)
                {
                    if (m_TrayButtons[i] != null)
                        Destroy(m_TrayButtons[i].gameObject);
                }
                m_TrayButtons.Clear();
                m_TrayEntries.Clear();
                var entries = WindowDeck.Entries;
                for (var i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    var id = entry.Id;
                    var button = M3.IconButton("Tray " + entry.Title, m_Tray, entry.Icon, M3Button.Variant.Tonal,
                        Vector2.zero, () => WindowDeck.Open(id), 32f);
                    if (button != null && button.Button != null)
                    {
                        var target = button;
                        button.Button.onClick.AddListener(() =>
                        {
                            target.Flash();
                            if (m_ClickSound)
                                ClickFeedback.Play();
                        });
                    }
                    m_TrayButtons.Add(button);
                    m_TrayEntries.Add(entry);
                }
            }
            var visible = 0;
            for (var i = 0; i < m_TrayEntries.Count; i++)
            {
                var entry = m_TrayEntries[i];
                if (entry != null && entry.IsOpen != null && !entry.IsOpen())
                    visible++;
            }
            const float spacing = 38f;
            var total = visible * spacing - spacing;
            var slot = 0;
            for (var i = 0; i < m_TrayButtons.Count && i < m_TrayEntries.Count; i++)
            {
                var button = m_TrayButtons[i];
                if (button == null)
                    continue;
                var entry = m_TrayEntries[i];
                var show = entry != null && entry.IsOpen != null && !entry.IsOpen();
                if (button.gameObject.activeSelf != show)
                    button.gameObject.SetActive(show);
                if (!show)
                    continue;
                ((RectTransform)button.transform).anchoredPosition =
                    new Vector2(-total * 0.5f + slot * spacing, 0f);
                slot++;
            }
        }

        // Adds the visual flash and optional click sound to every dock and quick menu button.
        void WireClickFeedback()
        {
            foreach (var button in GetComponentsInChildren<M3Button>(true))
            {
                var target = button;
                if (target.Button != null)
                {
                    target.Button.onClick.AddListener(() =>
                    {
                        target.Flash();
                        if (m_ClickSound)
                            ClickFeedback.Play();
                    });
                }
            }
            if (m_QuickCancelButton != null)
                m_QuickCancelButton.onClick.AddListener(() =>
                {
                    if (m_ClickSound)
                        ClickFeedback.Play();
                });
        }

        void BuildQuickMenuHeader(RectTransform popFill)
        {
            var header = M3.Group("Quick Menu Header", popFill, new Vector2(0f, 102f), new Vector2(588f, 44f));
            m_QuickTrackingText = M3.Text("Tracking Summary", header, "Tracking: HUD Fallback",
                M3Theme.Type.LabelLarge, new Vector2(-150f, 0f), new Vector2(260f, 28f),
                M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_QuickTrackingText.textWrappingMode = TextWrappingModes.NoWrap;

            m_QuickVoiceText = M3.Text("Voice Summary", header, "Voice: Idle",
                M3Theme.Type.LabelLarge, new Vector2(56f, 0f), new Vector2(140f, 28f),
                M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);
            m_QuickVoiceText.textWrappingMode = TextWrappingModes.NoWrap;

            m_QuickCancelFill = M3.Surface("Quick Cancel AI", header, new Vector2(214f, 0f),
                new Vector2(132f, 34f), k_CancelPillDisabled, M3Theme.k_ShapeFull, raycastTarget: true);
            m_QuickCancelButton = m_QuickCancelFill.gameObject.AddComponent<Button>();
            m_QuickCancelButton.transition = Selectable.Transition.None;
            m_QuickCancelButton.targetGraphic = m_QuickCancelFill;
            m_QuickCancelButton.onClick.AddListener(CancelVoicePipeline);

            var stateLayer = M3.Surface("State Layer", m_QuickCancelFill.rectTransform, Vector2.zero,
                new Vector2(132f, 34f), Color.clear, M3Theme.k_ShapeFull);
            m_QuickCancelFill.gameObject.AddComponent<M3StateLayer>()
                .Initialize(stateLayer, m_QuickCancelButton, M3Theme.Error);

            m_QuickCancelLabel = M3.Text("Label", m_QuickCancelFill.rectTransform, "Cancel AI",
                M3Theme.Type.LabelLarge, Vector2.zero, new Vector2(112f, 24f),
                M3Theme.WithAlpha(M3Theme.OnSurface, M3Theme.k_DisabledContent), TextAlignmentOptions.Center);
            m_QuickCancelLabel.textWrappingMode = TextWrappingModes.NoWrap;
        }

        void OpenApps()
        {
            if (m_OpenAppHub != null)
                m_OpenAppHub();
            else
                SettingsPanelHub.Open();
        }

        void ToggleAiKeyPanel()
        {
            if (m_KeyPanel == null)
                m_KeyPanel = FindAnyObjectByType<GroqKeyPanel>();
            if (m_KeyPanel != null)
                m_KeyPanel.ToggleVisible();
            RefreshStates(force: true);
        }

        void ToggleKeyboard()
        {
            if (m_Keyboard == null)
                m_Keyboard = FindAnyObjectByType<AirKeyboard>();
            if (m_Keyboard != null)
                m_Keyboard.SetVisible(!m_Keyboard.IsVisible);
            RefreshStates(force: true);
        }

        void RefreshStates(bool force)
        {
            var isListening = m_AICommands != null && m_AICommands.IsListening;
            var isProcessing = m_Hud != null && m_Hud.IsProcessing;
            var voiceStage = m_Hud != null ? m_Hud.CurrentVoiceStage
                : SpatialPipelineState.ResolveVoiceStage(m_AICommands != null ? m_AICommands.Status : "Ready", isListening, false);
            var canCancel = isListening || isProcessing || voiceStage == VoicePipelineStage.Processing;
            var passthroughOn = PassthroughActive();
            var isMono = m_Rig != null && m_Rig.IsMono;
            var browserVisible = m_Browser != null && m_Browser.IsVisible;
            var hudVisible = m_Hud != null && m_Hud.IsVisible;
            var keyboardVisible = m_Keyboard != null && m_Keyboard.IsVisible;
            var tracking = SpatialPipelineState.ResolveTrackingFallback(
                m_Fusion != null,
                m_Fusion != null && m_Fusion.CurrentMode == HeadPoseFusion.Mode.SixDof,
                m_Fusion != null && m_Fusion.IsArTracking);

            if (m_MicButton != null &&
                (force || !m_StatesInitialized ||
                 m_LastListening != isListening ||
                 m_LastProcessing != isProcessing ||
                 m_LastMuted != m_MicMuted))
            {
                m_MicButton.Selected = isListening || isProcessing;
                m_MicButton.Icon = isListening ? "stop" : "auto_awesome";
                m_MicButton.Text = isListening ? "Stop"
                    : (isProcessing ? "Busy" : (m_MicMuted ? "Muted" : "Voice"));
            }

            if (m_MuteButton != null && (force || !m_StatesInitialized || m_LastMuted != m_MicMuted))
            {
                m_MuteButton.Selected = m_MicMuted;
                m_MuteButton.Text = m_MicMuted ? "Unmute Mic" : "Mute Mic";
            }

            if (m_ViewButton != null && (m_Passthrough != null || m_Background != null) &&
                (force || !m_StatesInitialized || m_LastPassthroughOn != passthroughOn))
            {
                m_ViewButton.Selected = passthroughOn;
                m_ViewButton.Text = passthroughOn ? "AR Pass" : "Virtual";
            }

            if (m_StereoButton != null && m_Rig != null && (force || !m_StatesInitialized || m_LastIsMono != isMono))
                m_StereoButton.Text = isMono ? "Mono View" : "Stereo View";

            if (m_BrowserButton != null && m_Browser != null &&
                (force || !m_StatesInitialized || m_LastBrowserVisible != browserVisible))
                m_BrowserButton.Selected = browserVisible;

            if (m_HudButton != null && m_Hud != null &&
                (force || !m_StatesInitialized || m_LastHudVisible != hudVisible))
                m_HudButton.Selected = hudVisible;

            if (m_KeyboardButton != null && m_Keyboard != null &&
                (force || !m_StatesInitialized || m_LastKeyboardVisible != keyboardVisible))
                m_KeyboardButton.Selected = keyboardVisible;

            if (m_QuickTrackingText != null && (force || !m_StatesInitialized || m_LastTracking != tracking))
            {
                m_QuickTrackingText.text = "Tracking: " + SpatialPipelineState.FormatTrackingLabel(tracking);
                m_QuickTrackingText.color = tracking switch
                {
                    SpatialTrackingFallback.ArCore6Dof => k_ConnectedColor,
                    SpatialTrackingFallback.ThreeDofGyro => k_WarningColor,
                    _ => M3Theme.OnSurfaceVariant,
                };
            }

            if (m_QuickVoiceText != null &&
                (force || !m_StatesInitialized || m_LastVoiceStage != voiceStage || m_LastMuted != m_MicMuted))
            {
                var summary = m_MicMuted && !isListening ? "Muted" : voiceStage.ToString();
                m_QuickVoiceText.text = "Voice: " + summary;
                m_QuickVoiceText.color = isListening
                    ? k_RecordingColor
                    : (voiceStage == VoicePipelineStage.Error ? M3Theme.Error
                    : (m_MicMuted ? k_WarningColor : M3Theme.OnSurfaceVariant));
            }

            if (m_QuickCancelButton != null && (force || !m_StatesInitialized || m_LastCanCancel != canCancel))
            {
                m_QuickCancelButton.interactable = canCancel;
                if (m_QuickCancelFill != null)
                    m_QuickCancelFill.color = canCancel ? k_CancelPillFill : k_CancelPillDisabled;
                if (m_QuickCancelLabel != null)
                    m_QuickCancelLabel.color = canCancel
                        ? M3Theme.Error
                        : M3Theme.WithAlpha(M3Theme.OnSurface, M3Theme.k_DisabledContent);
            }

            var hasApiKey = m_AICommands != null && m_AICommands.HasApiKey;
            if (m_AiKeyButton != null && m_AICommands != null &&
                (force || !m_StatesInitialized || m_LastHasApiKey != hasApiKey))
            {
                m_AiKeyButton.Selected = hasApiKey;
                m_AiKeyButton.Text = hasApiKey ? "AI Ready" : "AI / Voice";
            }

            m_LastListening = isListening;
            m_LastProcessing = isProcessing;
            m_LastMuted = m_MicMuted;
            m_LastPassthroughOn = passthroughOn;
            m_LastIsMono = isMono;
            m_LastBrowserVisible = browserVisible;
            m_LastHudVisible = hudVisible;
            m_LastKeyboardVisible = keyboardVisible;
            m_LastCanCancel = canCancel;
            m_LastHasApiKey = hasApiKey;
            m_LastTracking = tracking;
            m_LastVoiceStage = voiceStage;
            m_StatesInitialized = true;
        }

        void UpdateVoiceDotPulse()
        {
            if (m_VoiceStatusDot == null)
                return;
            if (m_LastListening)
            {
                var pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * k_PulseSpeed);
                m_VoiceStatusDot.color = M3Theme.WithAlpha(k_RecordingColor, Mathf.Lerp(0.45f, 1f, pulse));
            }
            else if (m_LastProcessing)
            {
                var pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * k_PulseSpeed);
                m_VoiceStatusDot.color = M3Theme.WithAlpha(M3Theme.Primary, Mathf.Lerp(0.40f, 1f, pulse));
            }
            else if (m_MicMuted)
            {
                m_VoiceStatusDot.color = k_WarningColor;
            }
            else
            {
                m_VoiceStatusDot.color = M3Theme.Outline;
            }
        }

        void PlaceSurface()
        {
            if (m_Surface == null)
                return;
            var yawRotation = Quaternion.Euler(0f, m_DockYaw, 0f);
            var offset = SpatialStability.ClampHeadOffset(new Vector3(m_HeadOffset.x, m_HeadOffset.y, m_Distance));
            var position = m_Center + yawRotation * offset;
            m_Surface.SetPositionAndRotation(position, yawRotation);
        }
    }
}
