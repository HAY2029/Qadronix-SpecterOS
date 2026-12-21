using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Floating dark spatial browser window with navigation history, URL input fed by AirKeyboard,
    /// visual text selection/highlighting, pinch/grab via WindowManipulator, and optional ARCore
    /// Spatial Anchor pinning with safe HUD fallback.
    /// </summary>
    public class SpatialBrowserWindow : MonoBehaviour
    {
        const string k_SearchingPrefix = "جاري البحث عن: ";
        const string k_LoadingPrefix = "جاري التحميل: ";
        const int k_RequestTimeoutSeconds = 12;
        const int k_MaxSnippetChars = 140;

        static readonly Vector2 k_CanvasSize = new(840f, 520f);
        static readonly Color k_DarkBorder = new(0.82f, 0.74f, 1f, 0.24f);
        static readonly Color k_DarkBody = new(0.06f, 0.07f, 0.10f, 0.90f);
        static readonly Color k_DarkCard = new(0.11f, 0.12f, 0.16f, 0.92f);
        static readonly Color k_DarkFooter = new(0.04f, 0.05f, 0.07f, 0.72f);

        static readonly Color k_NightBorder = new(0.45f, 0.80f, 1f, 0.28f);
        static readonly Color k_NightBody = new(0.01f, 0.01f, 0.02f, 0.96f);
        static readonly Color k_NightCard = new(0.05f, 0.06f, 0.09f, 0.96f);
        static readonly Color k_NightFooter = new(0.01f, 0.01f, 0.02f, 0.94f);

        static readonly Color k_SelectedCardTint = new(0.28f, 0.22f, 0.48f, 0.92f);
        static readonly Color k_AccentBar = new(0.82f, 0.74f, 1f, 1f);
        static readonly Color k_AnchorActive = new(0.43f, 0.84f, 0.55f, 1f);
        static readonly Color k_DividerColor = new(1f, 1f, 1f, 0.12f);

        [SerializeField] Transform m_Head;
        [SerializeField] AirKeyboard m_Keyboard;
        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] ARAnchorManager m_AnchorManager;
        [SerializeField] Vector2 m_HeadOffset = new(-0.08f, 0.02f);
        [SerializeField, Min(0.4f)] float m_Distance = 1.05f;
        [SerializeField] bool m_StartVisible;
        [SerializeField] bool m_NightMode = true;

        readonly NavigationHistory m_History = new(SpatialPipelineState.DefaultHomeUrl);
        readonly List<CardView> m_Cards = new();

        RectTransform m_Surface;
        WindowManipulator m_Window;
        SpatialAnchorWindow m_Anchor;
        Image m_BodyBorder;
        Image m_BodyFill;
        Image m_FooterFill;
        TMP_InputField m_UrlInput;
        M3Button m_BackButton;
        M3Button m_ForwardButton;
        M3Button m_PinButton;
        M3Button m_ThemeButton;
        TMP_Text m_PageTitle;
        TMP_Text m_PageSubtitle;
        Image m_StatusDot;
        TMP_Text m_StatusText;
        TMP_Text m_AnchorBadgeText;
        Image m_AnchorBadgeFill;

        bool m_IsVisible;
        bool m_IsInputFocused;
        bool m_IsLoading;
        bool m_SkipNextKeyChar;
        bool m_Subscribed;
        bool m_SuppressCaretSync;
        int m_CaretIndex;
        int m_SelectedSnippetIndex = -1;
        int m_RequestSequence;

        public RectTransform Surface => m_Surface;
        public TMP_InputField UrlInput => m_UrlInput;
        public WindowManipulator Window => m_Window;
        public SpatialAnchorWindow Anchor => m_Anchor;
        public bool IsVisible => m_IsVisible;
        public bool IsNightMode => m_NightMode;
        public bool IsInputFocused => m_IsInputFocused;
        public bool IsLoading => m_IsLoading;
        public string CurrentUrl => m_History.Current;
        public int SelectedSnippetIndex => m_SelectedSnippetIndex;

        public event Action<bool> InputFocusChanged;

        /// <summary>Explicitly wires shared scene dependencies without modifying their core logic.</summary>
        public void Bind(AirKeyboard keyboard, HeadPoseFusion fusion, ARAnchorManager anchorManager)
        {
            Unsubscribe();
            m_Keyboard = keyboard;
            m_Fusion = fusion;
            m_AnchorManager = anchorManager;
            if (m_Anchor != null && m_Surface != null)
                m_Anchor.Configure(m_Surface, m_Fusion, m_AnchorManager);
            if (isActiveAndEnabled)
                Subscribe();
        }

        public void SetVisible(bool visible)
        {
            m_IsVisible = visible;
            if (m_Surface != null)
            {
                m_Surface.gameObject.SetActive(visible);
                if (visible)
                    PositionIfUnanchored();
            }
            if (!visible)
                SetInputFocus(false);
            Debug.Log($"[Browser] {(visible ? "Shown" : "Hidden")}");
        }

        public void ToggleVisible() => SetVisible(!m_IsVisible);

        public void SetInputFocus(bool focused)
        {
            if (m_IsInputFocused == focused)
                return;
            m_IsInputFocused = focused;
            InputFocusChanged?.Invoke(focused);
        }

        public void SetNightMode(bool nightMode)
        {
            m_NightMode = nightMode;
            ApplyTheme();
        }

        public void ToggleNightMode() => SetNightMode(!m_NightMode);

        public void SelectSnippet(int index)
        {
            m_SelectedSnippetIndex = index >= 0 && index < m_Cards.Count ? index : -1;
            ApplyCardHighlights();
            if (m_SelectedSnippetIndex >= 0)
            {
                var snippet = m_Cards[m_SelectedSnippetIndex].TitleText != null
                    ? m_Cards[m_SelectedSnippetIndex].TitleText.text
                    : "item";
                SetStatus($"تم تحديد: {snippet}", false);
            }
        }

        public void RecenterWindow()
        {
            if (m_Anchor != null && m_Anchor.IsAnchored)
                m_Anchor.Unpin("Floating");
            if (m_Window != null)
                m_Window.RecenterInFrontOfUser();
        }

        public void NavigateHome() => NavigateTo(SpatialPipelineState.DefaultHomeUrl);

        public void GoBack()
        {
            if (!m_History.TryGoBack(out var url))
                return;
            _ = LoadPageAsync(url, false, string.Empty);
            UpdateNavigationButtons();
        }

        public void GoForward()
        {
            if (!m_History.TryGoForward(out var url))
                return;
            _ = LoadPageAsync(url, false, string.Empty);
            UpdateNavigationButtons();
        }

        public void Refresh()
        {
            _ = LoadPageAsync(m_History.Current, false, string.Empty);
        }

        public void SubmitUrlBar()
        {
            if (m_UrlInput == null)
                return;
            NavigateTo(m_UrlInput.text);
        }

        public void NavigateTo(string rawInput)
        {
            var (url, isSearch, query) = SpatialPipelineState.NormalizeUrl(rawInput);
            m_History.Push(url);
            UpdateUrlBar(url);
            UpdateNavigationButtons();
            _ = LoadPageAsync(url, isSearch, query);
        }

        public void ToggleSpatialPin()
        {
            if (m_Anchor == null)
                return;
            _ = m_Anchor.TogglePinAsync();
        }

        public void OpenExternally()
        {
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
            if (!string.IsNullOrWhiteSpace(m_History.Current) &&
                (m_History.Current.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                 m_History.Current.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
            {
                Application.OpenURL(m_History.Current);
                SetStatus("Opened externally", false);
            }
#else
            SetStatus("External browser unavailable on this platform", false);
#endif
        }

        void Awake()
        {
            SessionLog.KeepTag("[Browser]");
            ResolveReferences();
            BuildWindow();
            PositionIfUnanchored();
            ApplyTheme();
            PopulateHomeCards();
            UpdateUrlBar(m_History.Current);
            UpdateNavigationButtons();
            SetStatus("Ready", false);
            SetVisible(m_StartVisible);
        }

        void OnEnable()
        {
            ResolveReferences();
            Subscribe();
        }

        void OnDisable()
        {
            Unsubscribe();
        }

        void ResolveReferences()
        {
            if (m_Head == null && FindAnyObjectByType<HeadPoseFusion>() is { } head)
                m_Head = head.transform;
            if (m_Fusion == null)
                m_Fusion = FindAnyObjectByType<HeadPoseFusion>();
            if (m_AnchorManager == null)
                m_AnchorManager = FindAnyObjectByType<ARAnchorManager>();
            if (m_Keyboard == null)
                m_Keyboard = GetComponent<AirKeyboard>();
            if (m_Keyboard == null)
                m_Keyboard = FindAnyObjectByType<AirKeyboard>();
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
            if (m_Anchor != null)
                m_Anchor.AnchorStateChanged += HandleAnchorStateChanged;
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
            if (m_Anchor != null)
                m_Anchor.AnchorStateChanged -= HandleAnchorStateChanged;
            m_Subscribed = false;
        }

        void BuildWindow()
        {
            m_Surface = M3.Canvas("Spatial Browser Window", transform, k_CanvasSize, m_Distance);
            m_Surface.gameObject.AddComponent<GazeCanvas>();
            m_Window = m_Surface.gameObject.AddComponent<WindowManipulator>();
            m_Anchor = m_Surface.gameObject.AddComponent<SpatialAnchorWindow>();
            m_Anchor.Configure(m_Surface, m_Fusion, m_AnchorManager);

            m_BodyBorder = M3.Surface("Browser Border", m_Surface, Vector2.zero, k_CanvasSize, k_NightBorder, M3Theme.k_ShapePanel);
            m_BodyFill = M3.Surface("Browser Body", m_BodyBorder.rectTransform, Vector2.zero,
                new Vector2(k_CanvasSize.x - 4f, k_CanvasSize.y - 4f), k_NightBody, M3Theme.k_ShapePanel - 1f);
            var body = m_BodyFill.rectTransform;

            BuildToolbar(body);
            M3.Surface("Top Divider", body, new Vector2(0f, 180f), new Vector2(792f, 1.5f), k_DividerColor, 0f);
            BuildContentArea(body);
            M3.Surface("Bottom Divider", body, new Vector2(0f, -170f), new Vector2(792f, 1.5f), k_DividerColor, 0f);
            BuildFooter(body);
        }

        void BuildToolbar(RectTransform body)
        {
            var bar = M3.Group("Browser Toolbar", body, new Vector2(0f, 216f), new Vector2(812f, 52f));

            m_BackButton = M3.IconButton("Back", bar, "chevron_left", M3Button.Variant.Text,
                new Vector2(-384f, 0f), GoBack, 40f);
            m_ForwardButton = M3.IconButton("Forward", bar, "chevron_right", M3Button.Variant.Text,
                new Vector2(-340f, 0f), GoForward, 40f);
            M3.IconButton("Refresh", bar, "refresh", M3Button.Variant.Text,
                new Vector2(-296f, 0f), Refresh, 40f);
            M3.IconButton("Home", bar, "home", M3Button.Variant.Text,
                new Vector2(-252f, 0f), NavigateHome, 40f);

            var urlPill = M3.Surface("URL Bar", bar, new Vector2(-4f, 0f), new Vector2(428f, 44f),
                new Color(0.14f, 0.15f, 0.20f, 0.96f), M3Theme.k_ShapeFull).rectTransform;
            m_UrlInput = CreateUrlInput(urlPill, new Vector2(-20f, 0f), new Vector2(356f, 38f));
            M3.IconButton("Go URL", urlPill, "chevron_right", M3Button.Variant.Filled,
                new Vector2(184f, 0f), SubmitUrlBar, 36f);

            m_PinButton = M3.IconButton("Spatial Pin", bar, "my_location", M3Button.Variant.Tonal,
                new Vector2(242f, 0f), ToggleSpatialPin, 40f);
            m_ThemeButton = M3.IconButton("Night Mode", bar, "visibility", M3Button.Variant.Tonal,
                new Vector2(286f, 0f), ToggleNightMode, 40f);
            M3.IconButton("Recenter Browser", bar, "open_with", M3Button.Variant.Text,
                new Vector2(330f, 0f), RecenterWindow, 40f);
            M3.IconButton("Close Browser", bar, "close", M3Button.Variant.Text,
                new Vector2(384f, 0f), () => SetVisible(false), 40f);
        }

        TMP_InputField CreateUrlInput(RectTransform parent, Vector2 position, Vector2 size)
        {
            var root = new GameObject("URL Input", typeof(RectTransform));
            root.transform.SetParent(parent, false);
            var rootRect = (RectTransform)root.transform;
            rootRect.anchoredPosition = position;
            rootRect.sizeDelta = size;

            var hit = root.AddComponent<Image>();
            hit.color = Color.clear;
            hit.raycastTarget = true;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewportGo.transform.SetParent(rootRect, false);
            var viewport = (RectTransform)viewportGo.transform;
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(8f, 0f);
            viewport.offsetMax = new Vector2(-4f, 0f);

            var assets = M3Assets.Instance;
            var font = assets != null ? assets.Regular : null;
            var placeholder = NewInputText("Placeholder", viewport, font, "Enter URL or search...",
                M3Theme.WithAlpha(M3Theme.OnSurfaceVariant, 0.65f), FontStyles.Italic);
            var text = NewInputText("Text", viewport, font, string.Empty, M3Theme.OnSurface, FontStyles.Normal);

            var input = root.AddComponent<TMP_InputField>();
            input.targetGraphic = hit;
            input.textViewport = viewport;
            input.textComponent = text;
            input.placeholder = placeholder;
            if (font != null)
                input.fontAsset = font;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.richText = false;
            input.shouldHideSoftKeyboard = true;
            input.characterLimit = 300;
            input.transition = Selectable.Transition.None;
            input.onSelect.AddListener(_ => SetInputFocus(true));
            input.onDeselect.AddListener(_ => SetInputFocus(false));
            input.onValueChanged.AddListener(HandleUrlChanged);
            input.onSubmit.AddListener(_ => SubmitUrlBar());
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
            tmp.fontSize = 15f;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Left;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.raycastTarget = false;
            tmp.text = content;
            return tmp;
        }

        void BuildContentArea(RectTransform body)
        {
            var content = M3.Group("Spatial Content", body, new Vector2(0f, 4f), new Vector2(792f, 332f));
            m_PageTitle = M3.Text("Page Title", content, "Specter Spatial Browser", M3Theme.Type.TitleLarge,
                new Vector2(0f, 134f), new Vector2(760f, 32f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            m_PageTitle.textWrappingMode = TextWrappingModes.NoWrap;
            m_PageSubtitle = M3.Text("Page Subtitle", content, SpatialPipelineState.DefaultHomeUrl, M3Theme.Type.BodyMedium,
                new Vector2(0f, 104f), new Vector2(760f, 22f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_PageSubtitle.textWrappingMode = TextWrappingModes.NoWrap;

            float[] rowYs = { 44f, -36f, -116f };
            for (var i = 0; i < rowYs.Length; i++)
            {
                var index = i;
                var card = M3.Surface($"Content Card {i + 1}", content, new Vector2(0f, rowYs[i]),
                    new Vector2(760f, 68f), k_NightCard, 14f, raycastTarget: true);
                var button = card.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.targetGraphic = card;
                button.onClick.AddListener(() => OnCardClicked(index));

                var accent = M3.Surface("Highlight Bar", card.rectTransform, new Vector2(-374f, 0f),
                    new Vector2(5f, 48f), k_AccentBar, 3f);
                accent.gameObject.SetActive(false);

                var title = M3.Text("Title", card.rectTransform, string.Empty, M3Theme.Type.TitleMedium,
                    new Vector2(8f, 14f), new Vector2(716f, 24f), M3Theme.OnSurface, TextAlignmentOptions.Left);
                title.textWrappingMode = TextWrappingModes.NoWrap;
                var snippet = M3.Text("Snippet", card.rectTransform, string.Empty, M3Theme.Type.BodyMedium,
                    new Vector2(8f, -14f), new Vector2(716f, 28f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
                snippet.maxVisibleLines = 1;

                m_Cards.Add(new CardView
                {
                    Background = card,
                    AccentBar = accent,
                    TitleText = title,
                    SnippetText = snippet,
                });
            }
        }

        void BuildFooter(RectTransform body)
        {
            m_FooterFill = M3.Surface("Browser Footer", body, new Vector2(0f, -212f),
                new Vector2(792f, 54f), k_NightFooter, 16f);
            var footer = m_FooterFill.rectTransform;
            m_StatusDot = M3.Surface("Status Dot", footer, new Vector2(-370f, 0f),
                new Vector2(10f, 10f), M3Theme.Outline, M3Theme.k_ShapeFull);
            m_StatusText = M3.Text("Browser Status", footer, "Ready", M3Theme.Type.BodyMedium,
                new Vector2(-56f, 0f), new Vector2(600f, 40f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            m_StatusText.textWrappingMode = TextWrappingModes.NoWrap;

            m_AnchorBadgeFill = M3.Surface("Anchor Badge", footer, new Vector2(312f, 0f),
                new Vector2(142f, 30f), new Color(0.18f, 0.20f, 0.26f, 0.90f), M3Theme.k_ShapeFull);
            m_AnchorBadgeText = M3.Text("Anchor Label", m_AnchorBadgeFill.rectTransform, "Floating", M3Theme.Type.LabelLarge,
                Vector2.zero, new Vector2(130f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);
            m_AnchorBadgeText.textWrappingMode = TextWrappingModes.NoWrap;
        }

        void OnCardClicked(int index)
        {
            SelectSnippet(index);
            if (index >= 0 && index < m_Cards.Count && !string.IsNullOrEmpty(m_Cards[index].TargetUrl))
                NavigateTo(m_Cards[index].TargetUrl);
        }

        void PopulateHomeCards()
        {
            SetCard(0, "Qadronix SpecterOS Docs", "Spatial window guide & ARCore anchoring controls.", "https://github.com/HAY2029/Qadronix-SpecterOS");
            SetCard(1, "Search Web", "Type a query with AirKeyboard and press Enter to browse.", "https://www.google.com");
            SetCard(2, "AR Foundation Spatial Anchors", "Pin this window in 6DoF space or fall back safely to HUD mode.", "https://docs.unity3d.com/Packages/com.unity.xr.arfoundation@6.0/manual/index.html");
            m_SelectedSnippetIndex = -1;
            ApplyCardHighlights();
        }

        async Task LoadPageAsync(string url, bool isSearch, string query)
        {
            var sequence = ++m_RequestSequence;
            m_IsLoading = true;
            m_SelectedSnippetIndex = -1;
            ApplyCardHighlights();

            if (m_PageTitle != null)
                m_PageTitle.text = isSearch ? $"Search: {query}" : SpatialPipelineState.FormatDisplayHost(url);
            if (m_PageSubtitle != null)
                m_PageSubtitle.text = url;

            if (string.Equals(url, SpatialPipelineState.DefaultHomeUrl, StringComparison.OrdinalIgnoreCase))
            {
                PopulateHomeCards();
                m_IsLoading = false;
                SetStatus("Home", false);
                return;
            }

            SetStatus(isSearch ? k_SearchingPrefix + query : k_LoadingPrefix + SpatialPipelineState.FormatDisplayHost(url), true);
            SetCard(0, isSearch ? $"Query: {query}" : SpatialPipelineState.FormatDisplayHost(url), "Connecting over HTTPS...", url);
            SetCard(1, "Tip: Spatial Pin", "Tap the pin button to anchor this window in 6DoF AR space.", string.Empty);
            SetCard(2, "Open Full Browser", "Tap here to hand off this URL to the device browser.", url);

            try
            {
                using var request = UnityWebRequest.Get(url);
                request.timeout = k_RequestTimeoutSeconds;
                await request.SendWebRequest();
                if (this == null || sequence != m_RequestSequence)
                    return;

                m_IsLoading = false;
                if (request.result != UnityWebRequest.Result.Success)
                {
                    SetCard(0, isSearch ? query : SpatialPipelineState.FormatDisplayHost(url),
                        $"Offline or unreachable ({request.responseCode}). You can still open externally.", url);
                    SetStatus($"تعذر التحميل ({request.responseCode})", false);
                    return;
                }

                var html = request.downloadHandler != null ? request.downloadHandler.text : string.Empty;
                var title = ExtractHtmlTitle(html);
                var snippet = ExtractPlainSnippet(html);
                if (m_PageTitle != null && !string.IsNullOrEmpty(title))
                    m_PageTitle.text = title;
                SetCard(0, string.IsNullOrEmpty(title) ? SpatialPipelineState.FormatDisplayHost(url) : title,
                    string.IsNullOrEmpty(snippet) ? "Loaded successfully." : snippet, url);
                SetCard(1, "Highlight Ready", "Tap any card to highlight and inspect its content.", string.Empty);
                SetCard(2, "Open Externally", "Launch this URL in the native system browser.", string.Empty);
                SetStatus("Loaded • " + SpatialPipelineState.FormatDisplayHost(url), false);
            }
            catch (Exception e)
            {
                if (this == null || sequence != m_RequestSequence)
                    return;
                m_IsLoading = false;
                Debug.LogWarning($"[Browser] Load failed: {e.Message}");
                SetCard(0, SpatialPipelineState.FormatDisplayHost(url), "Request failed. Check connectivity.", url);
                SetStatus("Request failed", false);
            }
        }

        void HandleKeyboardCommand(string command)
        {
            if (!m_IsVisible || !m_IsInputFocused || string.IsNullOrEmpty(command))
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
                    InsertChar(' ');
                    break;
                case "KEY BACKSPACE":
                    DeleteBeforeCaret();
                    break;
                case "KEY ENTER":
                    SubmitUrlBar();
                    break;
                case "KEY ESC":
                    SetInputFocus(false);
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
            if (!m_IsVisible || !m_IsInputFocused)
                return;
            if (m_SkipNextKeyChar)
            {
                m_SkipNextKeyChar = false;
                return;
            }
            if (!char.IsControl(character))
                InsertChar(character);
        }

        void HandleUrlChanged(string value)
        {
            if (m_SuppressCaretSync || m_UrlInput == null)
                return;
            var length = value != null ? value.Length : 0;
            m_CaretIndex = Mathf.Clamp(m_UrlInput.caretPosition, 0, length);
        }

        void InsertChar(char c)
        {
            if (m_UrlInput == null)
                return;
            var current = m_UrlInput.text ?? string.Empty;
            if (m_UrlInput.characterLimit > 0 && current.Length >= m_UrlInput.characterLimit)
                return;
            m_CaretIndex = Mathf.Clamp(m_CaretIndex, 0, current.Length);
            m_SuppressCaretSync = true;
            m_UrlInput.text = current.Insert(m_CaretIndex, c.ToString());
            m_SuppressCaretSync = false;
            m_CaretIndex++;
            SyncCaret();
        }

        void DeleteBeforeCaret()
        {
            if (m_UrlInput == null)
                return;
            var current = m_UrlInput.text ?? string.Empty;
            m_CaretIndex = Mathf.Clamp(m_CaretIndex, 0, current.Length);
            if (m_CaretIndex <= 0)
                return;
            m_SuppressCaretSync = true;
            m_UrlInput.text = current.Remove(m_CaretIndex - 1, 1);
            m_SuppressCaretSync = false;
            m_CaretIndex--;
            SyncCaret();
        }

        void MoveCaret(int delta)
        {
            if (m_UrlInput == null)
                return;
            var len = m_UrlInput.text != null ? m_UrlInput.text.Length : 0;
            m_CaretIndex = Mathf.Clamp(m_CaretIndex + delta, 0, len);
            SyncCaret();
        }

        void SyncCaret()
        {
            if (m_UrlInput == null)
                return;
            var len = m_UrlInput.text != null ? m_UrlInput.text.Length : 0;
            m_CaretIndex = Mathf.Clamp(m_CaretIndex, 0, len);
            m_UrlInput.caretPosition = m_CaretIndex;
            m_UrlInput.stringPosition = m_CaretIndex;
            m_UrlInput.ForceLabelUpdate();
        }

        void UpdateUrlBar(string url)
        {
            if (m_UrlInput == null)
                return;
            m_SuppressCaretSync = true;
            m_UrlInput.text = url ?? string.Empty;
            m_SuppressCaretSync = false;
            m_CaretIndex = m_UrlInput.text.Length;
            SyncCaret();
        }

        void UpdateNavigationButtons()
        {
            if (m_BackButton != null)
                m_BackButton.Interactable = m_History.CanGoBack;
            if (m_ForwardButton != null)
                m_ForwardButton.Interactable = m_History.CanGoForward;
        }

        void HandleAnchorStateChanged(bool anchored, string status)
        {
            if (m_PinButton != null)
                m_PinButton.Selected = anchored;
            if (m_AnchorBadgeText != null)
            {
                m_AnchorBadgeText.text = status;
                m_AnchorBadgeText.color = anchored ? k_AnchorActive : M3Theme.OnSurfaceVariant;
            }
            if (m_AnchorBadgeFill != null)
                m_AnchorBadgeFill.color = anchored
                    ? new Color(0.14f, 0.30f, 0.20f, 0.90f)
                    : new Color(0.18f, 0.20f, 0.26f, 0.90f);
        }

        void ApplyTheme()
        {
            if (m_BodyBorder != null)
                m_BodyBorder.color = m_NightMode ? k_NightBorder : k_DarkBorder;
            if (m_BodyFill != null)
                m_BodyFill.color = m_NightMode ? k_NightBody : k_DarkBody;
            if (m_FooterFill != null)
                m_FooterFill.color = m_NightMode ? k_NightFooter : k_DarkFooter;
            if (m_ThemeButton != null)
                m_ThemeButton.Selected = m_NightMode;
            ApplyCardHighlights();
        }

        void ApplyCardHighlights()
        {
            var baseCard = m_NightMode ? k_NightCard : k_DarkCard;
            for (var i = 0; i < m_Cards.Count; i++)
            {
                var selected = i == m_SelectedSnippetIndex;
                if (m_Cards[i].Background != null)
                    m_Cards[i].Background.color = selected ? k_SelectedCardTint : baseCard;
                if (m_Cards[i].AccentBar != null)
                    m_Cards[i].AccentBar.gameObject.SetActive(selected);
            }
        }

        void SetCard(int index, string title, string snippet, string targetUrl)
        {
            if (index < 0 || index >= m_Cards.Count)
                return;
            var card = m_Cards[index];
            card.TargetUrl = targetUrl ?? string.Empty;
            if (card.TitleText != null)
                card.TitleText.text = title ?? string.Empty;
            if (card.SnippetText != null)
                card.SnippetText.text = snippet ?? string.Empty;
        }

        void SetStatus(string text, bool loading)
        {
            m_IsLoading = loading;
            if (m_StatusText != null)
                m_StatusText.text = string.IsNullOrEmpty(text) ? "Ready" : text;
            if (m_StatusDot != null)
                m_StatusDot.color = loading ? M3Theme.Primary : k_AnchorActive;
        }

        void PositionIfUnanchored()
        {
            if (m_Head == null || m_Surface == null || (m_Anchor != null && m_Anchor.IsAnchored))
                return;
            var pos = m_Head.TransformPoint(new Vector3(m_HeadOffset.x, m_HeadOffset.y, m_Distance));
            m_Surface.SetPositionAndRotation(pos, m_Head.rotation);
        }

        static string ExtractHtmlTitle(string html)
        {
            if (string.IsNullOrEmpty(html))
                return string.Empty;
            var match = Regex.Match(html, "<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!match.Success)
                return string.Empty;
            return CollapseWhitespace(WebUtilityDecode(match.Groups[1].Value));
        }

        static string ExtractPlainSnippet(string html)
        {
            if (string.IsNullOrEmpty(html))
                return string.Empty;
            var stripped = Regex.Replace(html, "<(script|style)[^>]*>.*?</\\1>", " ",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);
            stripped = Regex.Replace(stripped, "<[^>]+>", " ");
            stripped = CollapseWhitespace(WebUtilityDecode(stripped));
            if (stripped.Length > k_MaxSnippetChars)
                return stripped.Substring(0, k_MaxSnippetChars) + "...";
            return stripped;
        }

        static string WebUtilityDecode(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;
            return System.Net.WebUtility.HtmlDecode(text);
        }

        static string CollapseWhitespace(string text) =>
            string.IsNullOrWhiteSpace(text) ? string.Empty : Regex.Replace(text, "\\s+", " ").Trim();

        sealed class CardView
        {
            public Image Background;
            public Image AccentBar;
            public TMP_Text TitleText;
            public TMP_Text SnippetText;
            public string TargetUrl;
        }

        /// <summary>Bounded back/forward navigation stack for the spatial browser.</summary>
        public sealed class NavigationHistory
        {
            readonly List<string> m_Entries = new();
            int m_Index;

            public string Current => m_Entries.Count > 0 ? m_Entries[m_Index] : string.Empty;
            public bool CanGoBack => m_Index > 0;
            public bool CanGoForward => m_Index < m_Entries.Count - 1;
            public int Count => m_Entries.Count;

            public NavigationHistory(string homeUrl)
            {
                m_Entries.Add(string.IsNullOrWhiteSpace(homeUrl) ? SpatialPipelineState.DefaultHomeUrl : homeUrl);
                m_Index = 0;
            }

            public void Push(string url)
            {
                if (string.IsNullOrWhiteSpace(url))
                    return;
                if (string.Equals(Current, url, StringComparison.OrdinalIgnoreCase))
                    return;
                if (m_Index < m_Entries.Count - 1)
                    m_Entries.RemoveRange(m_Index + 1, m_Entries.Count - m_Index - 1);
                m_Entries.Add(url);
                m_Index = m_Entries.Count - 1;
            }

            public bool TryGoBack(out string url)
            {
                if (!CanGoBack)
                {
                    url = Current;
                    return false;
                }
                m_Index--;
                url = Current;
                return true;
            }

            public bool TryGoForward(out string url)
            {
                if (!CanGoForward)
                {
                    url = Current;
                    return false;
                }
                m_Index++;
                url = Current;
                return true;
            }
        }
    }
}
