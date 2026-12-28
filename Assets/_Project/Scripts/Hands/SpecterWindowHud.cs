using System;
using System.Globalization;
using System.Threading.Tasks;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace CardboardXR.Hands
{
    /// <summary>Modern AR OS HUD window presenting live status, pipeline badge, AirKeyboard-fed search bar, and AI response bar.</summary>
    public class SpecterWindowHud : MonoBehaviour
    {
        const string k_DefaultPipelineStage = "Speech-to-Text → LLM";
        const string k_DefaultProcessingText = "جاري المعالجة...";
        const string k_DefaultReadyText = "Ready";
        const string k_DefaultPlaceholder = "Type or speak an AR command...";
        const float k_ClockRefreshSeconds = 1f;
        const float k_NetworkRefreshSeconds = 2f;
        const float k_PulseSpeed = 6f;

        public const float HudWidthDp = 760f;
        public const float HudHeightDp = 312f;
        static readonly Vector2 k_CanvasSize = new(HudWidthDp, HudHeightDp);

        // One button cycles the three main-screen sizes: Normal covers about 60 degrees at 1.5 m,
        // Large and Cinema enlarge the same layout uniformly so no text or button is clipped.
        public const int HudSizePresetCount = 3;
        public const string HudSizePrefsKey = "CardboardXR.Hud.Size";
        public const string HudLayoutVersionKey = "CardboardXR.Window.hud.layoutVersion";
        public const int HudLayoutVersion = 2;
        public static readonly float[] HudSizeScales = { 1.1f, 1.25f, 1.4f };
        public static readonly string[] HudSizeLabels = { "عادي", "كبير", "سينما" };

        public static float HudAngularWidthDegrees(float scale) =>
            2f * Mathf.Atan(M3Theme.DpToMeters(HudWidthDp * scale, WindowLayout.HudDistance) * 0.5f /
                WindowLayout.HudDistance) * Mathf.Rad2Deg;

        public static float HudAngularHeightDegrees(float scale) =>
            2f * Mathf.Atan(M3Theme.DpToMeters(HudHeightDp * scale, WindowLayout.HudDistance) * 0.5f /
                WindowLayout.HudDistance) * Mathf.Rad2Deg;

        /// <summary>Older builds saved a smaller HUD pose and scale; clear it once so the new big
        /// default size is not overridden by the old saved size. Pure.</summary>
        public static bool NeedsHudLayoutMigration(int savedVersion) => savedVersion < HudLayoutVersion;
        static readonly Color k_StatusBarColor = M3Theme.SurfaceBar;
        static readonly Color k_StatusBarBorderColor = M3Theme.GlassBorder;
        static readonly Color k_WindowBorderColor = M3Theme.GlassBorder;
        static readonly Color k_WindowBodyColor = M3Theme.PanelFill;
        static readonly Color k_BadgeFillColor = M3Theme.BadgeFill;
        static readonly Color k_TrackingPillColor = M3Theme.TrackingFill;
        static readonly Color k_TrackingArFillColor = M3Theme.ConnectedFill;
        static readonly Color k_TrackingWarnFillColor = M3Theme.WarningFill;
        static readonly Color k_SearchBorderColor = M3Theme.BorderSubtle;
        static readonly Color k_SearchFocusBorderColor = M3Theme.FocusBorder;
        static readonly Color k_SearchFillColor = M3Theme.FieldFill;
        static readonly Color k_DividerColor = M3Theme.Divider;
        static readonly Color k_FooterFillColor = M3Theme.SurfaceFooterSoft;
        static readonly Color k_RecordingColor = M3Theme.Recording;
        static readonly Color k_RecordingPillColor = M3Theme.RecordingFill;
        static readonly Color k_ConnectedColor = M3Theme.Connected;
        static readonly Color k_WarningColor = M3Theme.Warning;

        [SerializeField] Transform m_Head;
        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] AirKeyboard m_Keyboard;
        [SerializeField] AICommandController m_AICommands;
        [SerializeField] WindowManipulator m_Window;
        SpatialWindow m_Spatial;
        [SerializeField] Vector2 m_HeadOffset = new(0f, WindowLayout.HudOffsetY);
        [SerializeField, Min(0.35f)] float m_Distance = WindowLayout.HudDistance;
        [SerializeField] string m_DefaultPipelineStage = k_DefaultPipelineStage;
        [SerializeField] string m_ProcessingText = k_DefaultProcessingText;

        RectTransform m_Surface;
        TMP_Text m_ClockText;
        Image m_TrackingPillFill;
        TMP_Text m_TrackingText;
        TMP_Text m_NetworkText;
        Image m_NetworkDot;
        Image m_AddButtonFill;
        TMP_Text m_AddButtonLabel;
        Image m_SizeButtonFill;
        TMP_Text m_SizeButtonLabel;
        GameObject m_RecordingIndicator;
        Image m_RecordingDot;
        TMP_Text m_RecordingLabel;
        TMP_Text m_PipelineBadgeText;
        Image m_SearchBorder;
        Image m_BodyFill;
        TMP_InputField m_SearchInput;
        M3Button m_VoiceButton;
        M3Button m_CancelButton;
        M3Button m_KeyboardButton;
        Image m_FooterDot;
        TMP_Text m_FooterStatusText;
        Func<bool> m_IsBrowserVisible;
        Keyboard m_HardwareKeyboard;

        string m_PipelineStage = k_DefaultPipelineStage;
        float m_NextClockRefresh;
        float m_NextNetworkRefresh;
        bool m_IsProcessing;
        bool m_HasResponse;
        bool m_IsError;
        bool m_IsVisible = true;
        bool m_AcceptKeyboardInput = true;
        bool m_MicMuted;
        bool m_SkipNextKeyChar;
        bool m_Subscribed;
        bool m_SuppressCaretSync;
        bool m_CancelPending;
        int m_CaretIndex;
        int m_CommandSequence;
        float m_LastSubmitTime = float.NegativeInfinity;
        VoicePipelineStage m_VoiceStage = VoicePipelineStage.Idle;
        int m_HudSizePreset;

        // Cached visual state to avoid per-frame M3Button.Apply() calls and GC allocations.
        bool m_ControlsInitialized;
        bool m_LastVoiceSelected;
        bool m_LastVoiceMuted;
        string m_LastVoiceText;
        string m_LastVoiceIcon;
        bool m_LastCanCancel;
        bool m_LastKeyboardSelected;
        bool m_LastBrowserOpen;
        SpatialTrackingFallback m_LastTrackingFallback;
        bool m_TrackingInitialized;

        public RectTransform Surface => m_Surface;
        public TMP_InputField SearchInput => m_SearchInput;
        public string PipelineStage => m_PipelineStage;
        public bool IsProcessing => m_IsProcessing;
        public bool IsError => m_IsError;
        public bool IsVisible => m_IsVisible;
        public bool IsMicMuted => m_MicMuted;
        public bool AcceptsKeyboardInput => m_AcceptKeyboardInput;
        public VoicePipelineStage CurrentVoiceStage => m_VoiceStage;

        /// <summary>Raised when the user presses the (+ Web) button in the top status bar.</summary>
        public event Action AddWindowRequested;

        /// <summary>Raised when the user selects this HUD's search input to reclaim keyboard focus.</summary>
        public event Action InputFocusRequested;

        /// <summary>Raised when the HUD is shown or hidden, so keyboard ownership can be refreshed.</summary>
        public event Action<bool> VisibilityChanged;

        /// <summary>Explicitly wires existing input and AI components without replacing their logic.</summary>
        public void Bind(AirKeyboard keyboard, AICommandController aiCommands)
        {
            Unsubscribe();
            m_Keyboard = keyboard;
            m_AICommands = aiCommands;
            if (isActiveAndEnabled)
                Subscribe();
            UpdateControlStates(force: true);
        }

        /// <summary>Supplies live browser visibility so the top bar (+ Web) pill reflects open state.</summary>
        public void BindBrowserState(Func<bool> isBrowserVisible)
        {
            m_IsBrowserVisible = isBrowserVisible;
            UpdateBrowserButtonState(force: true);
        }

        /// <summary>Updates the top pipeline badge text programmatically.</summary>
        public void SetPipelineStage(string stage)
        {
            var value = string.IsNullOrWhiteSpace(stage) ? k_DefaultPipelineStage : stage.Trim();
            m_PipelineStage = value;
            if (m_PipelineBadgeText != null)
            {
                var rtl = ArabicText.ContainsArabic(value);
                m_PipelineBadgeText.isRightToLeftText = rtl;
                m_PipelineBadgeText.alignment = rtl ? TextAlignmentOptions.Right : TextAlignmentOptions.Center;
                m_PipelineBadgeText.text = rtl ? ArabicText.Shape(value) : value;
            }
            Debug.Log($"[HUD] Pipeline stage: {value}");
        }

        /// <summary>Shows or hides the entire HUD window surface.</summary>
        public void SetVisible(bool visible)
        {
            var changed = m_IsVisible != visible;
            m_IsVisible = visible;
            if (m_Surface != null)
                M3Fade.SetShown(m_Surface.gameObject, visible);
            if (changed)
            {
                VisibilityChanged?.Invoke(visible);
                WindowDeck.NotifyVisibility(WindowRegistry.HudId, visible);
            }
        }

        public void ToggleVisible() => SetVisible(!m_IsVisible);

        public void Minimize() => SetVisible(false);

        public void Close() => SetVisible(false);

        /// <summary>Enables or pauses AirKeyboard typing into this window (e.g., while another window owns focus).</summary>
        public void SetAcceptKeyboardInput(bool accept)
        {
            m_AcceptKeyboardInput = accept;
            UpdateSearchFocusVisual();
        }

        /// <summary>Syncs microphone mute state with SpecterDockBar so HUD voice actions never bypass mute.</summary>
        public void SetMicMuted(bool muted)
        {
            m_MicMuted = muted;
            if (muted && m_AICommands != null && m_AICommands.IsListening)
                CancelActiveCommand();
            UpdateControlStates(force: true);
        }

        /// <summary>Cancels any in-flight command response or recording state without uploading or executing stale audio.</summary>
        public void CancelActiveCommand()
        {
            m_CommandSequence++;
            var wasListening = m_AICommands != null && m_AICommands.IsListening;
            var wasBusy = wasListening || m_IsProcessing ||
                          m_VoiceStage == VoicePipelineStage.Listening ||
                          m_VoiceStage == VoicePipelineStage.Processing;
            m_CancelPending = wasBusy;
            if (m_AICommands != null && (wasListening || m_VoiceStage == VoicePipelineStage.Processing))
                m_AICommands.CancelListening();
            m_VoiceStage = VoicePipelineStage.Cancelled;
            SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
            SetStatusText("Cancelled", isProcessing: false, isResponse: false, isError: false);
            UpdateRecordingIndicator();
            UpdateControlStates(force: true);
        }

        /// <summary>Updates the bottom status bar text explicitly.</summary>
        public void SetStatusText(string text, bool isProcessing = false, bool isResponse = false, bool isError = false)
        {
            m_IsProcessing = isProcessing;
            m_HasResponse = isResponse;
            m_IsError = isError;
            if (m_FooterStatusText != null)
            {
                var shown = string.IsNullOrEmpty(text) ? k_DefaultReadyText : text;
                var rtl = ArabicText.ContainsArabic(shown);
                m_FooterStatusText.isRightToLeftText = rtl;
                m_FooterStatusText.alignment = rtl ? TextAlignmentOptions.Right : TextAlignmentOptions.Left;
                m_FooterStatusText.text = ArabicText.Shape(shown);
            }
            UpdateFooterDot();
        }

        /// <summary>Clears the command search field and resets caret position.</summary>
        public void ClearSearchInput()
        {
            if (m_SearchInput == null)
                return;
            m_SuppressCaretSync = true;
            m_SearchInput.text = string.Empty;
            m_SuppressCaretSync = false;
            m_CaretIndex = 0;
            SyncCaret();
        }

        /// <summary>Sends the current search field text to AICommandController.ProcessCommand and clears the field.</summary>
        public void SubmitCurrentCommand()
        {
            if (m_SearchInput == null)
                return;
            var command = m_SearchInput.text;
            if (string.IsNullOrWhiteSpace(command))
                return;
            // TMP's onSubmit and AirKeyboard's KEY ENTER can both fire for one Enter press.
            if (!SpatialStability.ConsumeSubmit(ref m_LastSubmitTime, Time.unscaledTime))
                return;
            ClearSearchInput();
            _ = DispatchCommandAsync(command.Trim());
        }

        void Awake()
        {
            SessionLog.KeepTag("[HUD]");
            ResolveReferences();
            m_PipelineStage = string.IsNullOrWhiteSpace(m_DefaultPipelineStage)
                ? k_DefaultPipelineStage
                : m_DefaultPipelineStage.Trim();
            BuildHud();
            ApplyBackground();
            ConfigureSpatialWindow();
            WindowDeck.Register(WindowRegistry.HudId, "HUD", "auto_awesome", WindowDeck.MainGroup,
                () => m_IsVisible, () => SetVisible(true), () => SetVisible(false));
            WindowDeck.NotifyVisibility(WindowRegistry.HudId, m_IsVisible);
            EnsureHudLayoutVersion();
            m_HudSizePreset = Mathf.Clamp(PlayerPrefs.GetInt(HudSizePrefsKey, 0), 0, HudSizePresetCount - 1);
            if (m_Spatial == null || !m_Spatial.TryApplySavedPose())
                PositionRelativeToHead(yawOffsetDegrees: 0f);
            ApplyHudSizePreset(m_HudSizePreset, save: false);
            RefreshClock();
            RefreshNetworkStatus();
            RefreshTrackingStatus(force: true);
            UpdateSearchFocusVisual();
            UpdateRecordingIndicator();
            UpdateControlStates(force: true);
        }

        void OnEnable()
        {
            ResolveReferences();
            Subscribe();
            SyncHardwareKeyboard();
            HudBackgrounds.Changed += ApplyBackground;
            ApplyBackground();
            RefreshClock();
            RefreshNetworkStatus();
            RefreshTrackingStatus(force: true);
            UpdateRecordingIndicator();
            UpdateControlStates(force: true);
        }

        void OnDisable()
        {
            Unsubscribe();
            HudBackgrounds.Changed -= ApplyBackground;
        }

        void OnDestroy()
        {
            if (m_HardwareKeyboard != null)
                m_HardwareKeyboard.onTextInput -= HandleHardwareTextInput;
            WindowDeck.Unregister(WindowRegistry.HudId);
        }

        void Update()
        {
            PollHardwareKeyboard();
            if (Time.unscaledTime >= m_NextClockRefresh)
            {
                m_NextClockRefresh = Time.unscaledTime + k_ClockRefreshSeconds;
                RefreshClock();
            }
            if (Time.unscaledTime >= m_NextNetworkRefresh)
            {
                m_NextNetworkRefresh = Time.unscaledTime + k_NetworkRefreshSeconds;
                RefreshNetworkStatus();
                RefreshTrackingStatus(force: false);
            }
            UpdateRecordingIndicator();
            if (m_IsProcessing || (m_AICommands != null && m_AICommands.IsListening))
                UpdateFooterDot();
            UpdateControlStates(force: false);
        }

        void ResolveReferences()
        {
            if (m_Fusion == null)
                m_Fusion = FindAnyObjectByType<HeadPoseFusion>();
            if (m_Head == null && m_Fusion != null)
                m_Head = m_Fusion.transform;
            if (m_Keyboard == null)
                m_Keyboard = GetComponent<AirKeyboard>();
            if (m_Keyboard == null)
                m_Keyboard = FindAnyObjectByType<AirKeyboard>();
            if (m_AICommands == null)
                m_AICommands = GetComponent<AICommandController>();
            if (m_AICommands == null)
                m_AICommands = FindAnyObjectByType<AICommandController>();
        }

        void Subscribe()
        {
            if (m_Subscribed)
                return;
            if (m_Keyboard != null)
            {
                m_Keyboard.OnCommand += HandleKeyboardCommand;
                m_Keyboard.OnKeyPressed += HandleKeyPressed;
            }
            if (m_AICommands != null)
                m_AICommands.StatusChanged += HandleAIStatusChanged;
            m_Subscribed = true;
        }

        void Unsubscribe()
        {
            if (!m_Subscribed)
                return;
            if (m_Keyboard != null)
            {
                m_Keyboard.OnCommand -= HandleKeyboardCommand;
                m_Keyboard.OnKeyPressed -= HandleKeyPressed;
            }
            if (m_AICommands != null)
                m_AICommands.StatusChanged -= HandleAIStatusChanged;
            m_Subscribed = false;
        }

        void BuildHud()
        {
            m_Surface = M3.Canvas("Specter HUD Window", transform, k_CanvasSize, m_Distance);
            m_Surface.gameObject.AddComponent<GazeCanvas>();
            if (m_Window == null)
                m_Window = m_Surface.gameObject.AddComponent<WindowManipulator>();
            m_Window.SetReferenceScale(Vector3.one * M3Theme.DpToMeters(1f, m_Distance));

            BuildStatusBar();
            BuildWindowBody();
        }

        // Registers the HUD in WindowRegistry under its own id, so it keeps its own saved pose and is
        // never moved by another window opening.
        void ConfigureSpatialWindow()
        {
            if (m_Surface == null)
                return;
            m_Spatial = m_Surface.GetComponent<SpatialWindow>();
            if (m_Spatial == null)
                m_Spatial = m_Surface.gameObject.AddComponent<SpatialWindow>();
            m_Spatial.Configure(WindowRegistry.HudId, m_Surface, m_Head);
            m_Spatial.RecenterRequested -= HandleRecenterRequested;
            m_Spatial.RecenterRequested += HandleRecenterRequested;
        }

        void HandleRecenterRequested() => RecenterWindow();

        void BuildStatusBar()
        {
            var barBorder = M3.Surface("Top Status Bar Border", m_Surface, new Vector2(0f, 136f),
                new Vector2(760f, 40f), k_StatusBarBorderColor, M3Theme.k_ShapeFull);
            GlassTheme.ApplyRing(barBorder, M3Theme.k_ShapeFull);
            GlassTheme.AddSoftShadow(barBorder.rectTransform, M3Theme.k_ShapeFull, spread: 4f);
            var barFill = M3.Surface("Top Status Bar", barBorder.rectTransform, Vector2.zero,
                new Vector2(756f, 36f), k_StatusBarColor, M3Theme.k_ShapeFull);
            GlassTheme.Register(barFill, k_StatusBarColor);
            var bar = barFill.rectTransform;

            m_ClockText = M3.Text("Clock", bar, "--:--", M3Theme.Type.TitleMedium,
                new Vector2(-324f, 0f), new Vector2(76f, 28f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            m_ClockText.textWrappingMode = TextWrappingModes.NoWrap;

            m_TrackingPillFill = M3.Surface("Tracking Pill", bar, new Vector2(-184f, 0f),
                new Vector2(148f, 26f), k_TrackingPillColor, M3Theme.k_ShapeFull);
            m_TrackingText = M3.Text("Tracking Label", m_TrackingPillFill.rectTransform, "HUD Fallback",
                M3Theme.Type.LabelLarge, Vector2.zero, new Vector2(132f, 22f),
                M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);
            m_TrackingText.textWrappingMode = TextWrappingModes.NoWrap;

            var recPill = M3.Surface("Recording Indicator", bar, new Vector2(-42f, 0f), new Vector2(92f, 26f),
                k_RecordingPillColor, M3Theme.k_ShapeFull);
            m_RecordingIndicator = recPill.gameObject;
            m_RecordingDot = M3.Surface("Rec Dot", recPill.rectTransform, new Vector2(-24f, 0f),
                new Vector2(10f, 10f), k_RecordingColor, M3Theme.k_ShapeFull);
            m_RecordingLabel = M3.Text("Rec Label", recPill.rectTransform, "REC", M3Theme.Type.LabelLarge,
                new Vector2(10f, 0f), new Vector2(46f, 22f), k_RecordingColor, TextAlignmentOptions.Center);
            m_RecordingLabel.textWrappingMode = TextWrappingModes.NoWrap;
            m_RecordingIndicator.SetActive(false);

            var network = M3.Group("Network Status", bar, new Vector2(156f, 0f), new Vector2(128f, 28f));
            m_NetworkDot = M3.Surface("Network Dot", network, new Vector2(-44f, 0f),
                new Vector2(9f, 9f), M3Theme.Error, M3Theme.k_ShapeFull);
            m_NetworkText = M3.Text("Network Label", network, "Offline", M3Theme.Type.BodyMedium,
                new Vector2(12f, 0f), new Vector2(96f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Right);
            m_NetworkText.textWrappingMode = TextWrappingModes.NoWrap;

            m_AddButtonFill = M3.Surface("Add Window Button", bar, new Vector2(310f, 0f), new Vector2(108f, 28f),
                k_BadgeFillColor, M3Theme.k_ShapeFull, raycastTarget: true);
            var addBtn = m_AddButtonFill.gameObject.AddComponent<Button>();
            addBtn.transition = Selectable.Transition.None;
            addBtn.targetGraphic = m_AddButtonFill;
            addBtn.onClick.AddListener(() => AddWindowRequested?.Invoke());

            var addStateLayer = M3.Surface("State Layer", m_AddButtonFill.rectTransform, Vector2.zero,
                new Vector2(108f, 28f), Color.clear, M3Theme.k_ShapeFull);
            m_AddButtonFill.gameObject.AddComponent<M3StateLayer>()
                .Initialize(addStateLayer, addBtn, M3Theme.OnPrimaryContainer);

            m_AddButtonLabel = M3.Text("Plus Label", m_AddButtonFill.rectTransform, "+ Web", M3Theme.Type.LabelLarge,
                Vector2.zero, new Vector2(92f, 24f), M3Theme.OnPrimaryContainer, TextAlignmentOptions.Center);
            m_AddButtonLabel.textWrappingMode = TextWrappingModes.NoWrap;

            // One size button between the recording pill and the network status: cycles Normal,
            // Large and Cinema for the main screen.
            m_SizeButtonFill = M3.Surface("HUD Size Button", bar, new Vector2(47f, 0f), new Vector2(80f, 28f),
                k_BadgeFillColor, M3Theme.k_ShapeFull, raycastTarget: true);
            var sizeBtn = m_SizeButtonFill.gameObject.AddComponent<Button>();
            sizeBtn.transition = Selectable.Transition.None;
            sizeBtn.targetGraphic = m_SizeButtonFill;
            sizeBtn.onClick.AddListener(CycleHudSize);
            var sizeStateLayer = M3.Surface("State Layer", m_SizeButtonFill.rectTransform, Vector2.zero,
                new Vector2(80f, 28f), Color.clear, M3Theme.k_ShapeFull);
            m_SizeButtonFill.gameObject.AddComponent<M3StateLayer>()
                .Initialize(sizeStateLayer, sizeBtn, M3Theme.OnPrimaryContainer);
            m_SizeButtonLabel = M3.Text("Size Label", m_SizeButtonFill.rectTransform, HudSizeLabels[0],
                M3Theme.Type.LabelLarge, Vector2.zero, new Vector2(70f, 24f), M3Theme.OnPrimaryContainer,
                TextAlignmentOptions.Center);
            m_SizeButtonLabel.textWrappingMode = TextWrappingModes.NoWrap;
            m_SizeButtonLabel.overflowMode = TextOverflowModes.Overflow;
        }

        void BuildWindowBody()
        {
            var bodyOutline = M3.Surface("Window Border", m_Surface, new Vector2(0f, -26f),
                new Vector2(760f, 260f), k_WindowBorderColor, M3Theme.k_ShapePanel);
            GlassTheme.ApplyRing(bodyOutline, M3Theme.k_ShapePanel);
            GlassTheme.AddSoftShadow(bodyOutline.rectTransform, M3Theme.k_ShapePanel);
            var bodyFill = M3.Surface("Window Body", bodyOutline.rectTransform, Vector2.zero,
                new Vector2(756f, 256f), k_WindowBodyColor, M3Theme.k_ShapePanel - 1f);
            m_BodyFill = bodyFill;
            GlassTheme.Register(bodyFill, k_WindowBodyColor);
            var body = bodyFill.rectTransform;

            // Header row: subtle brand title and live voice pipeline stage pill.
            var brand = M3.Text("Brand", body, "SpecterOS", M3Theme.Type.LabelLarge,
                new Vector2(-286f, 102f), new Vector2(120f, 26f),
                M3Theme.WithAlpha(M3Theme.OnSurfaceVariant, 0.88f), TextAlignmentOptions.Left);
            brand.textWrappingMode = TextWrappingModes.NoWrap;

            var badge = M3.Surface("Pipeline Badge", body, new Vector2(0f, 102f),
                new Vector2(316f, 30f), k_BadgeFillColor, M3Theme.k_ShapeFull).rectTransform;
            M3.Icon("Badge Icon", badge, "auto_awesome", M3Theme.k_IconSmall, new Vector2(-134f, 0f), M3Theme.OnPrimaryContainer);
            m_PipelineBadgeText = M3.Text("Pipeline Text", badge, m_PipelineStage, M3Theme.Type.LabelLarge,
                new Vector2(12f, 0f), new Vector2(260f, 26f), M3Theme.OnPrimaryContainer, TextAlignmentOptions.Center);
            m_PipelineBadgeText.textWrappingMode = TextWrappingModes.NoWrap;
            // Vision: a small eye button that captures the screen once and asks the visual assistant.
            M3.IconButton("Ask Vision", body, "visibility", M3Button.Variant.Tonal,
                new Vector2(190f, 102f), AskVision, 40f);
            M3.IconButton("Minimize HUD", body, "minimize", M3Button.Variant.Text,
                new Vector2(250f, 102f), Minimize, 40f);
            M3.IconButton("Close HUD", body, "close", M3Button.Variant.Text,
                new Vector2(304f, 102f), Close, 40f);

            BuildSearchBar(body);
            BuildQuickControls(body);

            M3.Surface("Divider", body, new Vector2(0f, -55f), new Vector2(700f, 1.5f), k_DividerColor, 0f);
            BuildFooterStatusBar(body);
        }

        // Background lives inside the screen body only: transparent glass, dark, gradient, or one of
        // the code-generated images. The room stays visible around the rounded window.
        void ApplyBackground()
        {
            if (m_BodyFill == null)
                return;
            var style = HudBackgrounds.Current;
            if (style == HudBackgroundStyle.Glass)
            {
                M3Shapes.Apply(m_BodyFill, M3Theme.k_ShapePanel - 1f);
                m_BodyFill.color = k_WindowBodyColor;
                GlassTheme.Register(m_BodyFill, k_WindowBodyColor);
            }
            else if (style == HudBackgroundStyle.Dark)
            {
                GlassTheme.Unregister(m_BodyFill);
                M3Shapes.Apply(m_BodyFill, M3Theme.k_ShapePanel - 1f);
                m_BodyFill.color = M3Theme.Surface;
            }
            else
            {
                GlassTheme.Unregister(m_BodyFill);
                var sprite = HudBackgrounds.SpriteFor(style);
                if (sprite != null)
                {
                    m_BodyFill.sprite = sprite;
                    m_BodyFill.type = Image.Type.Simple;
                    m_BodyFill.fillCenter = true;
                    m_BodyFill.pixelsPerUnitMultiplier = 1f;
                    m_BodyFill.color = Color.white;
                }
            }
        }

        void BuildSearchBar(RectTransform body)
        {
            m_SearchBorder = M3.Surface("Search Bar Border", body, new Vector2(0f, 48f),
                new Vector2(700f, 58f), k_SearchBorderColor, M3Theme.k_ShapeFull);
            GlassTheme.ApplyRing(m_SearchBorder, M3Theme.k_ShapeFull);
            var pillFill = M3.Surface("Search Bar Pill", m_SearchBorder.rectTransform, Vector2.zero,
                new Vector2(696f, 54f), k_SearchFillColor, M3Theme.k_ShapeFull);
            GlassTheme.Register(pillFill, k_SearchFillColor);
            var pill = pillFill.rectTransform;

            M3.Icon("Search Icon", pill, "auto_awesome", M3Theme.k_IconMedium, new Vector2(-316f, 0f), M3Theme.Primary);
            m_SearchInput = CreateInputField(pill, new Vector2(-36f, 0f), new Vector2(514f, 44f));

            M3.IconButton("Clear Search", pill, "close", M3Button.Variant.Text,
                new Vector2(248f, 0f), ClearSearchInput, 40f);
            M3.IconButton("Send Command", pill, "chevron_right", M3Button.Variant.Filled,
                new Vector2(306f, 0f), SubmitCurrentCommand, 44f);
        }

        TMP_InputField CreateInputField(RectTransform parent, Vector2 position, Vector2 size)
        {
            var root = new GameObject("Command Input", typeof(RectTransform));
            root.transform.SetParent(parent, false);
            var rootRect = (RectTransform)root.transform;
            rootRect.anchoredPosition = position;
            rootRect.sizeDelta = size;
            var hitTarget = root.AddComponent<Image>();
            hitTarget.color = Color.clear;
            hitTarget.raycastTarget = true;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewportGo.transform.SetParent(rootRect, false);
            var viewport = (RectTransform)viewportGo.transform;
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(4f, 0f);
            viewport.offsetMax = new Vector2(-4f, 0f);

            var assets = M3Assets.Instance;
            var font = assets != null ? assets.Regular : null;

            var placeholder = NewInputText("Placeholder", viewport, font, k_DefaultPlaceholder,
                M3Theme.WithAlpha(M3Theme.OnSurfaceVariant, 0.78f), FontStyles.Italic);
            var text = NewInputText("Text", viewport, font, string.Empty, M3Theme.OnSurface, FontStyles.Normal);

            var input = root.AddComponent<TMP_InputField>();
            input.targetGraphic = hitTarget;
            input.textViewport = viewport;
            input.textComponent = text;
            input.placeholder = placeholder;
            if (font != null)
                input.fontAsset = font;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.richText = false;
            input.shouldHideSoftKeyboard = true;
            input.characterLimit = 240;
            input.customCaretColor = true;
            input.caretColor = M3Theme.Primary;
            input.selectionColor = M3Theme.WithAlpha(M3Theme.Primary, 0.35f);
            input.transition = Selectable.Transition.None;
            input.onSelect.AddListener(_ =>
            {
                SetAcceptKeyboardInput(true);
                InputFocusRequested?.Invoke();
            });
            input.onValueChanged.AddListener(HandleInputValueChanged);
            input.onSubmit.AddListener(_ => SubmitCurrentCommand());
            var arabicDisplay = root.AddComponent<TMPArabicDisplay>();
            arabicDisplay.Initialize(input, text);
            return input;
        }

        static TextMeshProUGUI NewInputText(string name, RectTransform parent, TMP_FontAsset font, string content,
            Color color, FontStyles style)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var tmp = go.AddComponent<TextMeshProUGUI>();
            if (font != null)
                tmp.font = font;
            tmp.fontSize = 18f;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Left;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.raycastTarget = false;
            tmp.text = content;
            return tmp;
        }

        void BuildQuickControls(RectTransform body)
        {
            m_VoiceButton = M3.Button("Voice Toggle", body, "Voice Command", M3Button.Variant.Tonal,
                new Vector2(-254f, -18f), ToggleVoiceListening, "auto_awesome", width: 192f);
            m_CancelButton = M3.Button("Cancel Command", body, "Cancel", M3Button.Variant.Outlined,
                new Vector2(-74f, -18f), CancelActiveCommand, "stop", width: 144f);
            m_KeyboardButton = M3.Button("Keyboard Toggle", body, "Keyboard", M3Button.Variant.Tonal,
                new Vector2(92f, -18f), ToggleKeyboardVisibility, "edit", width: 164f);
            M3.Button("Recenter Window", body, "Recenter", M3Button.Variant.Outlined,
                new Vector2(268f, -18f), RecenterWindow, "my_location", width: 164f);
        }

        void BuildFooterStatusBar(RectTransform body)
        {
            var footerFill = M3.Surface("Footer Status Bar", body, new Vector2(0f, -91f),
                new Vector2(700f, 52f), k_FooterFillColor, 18f);
            GlassTheme.Register(footerFill, k_FooterFillColor);
            var footer = footerFill.rectTransform;
            m_FooterDot = M3.Surface("Status Dot", footer, new Vector2(-326f, 0f),
                new Vector2(10f, 10f), M3Theme.Outline, M3Theme.k_ShapeFull);
            m_FooterStatusText = M3.Text("Status Text", footer, k_DefaultReadyText, M3Theme.Type.BodyLarge,
                new Vector2(14f, 0f), new Vector2(640f, 44f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            m_FooterStatusText.maxVisibleLines = 2;
        }

        /// <summary>The eye button in the header: one snapshot to the vision assistant, on request only.</summary>
        public void AskVision()
        {
            if (VisionAssistant.AskManual())
                return;
            m_VoiceStage = VoicePipelineStage.Error;
            SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
            SetStatusText("المساعد البصري غير متاح", isProcessing: false, isResponse: false, isError: true);
            UpdateControlStates(force: true);
        }

        void ToggleVoiceListening()
        {
            if (m_AICommands == null)
            {
                m_VoiceStage = VoicePipelineStage.Error;
                SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
                SetStatusText("AI controller unavailable", isProcessing: false, isResponse: false, isError: true);
                UpdateControlStates(force: true);
                return;
            }
            if (m_MicMuted && !m_AICommands.IsListening)
            {
                m_VoiceStage = VoicePipelineStage.Error;
                SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
                SetStatusText("Microphone muted — unmute from Dock Quick Menu",
                    isProcessing: false, isResponse: false, isError: true);
                UpdateControlStates(force: true);
                return;
            }
            m_CancelPending = false;
            m_AICommands.ToggleListening();
            UpdateRecordingIndicator();
            UpdateControlStates(force: true);
        }

        void ToggleKeyboardVisibility()
        {
            if (m_Keyboard == null)
                m_Keyboard = FindAnyObjectByType<AirKeyboard>();
            if (m_Keyboard == null)
                return;
            m_Keyboard.SetVisible(!m_Keyboard.IsVisible);
            UpdateControlStates(force: true);
        }

        public void RecenterWindow() => RecenterWindow(0f);

        public void RecenterWindow(float yawOffsetDegrees)
        {
            if (m_Head == null)
                ResolveReferences();
            m_Window?.StopActiveTransition();
            var offset = new Vector3(m_HeadOffset.x, m_HeadOffset.y, m_Distance);
            var scale = HudSizeScales[Mathf.Clamp(m_HudSizePreset, 0, HudSizePresetCount - 1)];
            var clearYaw = WindowRegistry.FindClearYaw(WindowRegistry.HudId, m_Head, offset, m_Distance,
                k_CanvasSize.x * scale, k_CanvasSize.y * scale);
            PositionRelativeToHead(yawOffsetDegrees + clearYaw, smooth: true);
        }

        /// <summary>The one size button: Normal -> Large -> Cinema -> Normal, saved for next launch.</summary>
        public void CycleHudSize()
        {
            ApplyHudSizePreset((m_HudSizePreset + 1) % HudSizePresetCount, save: true);
        }

        public void ApplyHudSizePreset(int preset, bool save)
        {
            m_HudSizePreset = Mathf.Clamp(preset, 0, HudSizePresetCount - 1);
            if (m_Window == null && m_Surface != null)
                m_Window = m_Surface.GetComponent<WindowManipulator>();
            var scale = HudSizeScales[m_HudSizePreset];
            if (m_Window != null)
                m_Window.Resize(scale);
            if (save)
            {
                PlayerPrefs.SetInt(HudSizePrefsKey, m_HudSizePreset);
                PlayerPrefs.Save();
                Debug.Log($"[HUD] Size preset {HudSizeLabels[m_HudSizePreset]} ({scale:F2}x, " +
                    $"{HudAngularWidthDegrees(scale):F0} deg wide)");
            }
            UpdateSizeButtonLabel();
        }

        void UpdateSizeButtonLabel()
        {
            if (m_SizeButtonLabel == null)
                return;
            var label = HudSizeLabels[Mathf.Clamp(m_HudSizePreset, 0, HudSizePresetCount - 1)];
            m_SizeButtonLabel.isRightToLeftText = ArabicText.ContainsArabic(label);
            m_SizeButtonLabel.text = ArabicText.Shape(label);
        }

        void EnsureHudLayoutVersion()
        {
            var saved = PlayerPrefs.GetInt(HudLayoutVersionKey, 0);
            if (!NeedsHudLayoutMigration(saved))
                return;
            // The old default canvas was smaller and closer. Drop the old saved HUD pose and scale
            // once so the new big default layout and Normal preset take effect.
            SpatialWindow.ClearSavedPose(WindowRegistry.HudId);
            PlayerPrefs.SetInt(HudLayoutVersionKey, HudLayoutVersion);
            PlayerPrefs.Save();
            Debug.Log("[HUD] Cleared old saved HUD size for the new large-screen layout");
        }

        void HandleKeyboardCommand(string command)
        {
            if (!m_IsVisible || !m_AcceptKeyboardInput || string.IsNullOrEmpty(command))
                return;
            if (command.StartsWith("KEY_COMBO ", StringComparison.Ordinal))
            {
                var combo = command.Substring("KEY_COMBO ".Length);
                m_SkipNextKeyChar = combo.IndexOf("CTRL", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    combo.IndexOf("ALT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    combo.IndexOf("WIN", StringComparison.OrdinalIgnoreCase) >= 0;
                return;
            }

            m_SkipNextKeyChar = false;
            switch (command)
            {
                case "KEY SPACE":
                    InsertCharacter(' ');
                    break;
                case "KEY BACKSPACE":
                    DeleteCharacterBeforeCaret();
                    break;
                case "KEY ENTER":
                    SubmitCurrentCommand();
                    break;
                case "KEY ESC":
                    ClearSearchInput();
                    break;
                case "KEY LEFT":
                    MoveCaret(-1);
                    break;
                case "KEY RIGHT":
                    MoveCaret(1);
                    break;
                case "KEY UP":
                    MoveCaret(-m_CaretIndex);
                    break;
                case "KEY DOWN":
                {
                    var length = m_SearchInput != null && m_SearchInput.text != null ? m_SearchInput.text.Length : 0;
                    MoveCaret(length - m_CaretIndex);
                    break;
                }
            }
        }

        // Physical keyboard (Bluetooth, USB, or a PC keyboard in the Editor): the air keyboard
        // still works through HandleKeyboardCommand, and the physical one types into the same
        // field through Input System's text event. When the TMP field itself holds EventSystem
        // selection it handles the keys, so skip to avoid double input.
        void SyncHardwareKeyboard()
        {
            var current = Keyboard.current;
            if (ReferenceEquals(current, m_HardwareKeyboard))
                return;
            if (m_HardwareKeyboard != null)
                m_HardwareKeyboard.onTextInput -= HandleHardwareTextInput;
            m_HardwareKeyboard = current;
            if (m_HardwareKeyboard != null)
                m_HardwareKeyboard.onTextInput += HandleHardwareTextInput;
        }

        bool IsSearchFieldSelected()
        {
            var eventSystem = EventSystem.current;
            return eventSystem != null && m_SearchInput != null &&
                   eventSystem.currentSelectedGameObject == m_SearchInput.gameObject;
        }

        void PollHardwareKeyboard()
        {
            SyncHardwareKeyboard();
            if (m_HardwareKeyboard == null || !m_IsVisible || !m_AcceptKeyboardInput || IsSearchFieldSelected())
                return;
            if (m_HardwareKeyboard.backspaceKey.wasPressedThisFrame)
                DeleteCharacterBeforeCaret();
            if (m_HardwareKeyboard.enterKey.wasPressedThisFrame || m_HardwareKeyboard.numpadEnterKey.wasPressedThisFrame)
                SubmitCurrentCommand();
            if (m_HardwareKeyboard.escapeKey.wasPressedThisFrame)
                ClearSearchInput();
            if (m_HardwareKeyboard.leftArrowKey.wasPressedThisFrame)
                MoveCaret(-1);
            if (m_HardwareKeyboard.rightArrowKey.wasPressedThisFrame)
                MoveCaret(1);
        }

        void HandleHardwareTextInput(char character)
        {
            if (!m_IsVisible || !m_AcceptKeyboardInput || IsSearchFieldSelected())
                return;
            if (!char.IsControl(character))
                InsertCharacter(character);
        }

        void HandleKeyPressed(char character)
        {
            if (!m_IsVisible || !m_AcceptKeyboardInput)
                return;
            if (m_SkipNextKeyChar)
            {
                m_SkipNextKeyChar = false;
                return;
            }
            if (!char.IsControl(character))
                InsertCharacter(character);
        }

        void HandleInputValueChanged(string value)
        {
            if (m_SuppressCaretSync || m_SearchInput == null)
                return;
            var length = value != null ? value.Length : 0;
            m_CaretIndex = Mathf.Clamp(m_SearchInput.caretPosition, 0, length);
        }

        void InsertCharacter(char character)
        {
            if (m_SearchInput == null)
                return;
            var current = m_SearchInput.text ?? string.Empty;
            if (m_SearchInput.characterLimit > 0 && current.Length >= m_SearchInput.characterLimit)
                return;
            m_CaretIndex = Mathf.Clamp(m_CaretIndex, 0, current.Length);
            m_SuppressCaretSync = true;
            m_SearchInput.text = current.Insert(m_CaretIndex, character.ToString());
            m_SuppressCaretSync = false;
            m_CaretIndex++;
            SyncCaret();
        }

        void DeleteCharacterBeforeCaret()
        {
            if (m_SearchInput == null)
                return;
            var current = m_SearchInput.text ?? string.Empty;
            m_CaretIndex = Mathf.Clamp(m_CaretIndex, 0, current.Length);
            if (m_CaretIndex <= 0)
                return;
            m_SuppressCaretSync = true;
            m_SearchInput.text = current.Remove(m_CaretIndex - 1, 1);
            m_SuppressCaretSync = false;
            m_CaretIndex--;
            SyncCaret();
        }

        void MoveCaret(int delta)
        {
            if (m_SearchInput == null)
                return;
            var length = m_SearchInput.text != null ? m_SearchInput.text.Length : 0;
            m_CaretIndex = Mathf.Clamp(m_CaretIndex + delta, 0, length);
            SyncCaret();
        }

        void SyncCaret()
        {
            if (m_SearchInput == null)
                return;
            var length = m_SearchInput.text != null ? m_SearchInput.text.Length : 0;
            m_CaretIndex = Mathf.Clamp(m_CaretIndex, 0, length);
            m_SearchInput.caretPosition = m_CaretIndex;
            m_SearchInput.stringPosition = m_CaretIndex;
            m_SearchInput.ForceLabelUpdate();
        }

        async Task DispatchCommandAsync(string command)
        {
            if (m_AICommands == null)
            {
                Debug.LogWarning("[HUD] AICommandController is missing");
                m_VoiceStage = VoicePipelineStage.Error;
                SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
                SetStatusText("AI controller unavailable", isProcessing: false, isResponse: false, isError: true);
                return;
            }

            var sequence = ++m_CommandSequence;
            m_CancelPending = false;
            var processingLabel = string.IsNullOrEmpty(m_ProcessingText) ? k_DefaultProcessingText : m_ProcessingText;
            m_VoiceStage = VoicePipelineStage.Processing;
            SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
            SetStatusText(processingLabel, isProcessing: true, isResponse: false, isError: false);
            UpdateControlStates(force: true);

            try
            {
                var response = await m_AICommands.ProcessCommand(command);
                if (this == null || sequence != m_CommandSequence)
                    return;
                m_VoiceStage = SpatialPipelineState.ResolveVoiceStage(response, false, false);
                SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
                var isErr = m_VoiceStage == VoicePipelineStage.Error;
                var isResp = !isErr && m_VoiceStage != VoicePipelineStage.Cancelled && m_VoiceStage != VoicePipelineStage.Idle;
                SetStatusText(string.IsNullOrWhiteSpace(response) ? "Done" : response,
                    isProcessing: false, isResponse: isResp, isError: isErr);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[HUD] Failed to process command: {e.Message}");
                if (this == null || sequence != m_CommandSequence)
                    return;
                m_VoiceStage = VoicePipelineStage.Error;
                SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
                SetStatusText("Command failed; check the AI log for details",
                    isProcessing: false, isResponse: false, isError: true);
            }
            finally
            {
                if (this != null)
                    UpdateControlStates(force: true);
            }
        }

        void HandleAIStatusChanged(string status)
        {
            if (m_CancelPending)
            {
                if (status != "Listening..." && status != AICommandController.StatusListening)
                {
                    if (status != "Thinking..." && status != AICommandController.StatusThinking)
                        m_CancelPending = false;
                    UpdateRecordingIndicator();
                    UpdateControlStates(force: true);
                    return;
                }
                m_CancelPending = false;
            }
            var processingLabel = string.IsNullOrEmpty(m_ProcessingText) ? k_DefaultProcessingText : m_ProcessingText;
            var (text, isProcessing, isResponse) = ClassifyAIStatus(status, processingLabel);
            m_VoiceStage = SpatialPipelineState.ResolveVoiceStage(status, m_AICommands != null && m_AICommands.IsListening, false);
            SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
            SetStatusText(text, isProcessing: isProcessing, isResponse: isResponse,
                isError: m_VoiceStage == VoicePipelineStage.Error);
            UpdateRecordingIndicator();
            UpdateControlStates(force: true);
        }

        public static (string text, bool isProcessing, bool isResponse) ClassifyAIStatus(
            string status, string processingText = k_DefaultProcessingText)
        {
            if (status == AICommandController.StatusThinking)
                return (status, true, false);
            if (status == VisionAssistant.StatusCapturing)
                return (status, true, false);
            if (status == "Thinking...")
                return (string.IsNullOrEmpty(processingText) ? k_DefaultProcessingText : processingText, true, false);
            if (status == "Listening..." || status == AICommandController.StatusListening)
                return (status, false, false);
            if (status == AICommandController.StatusDone)
                return (status, false, true);
            if (IsErrorOrIdleStatus(status))
                return (status, false, false);
            return (status, false, true);
        }

        static bool IsErrorOrIdleStatus(string status)
        {
            if (string.IsNullOrWhiteSpace(status))
                return true;
            if (status is "Ready" or "Not listening" or "Cancelled")
                return true;
            return SpatialPipelineState.IsErrorStatus(status);
        }

        void RefreshClock()
        {
            if (m_ClockText != null)
                m_ClockText.text = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        void RefreshNetworkStatus()
        {
            var (label, connected) = FormatNetworkStatus(Application.internetReachability);
            if (m_NetworkText != null)
            {
                m_NetworkText.text = label;
                m_NetworkText.color = connected ? M3Theme.OnSurface : M3Theme.Error;
            }
            if (m_NetworkDot != null)
                m_NetworkDot.color = connected ? k_ConnectedColor : M3Theme.Error;
        }

        void RefreshTrackingStatus(bool force)
        {
            var hasFusion = m_Fusion != null;
            var isSixDof = hasFusion && m_Fusion.CurrentMode == HeadPoseFusion.Mode.SixDof;
            var isArTracking = hasFusion && m_Fusion.IsArTracking;
            var fallback = SpatialPipelineState.ResolveTrackingFallback(hasFusion, isSixDof, isArTracking);
            if (!force && m_TrackingInitialized && fallback == m_LastTrackingFallback)
                return;
            m_TrackingInitialized = true;
            m_LastTrackingFallback = fallback;
            if (m_TrackingText != null)
            {
                m_TrackingText.text = SpatialPipelineState.FormatTrackingLabel(fallback);
                m_TrackingText.color = fallback switch
                {
                    SpatialTrackingFallback.ArCore6Dof => k_ConnectedColor,
                    SpatialTrackingFallback.ThreeDofGyro => k_WarningColor,
                    _ => M3Theme.OnSurfaceVariant,
                };
            }
            if (m_TrackingPillFill != null)
            {
                m_TrackingPillFill.color = fallback switch
                {
                    SpatialTrackingFallback.ArCore6Dof => k_TrackingArFillColor,
                    SpatialTrackingFallback.ThreeDofGyro => k_TrackingWarnFillColor,
                    _ => k_TrackingPillColor,
                };
            }
        }

        void UpdateRecordingIndicator()
        {
            var isListening = m_AICommands != null && m_AICommands.IsListening;
            if (m_RecordingIndicator != null && m_RecordingIndicator.activeSelf != isListening)
            {
                m_RecordingIndicator.SetActive(isListening);
                if (!isListening && m_RecordingDot != null)
                    m_RecordingDot.rectTransform.localScale = Vector3.one;
            }
            if (!isListening)
                return;

            var pulse = PulseValue(Time.unscaledTime);
            var alpha = Mathf.Lerp(0.45f, 1f, pulse);
            if (m_RecordingDot != null)
            {
                m_RecordingDot.color = M3Theme.WithAlpha(k_RecordingColor, alpha);
                m_RecordingDot.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.88f, 1.16f, pulse);
            }
            if (m_RecordingLabel != null)
                m_RecordingLabel.color = M3Theme.WithAlpha(k_RecordingColor, Mathf.Lerp(0.75f, 1f, pulse));
        }

        void UpdateFooterDot()
        {
            if (m_FooterDot == null)
                return;
            var isListening = m_AICommands != null && m_AICommands.IsListening;
            if (isListening)
            {
                var alpha = Mathf.Lerp(0.45f, 1f, PulseValue(Time.unscaledTime));
                m_FooterDot.color = M3Theme.WithAlpha(k_RecordingColor, alpha);
            }
            else if (m_IsProcessing)
            {
                var alpha = Mathf.Lerp(0.40f, 1f, PulseValue(Time.unscaledTime));
                m_FooterDot.color = M3Theme.WithAlpha(M3Theme.Primary, alpha);
            }
            else if (m_IsError)
            {
                m_FooterDot.color = M3Theme.Error;
            }
            else
            {
                m_FooterDot.color = m_HasResponse ? k_ConnectedColor : M3Theme.Outline;
            }
        }

        void UpdateSearchFocusVisual()
        {
            if (m_SearchBorder != null)
                m_SearchBorder.color = m_AcceptKeyboardInput ? k_SearchFocusBorderColor : k_SearchBorderColor;
        }

        void UpdateControlStates(bool force)
        {
            var isListening = m_AICommands != null && m_AICommands.IsListening;
            var voiceText = isListening ? "Stop" : (m_MicMuted ? "Muted" : "Voice Command");
            var voiceIcon = isListening ? "stop" : "auto_awesome";
            var canCancel = isListening || m_IsProcessing || m_VoiceStage == VoicePipelineStage.Processing;
            var kbSelected = m_Keyboard != null && m_Keyboard.IsVisible;

            if (m_VoiceButton != null &&
                (force || !m_ControlsInitialized ||
                 m_LastVoiceSelected != isListening ||
                 m_LastVoiceMuted != m_MicMuted ||
                 m_LastVoiceText != voiceText ||
                 m_LastVoiceIcon != voiceIcon))
            {
                m_VoiceButton.Selected = isListening;
                m_VoiceButton.Text = voiceText;
                m_VoiceButton.Icon = voiceIcon;
                m_LastVoiceSelected = isListening;
                m_LastVoiceMuted = m_MicMuted;
                m_LastVoiceText = voiceText;
                m_LastVoiceIcon = voiceIcon;
            }

            if (m_CancelButton != null && (force || !m_ControlsInitialized || m_LastCanCancel != canCancel))
            {
                m_CancelButton.Interactable = canCancel;
                m_LastCanCancel = canCancel;
            }

            if (m_KeyboardButton != null && m_Keyboard != null &&
                (force || !m_ControlsInitialized || m_LastKeyboardSelected != kbSelected))
            {
                m_KeyboardButton.Selected = kbSelected;
                m_LastKeyboardSelected = kbSelected;
            }

            UpdateBrowserButtonState(force || !m_ControlsInitialized);
            m_ControlsInitialized = true;
        }

        void UpdateBrowserButtonState(bool force)
        {
            var browserOpen = m_IsBrowserVisible != null && m_IsBrowserVisible();
            if (!force && browserOpen == m_LastBrowserOpen)
                return;
            m_LastBrowserOpen = browserOpen;
            if (m_AddButtonFill != null)
                m_AddButtonFill.color = browserOpen ? M3Theme.Primary : k_BadgeFillColor;
            if (m_AddButtonLabel != null)
            {
                m_AddButtonLabel.text = browserOpen ? "Web On" : "+ Web";
                m_AddButtonLabel.color = browserOpen ? M3Theme.OnPrimary : M3Theme.OnPrimaryContainer;
            }
        }

        void PositionRelativeToHead(float yawOffsetDegrees, bool smooth = false)
        {
            if (m_Head == null)
                ResolveReferences();
            if (m_Head == null || m_Surface == null)
                return;

            var flatForward = Vector3.ProjectOnPlane(m_Head.forward, Vector3.up);
            if (flatForward.sqrMagnitude < 1e-4f)
                flatForward = Vector3.forward;
            flatForward.Normalize();
            var yawRotation = Quaternion.LookRotation(flatForward, Vector3.up) * Quaternion.Euler(0f, yawOffsetDegrees, 0f);
            var offset = SpatialStability.ClampHeadOffset(new Vector3(m_HeadOffset.x, m_HeadOffset.y, m_Distance));
            var position = m_Head.position + yawRotation * offset;
            if (smooth && m_Window != null)
                m_Window.SmoothTo(position, yawRotation);
            else
                m_Surface.SetPositionAndRotation(position, yawRotation);
        }

        public static (string label, bool connected) FormatNetworkStatus(NetworkReachability reachability) => reachability switch
        {
            NetworkReachability.ReachableViaLocalAreaNetwork => ("Wi-Fi", true),
            NetworkReachability.ReachableViaCarrierDataNetwork => ("Cellular", true),
            _ => ("Offline", false),
        };

        public static float PulseValue(float unscaledTime) =>
            0.5f + 0.5f * Mathf.Sin(unscaledTime * k_PulseSpeed);
    }

    public enum HudBackgroundStyle
    {
        Glass = 0,
        Dark = 1,
        Gradient = 2,
        Aurora = 3,
        Waves = 4,
        Nebula = 5,
    }

    /// <summary>
    /// Main-screen background choices. Glass uses the transparent glass body, Dark is opaque, and
    /// Gradient/Aurora/Waves/Nebula are generated in code as rounded sprites (no internet images).
    /// The choice is saved in PlayerPrefs. Pure evaluation and luminance, so EditMode tests can check
    /// that generated backgrounds stay dark enough for the light HUD text.
    /// </summary>
    public static class HudBackgrounds
    {
        public const string PrefsKey = "CardboardXR.Hud.Background";
        public const int Count = 6;
        public const HudBackgroundStyle Default = HudBackgroundStyle.Glass;
        public static readonly string[] Labels = { "زجاج", "داكنة", "تدرج", "شفق", "أمواج", "سديم" };
        public static readonly string[] Names = { "Glass", "Dark", "Gradient", "Aurora", "Waves", "Nebula" };

        static Sprite[] s_Sprites;

        /// <summary>Raised after the saved background changes (the HUD and settings buttons follow it).</summary>
        public static event Action Changed;

        public static HudBackgroundStyle Current =>
            (HudBackgroundStyle)Mathf.Clamp(PlayerPrefs.GetInt(PrefsKey, (int)Default), 0, Count - 1);

        public static void Set(HudBackgroundStyle style)
        {
            var index = Mathf.Clamp((int)style, 0, Count - 1);
            var changed = PlayerPrefs.GetInt(PrefsKey, (int)Default) != index;
            PlayerPrefs.SetInt(PrefsKey, index);
            PlayerPrefs.Save();
            if (changed)
                Changed?.Invoke();
        }

        public static string Label(int index) => Labels[Mathf.Clamp(index, 0, Count - 1)];

        public static bool IsGenerated(HudBackgroundStyle style) =>
            (int)style >= (int)HudBackgroundStyle.Gradient;

        public static bool IsDark(HudBackgroundStyle style) =>
            style == HudBackgroundStyle.Dark || IsGenerated(style);

        /// <summary>Color of a generated background at normalized u (left to right) and v (bottom to top). Pure.</summary>
        public static Color EvaluateRgb(HudBackgroundStyle style, float u, float v)
        {
            u = Mathf.Clamp01(u);
            v = Mathf.Clamp01(v);
            Color c;
            switch (style)
            {
                case HudBackgroundStyle.Gradient:
                {
                    var a = new Color(0.04f, 0.03f, 0.13f);
                    var b = new Color(0.15f, 0.07f, 0.30f);
                    var d = new Color(0.03f, 0.16f, 0.22f);
                    var t = Mathf.Clamp01(u * 0.65f + v * 0.35f);
                    c = t < 0.5f ? Color.Lerp(a, b, t * 2f) : Color.Lerp(b, d, (t - 0.5f) * 2f);
                    break;
                }
                case HudBackgroundStyle.Aurora:
                {
                    c = new Color(0.02f, 0.03f, 0.07f);
                    var bend = Mathf.Sin(u * 6.5f + Mathf.Sin(v * 5f) * 1.4f) * 0.5f + 0.5f;
                    var band = Mathf.Exp(-Mathf.Pow((v - (0.32f + 0.25f * bend + 0.12f * u)) / 0.20f, 2f));
                    var band2 = Mathf.Exp(-Mathf.Pow((v - (0.68f - 0.18f * bend + 0.08f * u)) / 0.16f, 2f));
                    c += new Color(0.05f, 0.32f, 0.26f) * (band * 0.75f);
                    c += new Color(0.20f, 0.10f, 0.38f) * (band2 * 0.65f);
                    break;
                }
                case HudBackgroundStyle.Waves:
                {
                    c = new Color(0.02f, 0.04f, 0.09f);
                    for (var i = 0; i < 3; i++)
                    {
                        var phase = v * (5.5f + i * 1.8f) - u * (3.0f + i * 2.2f) + i * 1.7f;
                        var line = Mathf.Pow(Mathf.Clamp01(0.5f + 0.5f * Mathf.Sin(phase * 2.1f)), 6f);
                        var tint = i == 0 ? new Color(0.05f, 0.28f, 0.36f)
                            : i == 1 ? new Color(0.12f, 0.16f, 0.42f) : new Color(0.22f, 0.12f, 0.34f);
                        c += tint * (line * 0.7f);
                    }
                    break;
                }
                case HudBackgroundStyle.Nebula:
                {
                    c = new Color(0.03f, 0.02f, 0.07f);
                    AddBlob(ref c, u, v, 0.28f, 0.56f, 0.20f, 0.34f, new Color(0.25f, 0.10f, 0.36f));
                    AddBlob(ref c, u, v, 0.66f, 0.42f, 0.24f, 0.40f, new Color(0.08f, 0.15f, 0.34f));
                    AddBlob(ref c, u, v, 0.48f, 0.72f, 0.13f, 0.22f, new Color(0.22f, 0.08f, 0.22f));
                    break;
                }
                default:
                    c = M3Theme.PanelFill;
                    break;
            }
            if (IsGenerated(style))
            {
                // Deepen generated colors so the light HUD text keeps strong contrast.
                var deep = new Color(0.015f, 0.015f, 0.035f);
                c = Color.Lerp(deep, c, 0.72f);
            }
            c.r = Mathf.Clamp01(c.r);
            c.g = Mathf.Clamp01(c.g);
            c.b = Mathf.Clamp01(c.b);
            c.a = 1f;
            return c;
        }

        static void AddBlob(ref Color c, float u, float v, float cx, float cy, float rx, float ry, Color tint)
        {
            var dx = (u - cx) / rx;
            var dy = (v - cy) / ry;
            var g = Mathf.Exp(-(dx * dx + dy * dy));
            c += tint * g;
        }

        public static float Luminance(Color c)
        {
            static float Channel(float v) =>
                v <= 0.03928f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
            return 0.2126f * Channel(c.r) + 0.7152f * Channel(c.g) + 0.0722f * Channel(c.b);
        }

        /// <summary>The generated rounded sprite for Gradient/Aurora/Waves/Nebula, cached. Null for Glass/Dark.</summary>
        public static Sprite SpriteFor(HudBackgroundStyle style)
        {
            var index = Mathf.Clamp((int)style, 0, Count - 1);
            if (!IsGenerated((HudBackgroundStyle)index))
                return null;
            if (s_Sprites == null)
                s_Sprites = new Sprite[Count];
            if (s_Sprites[index] != null)
                return s_Sprites[index];
            const int width = 512;
            const int height = 176;
            const float corner = 22f;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "HUD Background " + Names[index],
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color32[width * height];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var rgb = EvaluateRgb((HudBackgroundStyle)index, (x + 0.5f) / width, (y + 0.5f) / height);
                    var alpha = RoundedAlpha(x + 0.5f, y + 0.5f, width, height, corner);
                    pixels[y * width + x] = new Color32(
                        (byte)Mathf.RoundToInt(rgb.r * 255f),
                        (byte)Mathf.RoundToInt(rgb.g * 255f),
                        (byte)Mathf.RoundToInt(rgb.b * 255f),
                        (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            var sprite = Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect);
            sprite.name = texture.name;
            sprite.hideFlags = texture.hideFlags = HideFlags.DontSave;
            s_Sprites[index] = sprite;
            return sprite;
        }

        static float RoundedAlpha(float px, float py, int width, int height, float radius)
        {
            var cx = Mathf.Abs(px - width * 0.5f) - (width * 0.5f - radius);
            var cy = Mathf.Abs(py - height * 0.5f) - (height * 0.5f - radius);
            var outside = Mathf.Sqrt(Mathf.Max(cx, 0f) * Mathf.Max(cx, 0f) + Mathf.Max(cy, 0f) * Mathf.Max(cy, 0f));
            var distance = outside + Mathf.Min(Mathf.Max(cx, cy), 0f) - radius;
            return Mathf.Clamp01(0.5f - distance);
        }
    }
}
