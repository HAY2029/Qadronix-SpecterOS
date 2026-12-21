using System;
using System.Globalization;
using System.Threading.Tasks;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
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

        static readonly Vector2 k_CanvasSize = new(760f, 296f);
        static readonly Color k_WindowBorderColor = new(0.82f, 0.74f, 1f, 0.22f);
        static readonly Color k_WindowBodyColor = new(0.07f, 0.07f, 0.10f, 0.88f);
        static readonly Color k_BadgeFillColor = new(0.31f, 0.22f, 0.55f, 0.74f);
        static readonly Color k_SearchBorderColor = new(1f, 1f, 1f, 0.18f);
        static readonly Color k_SearchFillColor = new(0.14f, 0.14f, 0.18f, 0.96f);
        static readonly Color k_DividerColor = new(1f, 1f, 1f, 0.10f);
        static readonly Color k_FooterFillColor = new(0.04f, 0.04f, 0.06f, 0.58f);
        static readonly Color k_RecordingColor = new(1f, 0.33f, 0.29f, 1f);
        static readonly Color k_RecordingPillColor = new(1f, 0.33f, 0.29f, 0.20f);
        static readonly Color k_ConnectedColor = new(0.43f, 0.84f, 0.55f, 1f);

        [SerializeField] Transform m_Head;
        [SerializeField] AirKeyboard m_Keyboard;
        [SerializeField] AICommandController m_AICommands;
        [SerializeField] WindowManipulator m_Window;
        [SerializeField] Vector2 m_HeadOffset = new(0f, 0.23f);
        [SerializeField, Min(0.35f)] float m_Distance = 0.85f;
        [SerializeField] string m_DefaultPipelineStage = k_DefaultPipelineStage;
        [SerializeField] string m_ProcessingText = k_DefaultProcessingText;

        RectTransform m_Surface;
        TMP_Text m_ClockText;
        TMP_Text m_NetworkText;
        Image m_NetworkDot;
        GameObject m_RecordingIndicator;
        Image m_RecordingDot;
        TMP_Text m_RecordingLabel;
        TMP_Text m_PipelineBadgeText;
        TMP_InputField m_SearchInput;
        M3Button m_VoiceButton;
        M3Button m_KeyboardButton;
        Image m_FooterDot;
        TMP_Text m_FooterStatusText;

        string m_PipelineStage = k_DefaultPipelineStage;
        float m_NextClockRefresh;
        float m_NextNetworkRefresh;
        bool m_IsProcessing;
        bool m_HasResponse;
        bool m_IsVisible = true;
        bool m_AcceptKeyboardInput = true;
        bool m_SkipNextKeyChar;
        bool m_Subscribed;
        bool m_SuppressCaretSync;
        bool m_CancelPending;
        int m_CaretIndex;
        int m_CommandSequence;
        VoicePipelineStage m_VoiceStage = VoicePipelineStage.Idle;

        public RectTransform Surface => m_Surface;
        public TMP_InputField SearchInput => m_SearchInput;
        public string PipelineStage => m_PipelineStage;
        public bool IsProcessing => m_IsProcessing;
        public bool IsVisible => m_IsVisible;
        public bool AcceptsKeyboardInput => m_AcceptKeyboardInput;
        public VoicePipelineStage CurrentVoiceStage => m_VoiceStage;

        /// <summary>Raised when the user presses the compact (+) button in the top status bar.</summary>
        public event Action AddWindowRequested;

        /// <summary>Explicitly wires existing input and AI components without replacing their logic.</summary>
        public void Bind(AirKeyboard keyboard, AICommandController aiCommands)
        {
            Unsubscribe();
            m_Keyboard = keyboard;
            m_AICommands = aiCommands;
            if (isActiveAndEnabled)
                Subscribe();
        }

        /// <summary>Updates the top pipeline badge text programmatically.</summary>
        public void SetPipelineStage(string stage)
        {
            var value = string.IsNullOrWhiteSpace(stage) ? k_DefaultPipelineStage : stage.Trim();
            m_PipelineStage = value;
            if (m_PipelineBadgeText != null)
                m_PipelineBadgeText.text = value;
            Debug.Log($"[HUD] Pipeline stage: {value}");
        }

        /// <summary>Shows or hides the entire HUD window surface.</summary>
        public void SetVisible(bool visible)
        {
            m_IsVisible = visible;
            if (m_Surface != null)
                m_Surface.gameObject.SetActive(visible);
        }

        public void ToggleVisible() => SetVisible(!m_IsVisible);

        /// <summary>Enables or pauses AirKeyboard typing into this window (e.g., while another window owns focus).</summary>
        public void SetAcceptKeyboardInput(bool accept)
        {
            m_AcceptKeyboardInput = accept;
        }

        /// <summary>Cancels any in-flight command response or recording state without hanging the HUD.</summary>
        public void CancelActiveCommand()
        {
            m_CommandSequence++;
            var wasListening = m_AICommands != null && m_AICommands.IsListening;
            m_CancelPending = wasListening;
            if (wasListening)
                _ = m_AICommands.StopAndTranscribe();
            m_VoiceStage = VoicePipelineStage.Cancelled;
            SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
            SetStatusText("Cancelled", isProcessing: false, isResponse: false);
            UpdateRecordingIndicator();
            UpdateControlStates();
        }

        /// <summary>Updates the bottom status bar text explicitly.</summary>
        public void SetStatusText(string text, bool isProcessing = false, bool isResponse = false)
        {
            m_IsProcessing = isProcessing;
            m_HasResponse = isResponse;
            if (m_FooterStatusText != null)
                m_FooterStatusText.text = string.IsNullOrEmpty(text) ? k_DefaultReadyText : text;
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
            PositionSurface();
            RefreshClock();
            RefreshNetworkStatus();
            UpdateRecordingIndicator();
            UpdateControlStates();
        }

        void OnEnable()
        {
            ResolveReferences();
            Subscribe();
            RefreshClock();
            RefreshNetworkStatus();
            UpdateRecordingIndicator();
            UpdateControlStates();
        }

        void OnDisable()
        {
            Unsubscribe();
        }

        void Update()
        {
            if (Time.unscaledTime >= m_NextClockRefresh)
            {
                m_NextClockRefresh = Time.unscaledTime + k_ClockRefreshSeconds;
                RefreshClock();
            }
            if (Time.unscaledTime >= m_NextNetworkRefresh)
            {
                m_NextNetworkRefresh = Time.unscaledTime + k_NetworkRefreshSeconds;
                RefreshNetworkStatus();
            }
            UpdateRecordingIndicator();
            UpdateFooterDot();
            UpdateControlStates();
        }

        void ResolveReferences()
        {
            if (m_Head == null && FindAnyObjectByType<HeadPoseFusion>() is { } head)
                m_Head = head.transform;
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

            BuildStatusBar();
            BuildWindowBody();
        }

        void BuildStatusBar()
        {
            var bar = M3.Group("Top Status Bar", m_Surface, new Vector2(0f, 128f), new Vector2(728f, 32f));

            m_ClockText = M3.Text("Clock", bar, "--:--", M3Theme.Type.TitleMedium,
                new Vector2(-304f, 0f), new Vector2(96f, 28f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            m_ClockText.textWrappingMode = TextWrappingModes.NoWrap;

            var recPill = M3.Surface("Recording Indicator", bar, new Vector2(-96f, 0f), new Vector2(96f, 26f),
                k_RecordingPillColor, M3Theme.k_ShapeFull);
            m_RecordingIndicator = recPill.gameObject;
            m_RecordingDot = M3.Surface("Rec Dot", recPill.rectTransform, new Vector2(-24f, 0f),
                new Vector2(10f, 10f), k_RecordingColor, M3Theme.k_ShapeFull);
            m_RecordingLabel = M3.Text("Rec Label", recPill.rectTransform, "REC", M3Theme.Type.LabelLarge,
                new Vector2(10f, 0f), new Vector2(48f, 24f), k_RecordingColor, TextAlignmentOptions.Center);
            m_RecordingLabel.textWrappingMode = TextWrappingModes.NoWrap;
            m_RecordingIndicator.SetActive(false);

            var network = M3.Group("Network Status", bar, new Vector2(198f, 0f), new Vector2(128f, 28f));
            m_NetworkText = M3.Text("Network Label", network, "Offline", M3Theme.Type.BodyMedium,
                new Vector2(10f, 0f), new Vector2(96f, 26f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Right);
            m_NetworkText.textWrappingMode = TextWrappingModes.NoWrap;
            m_NetworkDot = M3.Surface("Network Dot", network, new Vector2(-46f, 0f),
                new Vector2(9f, 9f), M3Theme.Error, M3Theme.k_ShapeFull);

            var addPill = M3.Surface("Add Window Button", bar, new Vector2(326f, 0f), new Vector2(40f, 28f),
                k_BadgeFillColor, M3Theme.k_ShapeFull, raycastTarget: true);
            var addBtn = addPill.gameObject.AddComponent<Button>();
            addBtn.transition = Selectable.Transition.None;
            addBtn.targetGraphic = addPill;
            addBtn.onClick.AddListener(() => AddWindowRequested?.Invoke());
            var plusLabel = M3.Text("Plus Label", addPill.rectTransform, "+", M3Theme.Type.TitleMedium,
                Vector2.zero, new Vector2(36f, 26f), M3Theme.OnPrimaryContainer, TextAlignmentOptions.Center);
            plusLabel.textWrappingMode = TextWrappingModes.NoWrap;
        }

        void BuildWindowBody()
        {
            var bodyOutline = M3.Surface("Window Border", m_Surface, new Vector2(0f, -20f),
                new Vector2(760f, 256f), k_WindowBorderColor, M3Theme.k_ShapePanel);
            var body = M3.Surface("Window Body", bodyOutline.rectTransform, Vector2.zero,
                new Vector2(756f, 252f), k_WindowBodyColor, M3Theme.k_ShapePanel - 1f).rectTransform;

            // Header row: subtle brand title and updatable processing pipeline badge.
            var brand = M3.Text("Brand", body, "SpecterOS", M3Theme.Type.LabelLarge,
                new Vector2(-286f, 106f), new Vector2(120f, 26f),
                M3Theme.WithAlpha(M3Theme.OnSurfaceVariant, 0.78f), TextAlignmentOptions.Left);
            brand.textWrappingMode = TextWrappingModes.NoWrap;

            var badge = M3.Surface("Pipeline Badge", body, new Vector2(0f, 106f),
                new Vector2(316f, 30f), k_BadgeFillColor, M3Theme.k_ShapeFull).rectTransform;
            M3.Icon("Badge Icon", badge, "auto_awesome", 16f, new Vector2(-134f, 0f), M3Theme.OnPrimaryContainer);
            m_PipelineBadgeText = M3.Text("Pipeline Text", badge, m_PipelineStage, M3Theme.Type.LabelLarge,
                new Vector2(12f, 0f), new Vector2(260f, 26f), M3Theme.OnPrimaryContainer, TextAlignmentOptions.Center);
            m_PipelineBadgeText.textWrappingMode = TextWrappingModes.NoWrap;

            BuildSearchBar(body);
            BuildQuickControls(body);

            M3.Surface("Divider", body, new Vector2(0f, -52f), new Vector2(700f, 1.5f), k_DividerColor, 0f);
            BuildFooterStatusBar(body);
        }

        void BuildSearchBar(RectTransform body)
        {
            var outer = M3.Surface("Search Bar Border", body, new Vector2(0f, 52f),
                new Vector2(700f, 58f), k_SearchBorderColor, M3Theme.k_ShapeFull).rectTransform;
            var pill = M3.Surface("Search Bar Pill", outer, Vector2.zero,
                new Vector2(696f, 54f), k_SearchFillColor, M3Theme.k_ShapeFull).rectTransform;

            M3.Icon("Search Icon", pill, "auto_awesome", 22f, new Vector2(-316f, 0f), M3Theme.Primary);
            m_SearchInput = CreateInputField(pill, new Vector2(-46f, 0f), new Vector2(496f, 44f));

            M3.IconButton("Clear Search", pill, "close", M3Button.Variant.Text,
                new Vector2(238f, 0f), ClearSearchInput, 40f);
            M3.IconButton("Send Command", pill, "chevron_right", M3Button.Variant.Filled,
                new Vector2(300f, 0f), SubmitCurrentCommand, 44f);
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
                M3Theme.WithAlpha(M3Theme.OnSurfaceVariant, 0.65f), FontStyles.Italic);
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
            input.onValueChanged.AddListener(HandleInputValueChanged);
            input.onSubmit.AddListener(_ => SubmitCurrentCommand());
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
                new Vector2(-246f, -14f), ToggleVoiceListening, width: 160f);
            M3.Button("Cancel Command", body, "Cancel", M3Button.Variant.Outlined,
                new Vector2(-82f, -14f), CancelActiveCommand, "stop", width: 136f);
            m_KeyboardButton = M3.Button("Keyboard Toggle", body, "Keyboard", M3Button.Variant.Tonal,
                new Vector2(82f, -14f), ToggleKeyboardVisibility, width: 144f);
            M3.Button("Recenter Window", body, "Recenter", M3Button.Variant.Outlined,
                new Vector2(246f, -14f), RecenterWindow, "my_location", width: 156f);
        }

        void BuildFooterStatusBar(RectTransform body)
        {
            var footer = M3.Surface("Footer Status Bar", body, new Vector2(0f, -88f),
                new Vector2(700f, 52f), k_FooterFillColor, 18f).rectTransform;
            m_FooterDot = M3.Surface("Status Dot", footer, new Vector2(-326f, 0f),
                new Vector2(10f, 10f), M3Theme.Outline, M3Theme.k_ShapeFull);
            m_FooterStatusText = M3.Text("Status Text", footer, k_DefaultReadyText, M3Theme.Type.BodyLarge,
                new Vector2(14f, 0f), new Vector2(640f, 44f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            m_FooterStatusText.maxVisibleLines = 2;
        }

        void ToggleVoiceListening()
        {
            if (m_AICommands == null)
            {
                SetStatusText("AI controller unavailable");
                return;
            }
            m_CancelPending = false;
            m_AICommands.ToggleListening();
            UpdateRecordingIndicator();
            UpdateControlStates();
        }

        void ToggleKeyboardVisibility()
        {
            if (m_Keyboard == null)
                m_Keyboard = FindAnyObjectByType<AirKeyboard>();
            if (m_Keyboard == null)
                return;
            m_Keyboard.SetVisible(!m_Keyboard.IsVisible);
            UpdateControlStates();
        }

        public void RecenterWindow()
        {
            if (m_Window != null)
                m_Window.RecenterInFrontOfUser();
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
            }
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
                SetStatusText("AI controller unavailable");
                return;
            }

            var sequence = ++m_CommandSequence;
            m_CancelPending = false;
            var processingLabel = string.IsNullOrEmpty(m_ProcessingText) ? k_DefaultProcessingText : m_ProcessingText;
            m_VoiceStage = VoicePipelineStage.Processing;
            SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
            SetStatusText(processingLabel, isProcessing: true, isResponse: false);

            try
            {
                var response = await m_AICommands.ProcessCommand(command);
                if (this == null || sequence != m_CommandSequence)
                    return;
                m_VoiceStage = SpatialPipelineState.ResolveVoiceStage(response, false, false);
                SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
                SetStatusText(string.IsNullOrWhiteSpace(response) ? "Done" : response,
                    isProcessing: false, isResponse: true);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[HUD] Failed to process command: {e.Message}");
                if (this == null || sequence != m_CommandSequence)
                    return;
                m_VoiceStage = VoicePipelineStage.Error;
                SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
                SetStatusText("Command failed; check the AI log for details",
                    isProcessing: false, isResponse: false);
            }
        }

        void HandleAIStatusChanged(string status)
        {
            if (m_CancelPending)
            {
                if (status != "Listening...")
                {
                    if (status != "Thinking...")
                        m_CancelPending = false;
                    UpdateRecordingIndicator();
                    UpdateControlStates();
                    return;
                }
                m_CancelPending = false;
            }
            var processingLabel = string.IsNullOrEmpty(m_ProcessingText) ? k_DefaultProcessingText : m_ProcessingText;
            var (text, isProcessing, isResponse) = ClassifyAIStatus(status, processingLabel);
            m_VoiceStage = SpatialPipelineState.ResolveVoiceStage(status, m_AICommands != null && m_AICommands.IsListening, false);
            SetPipelineStage(SpatialPipelineState.FormatVoiceStageLabel(m_VoiceStage));
            SetStatusText(text, isProcessing: isProcessing, isResponse: isResponse);
            UpdateRecordingIndicator();
            UpdateControlStates();
        }

        public static (string text, bool isProcessing, bool isResponse) ClassifyAIStatus(
            string status, string processingText = k_DefaultProcessingText)
        {
            if (status == "Thinking...")
                return (string.IsNullOrEmpty(processingText) ? k_DefaultProcessingText : processingText, true, false);
            if (status == "Listening...")
                return ("Listening...", false, false);
            if (IsErrorOrIdleStatus(status))
                return (status, false, false);
            return (status, false, true);
        }

        static bool IsErrorOrIdleStatus(string status)
        {
            if (string.IsNullOrWhiteSpace(status))
                return true;
            return status is "Ready" or "Not listening" or "No speech recorded" or "No speech recognized"
                or "Groq key missing" or "Transcription failed" or "Voice command failed"
                or "Microphone permission" or "Microphone permission denied"
                or "No microphone" or "Microphone unavailable";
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

        void UpdateRecordingIndicator()
        {
            var isListening = m_AICommands != null && m_AICommands.IsListening;
            if (m_RecordingIndicator != null && m_RecordingIndicator.activeSelf != isListening)
                m_RecordingIndicator.SetActive(isListening);
            if (!isListening)
                return;

            var pulse = PulseValue(Time.unscaledTime);
            var alpha = Mathf.Lerp(0.35f, 1f, pulse);
            if (m_RecordingDot != null)
            {
                m_RecordingDot.color = M3Theme.WithAlpha(k_RecordingColor, alpha);
                m_RecordingDot.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.88f, 1.16f, pulse);
            }
            if (m_RecordingLabel != null)
                m_RecordingLabel.color = M3Theme.WithAlpha(k_RecordingColor, Mathf.Lerp(0.65f, 1f, pulse));
        }

        void UpdateFooterDot()
        {
            if (m_FooterDot == null)
                return;
            var isListening = m_AICommands != null && m_AICommands.IsListening;
            if (isListening)
            {
                var alpha = Mathf.Lerp(0.4f, 1f, PulseValue(Time.unscaledTime));
                m_FooterDot.color = M3Theme.WithAlpha(k_RecordingColor, alpha);
            }
            else if (m_IsProcessing)
            {
                var alpha = Mathf.Lerp(0.35f, 1f, PulseValue(Time.unscaledTime));
                m_FooterDot.color = M3Theme.WithAlpha(M3Theme.Primary, alpha);
            }
            else
            {
                m_FooterDot.color = m_HasResponse ? k_ConnectedColor : M3Theme.Outline;
            }
        }

        void UpdateControlStates()
        {
            var isListening = m_AICommands != null && m_AICommands.IsListening;
            if (m_VoiceButton != null)
            {
                m_VoiceButton.Selected = isListening;
                m_VoiceButton.Text = isListening ? "Stop" : "Voice Command";
            }
            if (m_KeyboardButton != null && m_Keyboard != null)
                m_KeyboardButton.Selected = m_Keyboard.IsVisible;
        }

        void PositionSurface()
        {
            if (m_Head == null || m_Surface == null)
                return;
            var position = m_Head.TransformPoint(new Vector3(m_HeadOffset.x, m_HeadOffset.y, m_Distance));
            m_Surface.SetPositionAndRotation(position, m_Head.rotation);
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
}
