using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Networking;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Floating dark spatial browser window with bounded navigation history, URL input fed by
    /// AirKeyboard (with persistent focus across gaze clicks), quick URL token chips, working card
    /// actions, visual selection/highlighting, pinch/grab via WindowManipulator, and ARCore/ARKit
    /// Spatial Anchor pinning with safe HUD fallback.
    /// </summary>
    public class SpatialBrowserWindow : MonoBehaviour
    {
        const string k_SearchingPrefix = "Searching: ";
        const string k_LoadingPrefix = "Loading: ";
        const int k_RequestTimeoutSeconds = 12;
        const int k_MaxSnippetChars = 160;
        const int k_MaxHistoryEntries = 50;
        const float k_PulseSpeed = 6f;

        static readonly Vector2 k_CanvasSize = new(880f, 520f);
        static readonly Color k_DarkBorder = M3Theme.GlassBorder;
        static readonly Color k_DarkBody = M3Theme.PanelFill;
        static readonly Color k_DarkCard = M3Theme.SurfaceCard;
        static readonly Color k_DarkUrlFill = M3Theme.FieldFill;
        static readonly Color k_DarkChipFill = M3Theme.ChipFill;
        static readonly Color k_DarkFooter = M3Theme.SurfaceFooter;

        static readonly Color k_NightBorder = M3Theme.NightBorder;
        static readonly Color k_NightBody = M3Theme.NightBody;
        static readonly Color k_NightCard = M3Theme.NightCard;
        static readonly Color k_NightUrlFill = M3Theme.NightFieldFill;
        static readonly Color k_NightChipFill = M3Theme.NightChipFill;
        static readonly Color k_NightFooter = M3Theme.NightFooter;

        static readonly Color k_SelectedCardTint = M3Theme.SurfaceCardSelected;
        static readonly Color k_FocusBorderColor = M3Theme.FocusBorder;
        static readonly Color k_UnfocusedUrlBorder = M3Theme.BorderUnfocused;
        static readonly Color k_AccentBar = M3Theme.Primary;
        static readonly Color k_AnchorActive = M3Theme.Connected;
        static readonly Color k_AnchorActiveFill = M3Theme.ConnectedFill;
        static readonly Color k_AnchorWarning = M3Theme.Warning;
        static readonly Color k_AnchorWarningFill = M3Theme.WarningFill;
        static readonly Color k_AnchorNeutralFill = M3Theme.ChipFillMuted;
        static readonly Color k_DividerColor = M3Theme.DividerStrong;

        [SerializeField] Transform m_Head;
        [SerializeField] AirKeyboard m_Keyboard;
        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] ARAnchorManager m_AnchorManager;
        [SerializeField] Vector2 m_HeadOffset = new(0f, WindowLayout.BrowserOffsetY);
        [SerializeField, Min(0.4f)] float m_Distance = WindowLayout.BrowserDistance;
        [SerializeField] bool m_StartVisible;
        [SerializeField] bool m_NightMode = true;

        readonly NavigationHistory m_History = new(SpatialPipelineState.DefaultHomeUrl, k_MaxHistoryEntries);
        readonly List<CardView> m_Cards = new();
        readonly List<Image> m_ChipFills = new();

        RectTransform m_Surface;
        WindowManipulator m_Window;
        SpatialWindow m_Spatial;
        SpatialAnchorWindow m_Anchor;
        bool m_Placed;
        Image m_BodyBorder;
        Image m_BodyFill;
        Image m_UrlBarBorder;
        Image m_UrlBarFill;
        Image m_FooterFill;
        TMP_InputField m_UrlInput;
        M3Button m_BackButton;
        M3Button m_ForwardButton;
        M3Button m_RefreshButton;
        M3Button m_PinButton;
        M3Button m_ThemeButton;
        TMP_Text m_PageTitle;
        TMP_Text m_PageSubtitle;
        Image m_StatusDot;
        TMP_Text m_StatusText;
        TMP_Text m_AnchorBadgeText;
        Image m_AnchorBadgeFill;

        bool m_WebMode;
        bool m_IsVisible;
        bool m_IsInputFocused;
        BrowserLoadState m_LoadState = BrowserLoadState.Idle;
        bool m_SkipNextKeyChar;
        bool m_Subscribed;
        Keyboard m_HardwareKeyboard;
        bool m_WindowSubscribed;
        bool m_SuppressCaretSync;
        int m_CaretIndex;
        int m_SelectedSnippetIndex = -1;
        int m_RequestSequence;
        float m_LastSubmitTime = float.NegativeInfinity;

        enum BrowserLoadState { Idle, Loading, Loaded, Error }
        enum CardAction { None, Navigate, TogglePin, OpenExternal, OpenOnPc }

        public RectTransform Surface => m_Surface;
        public TMP_InputField UrlInput => m_UrlInput;
        public WindowManipulator Window => m_Window;
        public SpatialAnchorWindow Anchor => m_Anchor;
        public bool IsVisible => m_IsVisible;
        public bool IsWebMode => m_WebMode;
        public bool IsNightMode => m_NightMode;
        public bool IsInputFocused => m_IsInputFocused;
        public bool IsLoading => m_LoadState == BrowserLoadState.Loading;
        public bool HasError => m_LoadState == BrowserLoadState.Error;
        public string CurrentUrl => m_History.Current;
        public int SelectedSnippetIndex => m_SelectedSnippetIndex;

        public event Action<bool> InputFocusChanged;
        public event Action<bool> VisibilityChanged;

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
            SetVisible(visible, reposition: true, instant: false);
        }

        void SetVisible(bool visible, bool reposition, bool instant)
        {
            var changed = m_IsVisible != visible;
            m_IsVisible = visible;
            if (m_Surface != null)
            {
                // Only a window that has never been placed yet picks a spot: a window the user has
                // already put somewhere keeps its pose, and no other window moves for it.
                if (visible && reposition && !m_Placed)
                {
                    PositionIfUnanchored(yawOffsetDegrees: 0f);
                    m_Placed = true;
                }
                if (instant)
                    m_Surface.gameObject.SetActive(visible);
                else
                    M3Fade.SetShown(m_Surface.gameObject, visible);
            }
            if (!visible)
                SetInputFocus(false);
            if (changed)
            {
                Debug.Log($"[Browser] {(visible ? "Shown" : "Hidden")}");
                VisibilityChanged?.Invoke(visible);
                WindowDeck.NotifyVisibility(WindowRegistry.BrowserId, visible);
            }
        }

        public void ToggleVisible() => SetVisible(!m_IsVisible);

        public void Minimize() => SetVisible(false);

        public void Close() => SetVisible(false);

        public void SetInputFocus(bool focused)
        {
            if (m_IsInputFocused == focused)
                return;
            m_IsInputFocused = focused;
            UpdateUrlFocusVisual();
            InputFocusChanged?.Invoke(focused);
        }

        public void SetNightMode(bool nightMode)
        {
            m_NightMode = nightMode;
            ApplyTheme();
            SetStatus(nightMode ? "Night mode enabled" : "Dark mode enabled", m_LoadState);
        }

        public void ToggleNightMode() => SetNightMode(!m_NightMode);

        /// <summary>Web Mode: the home page shows the web favorites (Google search and EasyEDA), a
        /// typed query becomes a Google search or a direct link (WebModeUrls), and a page can be
        /// sent to the paired Windows PC's browser. Turning it off restores the normal home cards.</summary>
        public void SetWebMode(bool webMode)
        {
            if (m_WebMode == webMode)
                return;
            Debug.Log($"[Browser] Web mode {(webMode ? "on" : "off")}");
            SetInputFocus(false);
            NavigateTo(SpatialPipelineState.DefaultHomeUrl);
            m_WebMode = webMode;
            if (string.Equals(m_History.Current, SpatialPipelineState.DefaultHomeUrl, StringComparison.OrdinalIgnoreCase))
                PopulateHomeCards();
        }

        /// <summary>Sends the current page to the paired PC's default browser when control is connected.</summary>
        public void OpenOnPc()
        {
            var command = WebModeUrls.OpenOnPcCommand(m_History.Current);
            if (command != null && InputHub.SendRemoteCommand(command))
            {
                SetStatus("فتح الصفحة على الحاسوب", BrowserLoadState.Loaded);
                return;
            }
            SetStatus("اربط الحاسوب من تطبيق الحاسوب أولًا (DesktopStreamer)", BrowserLoadState.Error);
        }

        public void SelectSnippet(int index)
        {
            m_SelectedSnippetIndex = index >= 0 && index < m_Cards.Count ? index : -1;
            ApplyCardHighlights();
            if (m_SelectedSnippetIndex >= 0)
            {
                var snippet = m_Cards[m_SelectedSnippetIndex].TitleText != null
                    ? m_Cards[m_SelectedSnippetIndex].TitleText.text
                    : "item";
                SetStatus($"Selected: {snippet}", m_LoadState);
            }
        }

        public void RecenterWindow() => RecenterWindow(0f);

        public void RecenterWindow(float yawOffsetDegrees)
        {
            if (m_Anchor != null && m_Anchor.IsAnchored)
                m_Anchor.Unpin(SpatialAnchorWindow.StatusFloating);
            m_Window?.StopActiveTransition();
            PositionRelativeToHead(yawOffsetDegrees + ClearYawOffset(), smooth: true);
            m_Placed = true;
        }

        // A yaw that keeps this window clear of the other registered windows (0 when alone).
        float ClearYawOffset()
        {
            if (m_Head == null)
                ResolveReferences();
            var offset = new Vector3(m_HeadOffset.x, m_HeadOffset.y, m_Distance);
            return WindowRegistry.FindClearYaw(WindowRegistry.BrowserId, m_Head, offset, m_Distance, k_CanvasSize.x,
                k_CanvasSize.y);
        }

        void HandleRecenterRequested() => RecenterWindow();

        public void NavigateHome()
        {
            SetInputFocus(false);
            NavigateTo(SpatialPipelineState.DefaultHomeUrl);
        }

        public void GoBack()
        {
            if (!m_History.TryGoBack(out var url))
                return;
            UpdateUrlBar(url);
            UpdateNavigationButtons();
            var isSearch = SpatialPipelineState.TryExtractSearchQuery(url, out var query);
            _ = LoadPageAsync(url, isSearch, query);
        }

        public void GoForward()
        {
            if (!m_History.TryGoForward(out var url))
                return;
            UpdateUrlBar(url);
            UpdateNavigationButtons();
            var isSearch = SpatialPipelineState.TryExtractSearchQuery(url, out var query);
            _ = LoadPageAsync(url, isSearch, query);
        }

        public void Refresh()
        {
            // The top update/reload button always reloads the current screen content. A second press
            // restarts the load: LoadPageAsync bumps m_RequestSequence and discards the older result.
            var url = m_History.Current;
            UpdateUrlBar(url);
            var isSearch = SpatialPipelineState.TryExtractSearchQuery(url, out var query);
            _ = LoadPageAsync(url, isSearch, query, isReload: true);
        }

        public void ClearUrlBar()
        {
            if (m_UrlInput == null)
                return;
            m_SuppressCaretSync = true;
            m_UrlInput.text = string.Empty;
            m_SuppressCaretSync = false;
            m_CaretIndex = 0;
            SyncCaret();
            SetInputFocus(true);
        }

        public void AppendUrlToken(string token)
        {
            if (m_UrlInput == null || string.IsNullOrEmpty(token))
                return;
            SetInputFocus(true);
            var current = m_UrlInput.text ?? string.Empty;
            var maxLen = m_UrlInput.characterLimit;
            if (maxLen > 0 && current.Length + token.Length > maxLen)
                return;
            m_CaretIndex = Mathf.Clamp(m_CaretIndex, 0, current.Length);
            m_SuppressCaretSync = true;
            m_UrlInput.text = current.Insert(m_CaretIndex, token);
            m_SuppressCaretSync = false;
            m_CaretIndex += token.Length;
            SyncCaret();
        }

        public void SubmitUrlBar()
        {
            if (m_UrlInput == null)
                return;
            // TMP's onSubmit and AirKeyboard's KEY ENTER can both fire for one Enter press.
            if (!SpatialStability.ConsumeSubmit(ref m_LastSubmitTime, Time.unscaledTime))
                return;
            SetInputFocus(false);
            NavigateTo(m_UrlInput.text);
        }

        public void NavigateTo(string rawInput)
        {
            var (url, isSearch, query) = m_WebMode
                ? WebModeUrls.Resolve(rawInput)
                : SpatialPipelineState.NormalizeUrl(rawInput);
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
            if (SpatialPipelineState.IsHttpUrl(m_History.Current) &&
                !string.Equals(m_History.Current, SpatialPipelineState.DefaultHomeUrl, StringComparison.OrdinalIgnoreCase))
            {
                Application.OpenURL(m_History.Current);
                SetStatus("Opened in system browser", BrowserLoadState.Loaded);
            }
            else
            {
                SetStatus("No external web page loaded", BrowserLoadState.Idle);
            }
#else
            SetStatus("External browser unavailable on this platform", BrowserLoadState.Error);
#endif
        }

        void Awake()
        {
            SessionLog.KeepTag("[Browser]");
            ResolveReferences();
            BuildWindow();
            m_Spatial = m_Surface.gameObject.AddComponent<SpatialWindow>();
            m_Spatial.Configure(WindowRegistry.BrowserId, m_Surface, m_Head);
            m_Spatial.RecenterRequested += HandleRecenterRequested;
            WindowDeck.Register(WindowRegistry.BrowserId, "Browser", "open_with", WindowDeck.MainGroup,
                () => m_IsVisible, () => SetVisible(true), () => SetVisible(false));
            WindowDeck.NotifyVisibility(WindowRegistry.BrowserId, m_IsVisible);
            if (m_Spatial.TryApplySavedPose())
                m_Placed = true;
            else
            {
                PositionIfUnanchored(yawOffsetDegrees: 0f);
                m_Placed = true;
            }
            ApplyTheme();
            UpdateUrlFocusVisual();
            PopulateHomeCards();
            UpdateUrlBar(m_History.Current);
            UpdateNavigationButtons();
            UpdateRefreshButton();
            SetStatus("Ready", BrowserLoadState.Idle);
            SetVisible(m_StartVisible, reposition: false, instant: true);
        }

        void OnEnable()
        {
            ResolveReferences();
            Subscribe();
            SyncHardwareKeyboard();
        }

        void OnDisable()
        {
            Unsubscribe();
        }

        void OnDestroy()
        {
            if (m_HardwareKeyboard != null)
                m_HardwareKeyboard.onTextInput -= HandleHardwareTextInput;
            WindowDeck.Unregister(WindowRegistry.BrowserId);
        }

        void Update()
        {
            PollHardwareKeyboard();
            var loading = m_LoadState == BrowserLoadState.Loading;
            if (loading && m_StatusDot != null)
            {
                var pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * k_PulseSpeed);
                m_StatusDot.color = M3Theme.WithAlpha(M3Theme.Primary, Mathf.Lerp(0.35f, 1f, pulse));
            }
            // Visible loading indicator: the refresh icon spins while content loads.
            var refreshIcon = m_RefreshButton != null ? m_RefreshButton.IconText : null;
            if (refreshIcon != null)
            {
                refreshIcon.rectTransform.localRotation = loading
                    ? Quaternion.Euler(0f, 0f, -Mathf.Repeat(Time.unscaledTime * 300f, 360f))
                    : Quaternion.identity;
            }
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
            if (!m_Subscribed)
            {
                if (m_Keyboard != null)
                {
                    m_Keyboard.OnCommand += HandleKeyboardCommand;
                    m_Keyboard.OnKeyPressed += HandleKeyPressed;
                }
                if (m_Anchor != null)
                    m_Anchor.AnchorStateChanged += HandleAnchorStateChanged;
                m_Subscribed = true;
            }
            if (!m_WindowSubscribed && m_Window != null)
            {
                m_Window.DragStarted += HandleWindowDragStarted;
                m_WindowSubscribed = true;
            }
        }

        void Unsubscribe()
        {
            if (m_Subscribed)
            {
                if (m_Keyboard != null)
                {
                    m_Keyboard.OnCommand -= HandleKeyboardCommand;
                    m_Keyboard.OnKeyPressed -= HandleKeyPressed;
                }
                if (m_Anchor != null)
                    m_Anchor.AnchorStateChanged -= HandleAnchorStateChanged;
                m_Subscribed = false;
            }
            if (m_WindowSubscribed && m_Window != null)
            {
                m_Window.DragStarted -= HandleWindowDragStarted;
                m_WindowSubscribed = false;
            }
        }

        void HandleWindowDragStarted()
        {
            // Grabbing an anchored browser unpins it cleanly so ARCore never fights the user's hand.
            if (m_Anchor != null && m_Anchor.IsAnchored)
                m_Anchor.Unpin(SpatialAnchorWindow.StatusFloating);
        }

        void BuildWindow()
        {
            m_Surface = M3.Canvas("Spatial Browser Window", transform, k_CanvasSize, m_Distance);
            m_Surface.gameObject.AddComponent<GazeCanvas>();
            m_Window = m_Surface.gameObject.AddComponent<WindowManipulator>();
            m_Window.SetReferenceScale(Vector3.one * M3Theme.DpToMeters(1f, m_Distance));
            m_Anchor = m_Surface.gameObject.AddComponent<SpatialAnchorWindow>();
            m_Anchor.Configure(m_Surface, m_Fusion, m_AnchorManager);

            m_BodyBorder = M3.Surface("Browser Border", m_Surface, Vector2.zero, k_CanvasSize, k_NightBorder, M3Theme.k_ShapePanel);
            GlassTheme.ApplyRing(m_BodyBorder, M3Theme.k_ShapePanel);
            GlassTheme.AddSoftShadow(m_BodyBorder.rectTransform, M3Theme.k_ShapePanel);
            m_BodyFill = M3.Surface("Browser Body", m_BodyBorder.rectTransform, Vector2.zero,
                new Vector2(k_CanvasSize.x - 4f, k_CanvasSize.y - 4f), k_NightBody, M3Theme.k_ShapePanel - 1f);
            GlassTheme.Register(m_BodyFill, k_NightBody);
            var body = m_BodyFill.rectTransform;

            BuildToolbar(body);
            M3.Surface("Top Divider", body, new Vector2(0f, 183f), new Vector2(836f, 1.5f), k_DividerColor, 0f);
            BuildChipRow(body);
            BuildContentArea(body);
            M3.Surface("Bottom Divider", body, new Vector2(0f, -179f), new Vector2(836f, 1.5f), k_DividerColor, 0f);
            BuildFooter(body);
        }

        void BuildToolbar(RectTransform body)
        {
            var bar = M3.Group("Browser Toolbar", body, new Vector2(0f, 216f), new Vector2(836f, 48f));

            m_BackButton = M3.IconButton("Back", bar, "chevron_left", M3Button.Variant.Text,
                new Vector2(-396f, 0f), GoBack, 44f);
            m_ForwardButton = M3.IconButton("Forward", bar, "chevron_right", M3Button.Variant.Text,
                new Vector2(-346f, 0f), GoForward, 44f);
            m_RefreshButton = M3.IconButton("Refresh", bar, "refresh", M3Button.Variant.Text,
                new Vector2(-296f, 0f), Refresh, 44f);
            M3.IconButton("Home", bar, "home", M3Button.Variant.Text,
                new Vector2(-246f, 0f), NavigateHome, 44f);

            m_UrlBarBorder = M3.Surface("URL Bar Border", bar, new Vector2(-2f, 0f), new Vector2(424f, 44f),
                k_UnfocusedUrlBorder, M3Theme.k_ShapeFull);
            GlassTheme.ApplyRing(m_UrlBarBorder, M3Theme.k_ShapeFull);
            m_UrlBarFill = M3.Surface("URL Bar Fill", m_UrlBarBorder.rectTransform, Vector2.zero,
                new Vector2(420f, 40f), k_NightUrlFill, M3Theme.k_ShapeFull);
            GlassTheme.Register(m_UrlBarFill, k_NightUrlFill);
            var urlPill = m_UrlBarFill.rectTransform;

            M3.Icon("URL Icon", urlPill, "auto_awesome", M3Theme.k_IconCompact, new Vector2(-188f, 0f), M3Theme.OnSurfaceVariant);
            m_UrlInput = CreateUrlInput(urlPill, new Vector2(-26f, 0f), new Vector2(288f, 36f));
            M3.IconButton("Clear URL", urlPill, "close", M3Button.Variant.Text,
                new Vector2(142f, 0f), ClearUrlBar, 34f);
            M3.IconButton("Go URL", urlPill, "chevron_right", M3Button.Variant.Filled,
                new Vector2(186f, 0f), SubmitUrlBar, 34f);

            m_PinButton = M3.IconButton("Spatial Pin", bar, "my_location", M3Button.Variant.Tonal,
                new Vector2(232f, 0f), ToggleSpatialPin, 40f);
            m_ThemeButton = M3.IconButton("Night Mode", bar, "visibility", M3Button.Variant.Tonal,
                new Vector2(276f, 0f), ToggleNightMode, 40f);
            M3.IconButton("Recenter Browser", bar, "open_with", M3Button.Variant.Text,
                new Vector2(320f, 0f), RecenterWindow, 40f);
            M3.IconButton("Minimize Browser", bar, "minimize", M3Button.Variant.Text,
                new Vector2(364f, 0f), Minimize, 40f);
            M3.IconButton("Close Browser", bar, "close", M3Button.Variant.Text,
                new Vector2(408f, 0f), Close, 40f);
        }

        void BuildChipRow(RectTransform body)
        {
            var row = M3.Group("URL Quick Chips", body, new Vector2(0f, 159f), new Vector2(828f, 32f));
            BuildChip(row, ".", ".", -358f, 72f, () => AppendUrlToken("."));
            BuildChip(row, "/", "/", -278f, 72f, () => AppendUrlToken("/"));
            BuildChip(row, ".com", ".com", -188f, 92f, () => AppendUrlToken(".com"));
            BuildChip(row, "-", "-", -98f, 72f, () => AppendUrlToken("-"));
            BuildChip(row, ":", ":", -18f, 72f, () => AppendUrlToken(":"));
            BuildChip(row, "www.", "www.", 74f, 96f, () => AppendUrlToken("www."));
            BuildChip(row, "Open External", "Open in Browser", 316f, 176f, OpenExternally);
        }

        void BuildChip(RectTransform parent, string name, string label, float x, float width, Action onClick)
        {
            var fill = M3.Surface("Chip " + name, parent, new Vector2(x, 0f), new Vector2(width, 30f),
                k_NightChipFill, M3Theme.k_ShapeFull, raycastTarget: true);
            m_ChipFills.Add(fill);
            var button = fill.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = fill;
            button.onClick.AddListener(() => onClick?.Invoke());

            var stateLayer = M3.Surface("State Layer", fill.rectTransform, Vector2.zero, new Vector2(width, 30f),
                Color.clear, M3Theme.k_ShapeFull);
            fill.gameObject.AddComponent<M3StateLayer>().Initialize(stateLayer, button, M3Theme.OnSurface);

            var text = M3.Text("Label", fill.rectTransform, label, M3Theme.Type.LabelLarge, Vector2.zero,
                new Vector2(width - 16f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);
            text.textWrappingMode = TextWrappingModes.NoWrap;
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
            viewport.offsetMin = new Vector2(4f, 0f);
            viewport.offsetMax = new Vector2(-4f, 0f);

            var assets = M3Assets.Instance;
            var font = assets != null ? assets.Regular : null;
            var placeholder = NewInputText("Placeholder", viewport, font, "Enter URL or search...",
                M3Theme.WithAlpha(M3Theme.OnSurfaceVariant, 0.78f), FontStyles.Italic);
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
            input.customCaretColor = true;
            input.caretColor = M3Theme.Primary;
            input.selectionColor = M3Theme.WithAlpha(M3Theme.Primary, 0.35f);
            input.transition = Selectable.Transition.None;
            // Focus stays active across gaze clicks on AirKeyboard (GazePointer clears EventSystem
            // selection on press/release); exit focus explicitly via Esc, Go, Close, or HUD input.
            input.onSelect.AddListener(_ => SetInputFocus(true));
            input.onValueChanged.AddListener(HandleUrlChanged);
            input.onSubmit.AddListener(_ => SubmitUrlBar());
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
            var content = M3.Group("Spatial Content", body, new Vector2(0f, -18f), new Vector2(836f, 304f));
            m_PageTitle = M3.Text("Page Title", content, "Specter Spatial Browser", M3Theme.Type.TitleLarge,
                new Vector2(0f, 132f), new Vector2(800f, 30f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            m_PageTitle.textWrappingMode = TextWrappingModes.NoWrap;
            m_PageSubtitle = M3.Text("Page Subtitle", content, SpatialPipelineState.DefaultHomeUrl, M3Theme.Type.BodyMedium,
                new Vector2(0f, 104f), new Vector2(800f, 20f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_PageSubtitle.textWrappingMode = TextWrappingModes.NoWrap;

            float[] rowYs = { 52f, -28f, -108f };
            for (var i = 0; i < rowYs.Length; i++)
            {
                var index = i;
                var card = M3.Surface($"Content Card {i + 1}", content, new Vector2(0f, rowYs[i]),
                    new Vector2(808f, 70f), k_NightCard, 14f, raycastTarget: true);
                var button = card.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.targetGraphic = card;
                button.onClick.AddListener(() => OnCardClicked(index));

                var stateLayer = M3.Surface("State Layer", card.rectTransform, Vector2.zero,
                    new Vector2(808f, 70f), Color.clear, 14f);
                card.gameObject.AddComponent<M3StateLayer>().Initialize(stateLayer, button, M3Theme.OnSurface);

                var accent = M3.Surface("Highlight Bar", card.rectTransform, new Vector2(-390f, 0f),
                    new Vector2(4f, 42f), k_AccentBar, 2f);
                accent.gameObject.SetActive(false);

                var title = M3.Text("Title", card.rectTransform, string.Empty, M3Theme.Type.TitleMedium,
                    new Vector2(-10f, 17f), new Vector2(732f, 22f), M3Theme.OnSurface, TextAlignmentOptions.Left);
                title.textWrappingMode = TextWrappingModes.NoWrap;
                var snippet = M3.Text("Snippet", card.rectTransform, string.Empty, M3Theme.Type.BodyMedium,
                    new Vector2(-10f, -13f), new Vector2(732f, 36f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
                snippet.maxVisibleLines = 2;

                var actionIcon = M3.Icon("Action Icon", card.rectTransform, "chevron_right", M3Theme.k_IconMedium,
                    new Vector2(378f, 0f), M3Theme.OnSurfaceVariant);

                m_Cards.Add(new CardView
                {
                    Background = card,
                    AccentBar = accent,
                    TitleText = title,
                    SnippetText = snippet,
                    ActionIcon = actionIcon,
                });
            }
        }

        void BuildFooter(RectTransform body)
        {
            m_FooterFill = M3.Surface("Browser Footer", body, new Vector2(0f, -216f),
                new Vector2(836f, 52f), k_NightFooter, 16f);
            GlassTheme.Register(m_FooterFill, k_NightFooter);
            var footer = m_FooterFill.rectTransform;
            m_StatusDot = M3.Surface("Status Dot", footer, new Vector2(-394f, 0f),
                new Vector2(10f, 10f), M3Theme.Outline, M3Theme.k_ShapeFull);
            m_StatusText = M3.Text("Browser Status", footer, "Ready", M3Theme.Type.BodyMedium,
                new Vector2(-86f, 0f), new Vector2(588f, 36f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            m_StatusText.textWrappingMode = TextWrappingModes.NoWrap;

            m_AnchorBadgeFill = M3.Surface("Anchor Badge", footer, new Vector2(314f, 0f),
                new Vector2(184f, 32f), k_AnchorNeutralFill, M3Theme.k_ShapeFull);
            m_AnchorBadgeText = M3.Text("Anchor Label", m_AnchorBadgeFill.rectTransform,
                SpatialAnchorWindow.StatusFloating, M3Theme.Type.LabelLarge,
                Vector2.zero, new Vector2(168f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);
            m_AnchorBadgeText.textWrappingMode = TextWrappingModes.NoWrap;
        }

        void OnCardClicked(int index)
        {
            if (index < 0 || index >= m_Cards.Count)
                return;
            SelectSnippet(index);
            var card = m_Cards[index];
            switch (card.Action)
            {
                case CardAction.Navigate:
                    if (!string.IsNullOrEmpty(card.TargetUrl))
                        NavigateTo(card.TargetUrl);
                    break;
                case CardAction.TogglePin:
                    ToggleSpatialPin();
                    break;
                case CardAction.OpenExternal:
                    OpenExternally();
                    break;
                case CardAction.OpenOnPc:
                    OpenOnPc();
                    break;
            }
        }

        void PopulateHomeCards()
        {
            if (m_WebMode)
            {
                SetCard(0, WebModeUrls.Favorites[0].Title, "ابحث في الويب أو اكتب عنوانًا مباشرًا في شريط العنوان.",
                    WebModeUrls.Favorites[0].Url, CardAction.Navigate, WebModeUrls.Favorites[0].Icon);
                SetCard(1, WebModeUrls.Favorites[1].Title, "محرر الدوائر الإلكترونية على EasyEDA",
                    WebModeUrls.Favorites[1].Url, CardAction.Navigate, WebModeUrls.Favorites[1].Icon);
                SetCard(2, "فتح على الحاسوب", "افتح الصفحة الحالية في متصفح الحاسوب عبر DesktopStreamer",
                    string.Empty, CardAction.OpenOnPc, "desktop_windows");
                m_SelectedSnippetIndex = -1;
                ApplyCardHighlights();
                return;
            }
            SetCard(0, "Qadronix SpecterOS Docs", "Spatial window guide & ARCore anchoring controls.",
                "https://github.com/HAY2029/Qadronix-SpecterOS", CardAction.Navigate, "chevron_right");
            SetCard(1, "Search Web", "Focus the URL bar, type a query with AirKeyboard, and press Enter.",
                "https://www.google.com", CardAction.Navigate, "chevron_right");
            SetCard(2, "AR Foundation Spatial Anchors", "Pin this window in 6DoF space or fall back safely to HUD mode.",
                "https://docs.unity3d.com/Packages/com.unity.xr.arfoundation@6.0/manual/index.html",
                CardAction.Navigate, "chevron_right");
            m_SelectedSnippetIndex = -1;
            ApplyCardHighlights();
        }

        async Task LoadPageAsync(string url, bool isSearch, string query, bool isReload = false)
        {
            var sequence = ++m_RequestSequence;
            m_SelectedSnippetIndex = -1;
            ApplyCardHighlights();

            ApplyArabic(m_PageTitle, isSearch ? $"Search: {query}" : SpatialPipelineState.FormatDisplayHost(url),
                TextAlignmentOptions.Left);
            if (m_PageSubtitle != null)
                m_PageSubtitle.text = url;

            if (string.Equals(url, SpatialPipelineState.DefaultHomeUrl, StringComparison.OrdinalIgnoreCase))
            {
                if (isReload)
                {
                    // The home page is local: show the loading state briefly so the reload button gives
                    // visible feedback, then a clear result.
                    SetStatus("جارٍ تحديث الصفحة الرئيسية...", BrowserLoadState.Loading);
                    UpdateRefreshButton();
                    await Awaitable.WaitForSecondsAsync(0.25f);
                    if (this == null || sequence != m_RequestSequence)
                        return;
                    PopulateHomeCards();
                    SetStatus("تم تحديث الصفحة الرئيسية", BrowserLoadState.Loaded);
                    UpdateRefreshButton();
                    return;
                }
                PopulateHomeCards();
                SetStatus("Home", BrowserLoadState.Idle);
                UpdateRefreshButton();
                return;
            }

            if (!SpatialPipelineState.IsHttpUrl(url))
            {
                SetCard(0, "Unsupported URL scheme",
                    $"Cannot load '{url}' inside the spatial browser. Enter an http:// or https:// address or a search query.",
                    string.Empty, CardAction.None, string.Empty);
                SetCard(1, "Return Home", "Tap to go back to the Specter start page.",
                    SpatialPipelineState.DefaultHomeUrl, CardAction.Navigate, "home");
                SetCard(2, "Pin Window", "Toggle AR Foundation 6DoF anchoring for this window.",
                    string.Empty, CardAction.TogglePin, "my_location");
                SetStatus("Unsupported URL scheme", BrowserLoadState.Error);
                UpdateRefreshButton();
                return;
            }

            SetStatus(isSearch ? k_SearchingPrefix + query : k_LoadingPrefix + SpatialPipelineState.FormatDisplayHost(url),
                BrowserLoadState.Loading);
            UpdateRefreshButton();
            SetCard(0, isSearch ? $"Query: {query}" : SpatialPipelineState.FormatDisplayHost(url),
                "Connecting over the network...", url, CardAction.None, string.Empty);
            SetCard(1, "Spatial Pin", "Tap here to anchor this window in 6DoF AR space.",
                string.Empty, CardAction.TogglePin, "my_location");
            SetCard(2, "Open in System Browser", "Tap here to hand off this URL to the device browser.",
                url, CardAction.OpenExternal, "open_with");

            try
            {
                using var request = UnityWebRequest.Get(url);
                request.timeout = k_RequestTimeoutSeconds;
                await request.SendWebRequest();
                if (this == null || sequence != m_RequestSequence)
                    return;

                if (request.result != UnityWebRequest.Result.Success)
                {
                    var detail = request.responseCode > 0
                        ? $"HTTP {request.responseCode}"
                        : (string.IsNullOrWhiteSpace(request.error) ? "Offline or unreachable" : request.error);
                    SetCard(0, isSearch ? query : SpatialPipelineState.FormatDisplayHost(url),
                        $"Could not load page ({detail}). You can still open it in the system browser.",
                        url, CardAction.Navigate, "refresh");
                    SetStatus(isReload ? $"فشل تحديث الصفحة ({detail})" : $"Load failed ({detail})", BrowserLoadState.Error);
                    UpdateRefreshButton();
                    return;
                }

                var html = request.downloadHandler != null ? request.downloadHandler.text : string.Empty;
                var title = ExtractHtmlTitle(html);
                var snippet = ExtractPlainSnippet(html);
                if (m_PageTitle != null && !string.IsNullOrEmpty(title))
                    ApplyArabic(m_PageTitle, title, TextAlignmentOptions.Left);
                SetCard(0, string.IsNullOrEmpty(title) ? SpatialPipelineState.FormatDisplayHost(url) : title,
                    string.IsNullOrEmpty(snippet) ? "Loaded successfully." : snippet,
                    string.Empty, CardAction.None, string.Empty);
                SetCard(1, "Spatial Pin", "Tap here to toggle 6DoF spatial anchoring for this window.",
                    string.Empty, CardAction.TogglePin, "my_location");
                SetCard(2, "Open Externally", "Launch this URL in the native system browser.",
                    url, CardAction.OpenExternal, "open_with");
                SetStatus((isReload ? "تم تحديث الصفحة - " : "Loaded - ") + SpatialPipelineState.FormatDisplayHost(url),
                    BrowserLoadState.Loaded);
                UpdateRefreshButton();
            }
            catch (Exception e)
            {
                if (this == null || sequence != m_RequestSequence)
                    return;
                Debug.LogWarning($"[Browser] Load failed: {e.Message}");
                SetCard(0, SpatialPipelineState.FormatDisplayHost(url),
                    "Request failed. Check connectivity or open in the system browser.",
                    url, CardAction.Navigate, "refresh");
                SetStatus(isReload ? "فشل تحديث الصفحة" : "Request failed", BrowserLoadState.Error);
                UpdateRefreshButton();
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
                case "KEY UP":
                    MoveCaret(-m_CaretIndex);
                    break;
                case "KEY DOWN":
                {
                    var length = m_UrlInput != null && m_UrlInput.text != null ? m_UrlInput.text.Length : 0;
                    MoveCaret(length - m_CaretIndex);
                    break;
                }
            }
        }

        // Physical keyboard support: works with the air keyboard, and with a real Bluetooth, USB
        // or Editor keyboard. Skip when the TMP field itself has EventSystem selection.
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

        bool IsUrlFieldSelected()
        {
            var eventSystem = EventSystem.current;
            return eventSystem != null && m_UrlInput != null &&
                   eventSystem.currentSelectedGameObject == m_UrlInput.gameObject;
        }

        void PollHardwareKeyboard()
        {
            SyncHardwareKeyboard();
            if (m_HardwareKeyboard == null || !m_IsVisible || !m_IsInputFocused || IsUrlFieldSelected())
                return;
            if (m_HardwareKeyboard.backspaceKey.wasPressedThisFrame)
                DeleteBeforeCaret();
            if (m_HardwareKeyboard.enterKey.wasPressedThisFrame || m_HardwareKeyboard.numpadEnterKey.wasPressedThisFrame)
                SubmitUrlBar();
            if (m_HardwareKeyboard.escapeKey.wasPressedThisFrame)
                SetInputFocus(false);
            if (m_HardwareKeyboard.leftArrowKey.wasPressedThisFrame)
                MoveCaret(-1);
            if (m_HardwareKeyboard.rightArrowKey.wasPressedThisFrame)
                MoveCaret(1);
        }

        void HandleHardwareTextInput(char character)
        {
            if (!m_IsVisible || !m_IsInputFocused || IsUrlFieldSelected())
                return;
            if (!char.IsControl(character))
                InsertChar(character);
        }

        // Applies Arabic shaping, RTL direction and alignment for page cards, titles and status text.
        static void ApplyArabic(TMP_Text text, string value, TextAlignmentOptions latinAlignment)
        {
            if (text == null)
                return;
            var raw = value ?? string.Empty;
            var rtl = ArabicText.ContainsArabic(raw);
            text.isRightToLeftText = rtl;
            text.alignment = rtl ? TextAlignmentOptions.Right : latinAlignment;
            text.text = rtl ? ArabicText.Shape(raw) : raw;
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

        void UpdateRefreshButton()
        {
            if (m_RefreshButton == null)
                return;
            // Keep the refresh glyph; Update() spins it while loading.
            m_RefreshButton.Icon = "refresh";
            if (m_LoadState != BrowserLoadState.Loading && m_RefreshButton.IconText != null)
                m_RefreshButton.IconText.rectTransform.localRotation = Quaternion.identity;
        }

        void UpdateUrlFocusVisual()
        {
            if (m_UrlBarBorder != null)
                m_UrlBarBorder.color = m_IsInputFocused ? k_FocusBorderColor : k_UnfocusedUrlBorder;
        }

        void HandleAnchorStateChanged(bool anchored, string status)
        {
            // While pinned to a world anchor the head-relative pose is not the window's state; saved
            // head-relative poses resume once it floats again.
            if (m_Spatial != null)
                m_Spatial.PersistPose = !anchored;
            if (m_PinButton != null)
                m_PinButton.Selected = anchored;

            var isWarning = status == SpatialAnchorWindow.StatusLimited || status == SpatialAnchorWindow.StatusAnchoring;
            var isActive = anchored && !isWarning;
            if (m_AnchorBadgeText != null)
            {
                m_AnchorBadgeText.text = status;
                m_AnchorBadgeText.color = isWarning
                    ? k_AnchorWarning
                    : (isActive ? k_AnchorActive : M3Theme.OnSurfaceVariant);
            }
            if (m_AnchorBadgeFill != null)
                m_AnchorBadgeFill.color = isWarning
                    ? k_AnchorWarningFill
                    : (isActive ? k_AnchorActiveFill : k_AnchorNeutralFill);
        }

        void ApplyTheme()
        {
            if (m_BodyBorder != null)
                m_BodyBorder.color = m_NightMode ? k_NightBorder : k_DarkBorder;
            if (m_BodyFill != null)
                GlassTheme.UpdateBase(m_BodyFill, m_NightMode ? k_NightBody : k_DarkBody);
            if (m_UrlBarFill != null)
                GlassTheme.UpdateBase(m_UrlBarFill, m_NightMode ? k_NightUrlFill : k_DarkUrlFill);
            if (m_FooterFill != null)
                GlassTheme.UpdateBase(m_FooterFill, m_NightMode ? k_NightFooter : k_DarkFooter);
            var chipColor = m_NightMode ? k_NightChipFill : k_DarkChipFill;
            for (var i = 0; i < m_ChipFills.Count; i++)
            {
                if (m_ChipFills[i] != null)
                    m_ChipFills[i].color = chipColor;
            }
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

        void SetCard(int index, string title, string snippet, string targetUrl, CardAction action, string iconName)
        {
            if (index < 0 || index >= m_Cards.Count)
                return;
            var card = m_Cards[index];
            card.TargetUrl = targetUrl ?? string.Empty;
            card.Action = action;
            ApplyArabic(card.TitleText, title, TextAlignmentOptions.Left);
            ApplyArabic(card.SnippetText, snippet, TextAlignmentOptions.Left);
            if (card.ActionIcon != null)
            {
                var hasIcon = !string.IsNullOrEmpty(iconName);
                card.ActionIcon.gameObject.SetActive(hasIcon);
                if (hasIcon)
                    card.ActionIcon.text = M3Icons.Glyph(iconName);
            }
        }

        void SetStatus(string text, BrowserLoadState state)
        {
            m_LoadState = state;
            if (m_StatusText != null)
            {
                var shown = string.IsNullOrEmpty(text) ? "Ready" : text;
                var rtl = ArabicText.ContainsArabic(shown);
                m_StatusText.isRightToLeftText = rtl;
                m_StatusText.alignment = rtl ? TextAlignmentOptions.Right : TextAlignmentOptions.Left;
                m_StatusText.text = ArabicText.Shape(shown);
            }
            if (m_StatusDot != null)
            {
                m_StatusDot.color = state switch
                {
                    BrowserLoadState.Loading => M3Theme.Primary,
                    BrowserLoadState.Loaded => k_AnchorActive,
                    BrowserLoadState.Error => M3Theme.Error,
                    _ => M3Theme.Outline,
                };
            }
        }

        void PositionIfUnanchored(float yawOffsetDegrees)
        {
            if (m_Anchor != null && m_Anchor.IsAnchored)
                return;
            PositionRelativeToHead(yawOffsetDegrees + ClearYawOffset());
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
            var pos = m_Head.position + yawRotation * offset;
            if (smooth && m_Window != null)
                m_Window.SmoothTo(pos, yawRotation);
            else
                m_Surface.SetPositionAndRotation(pos, yawRotation);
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
            public TMP_Text ActionIcon;
            public string TargetUrl;
            public CardAction Action;
        }

        /// <summary>Bounded back/forward navigation stack for the spatial browser.</summary>
        public sealed class NavigationHistory
        {
            readonly List<string> m_Entries = new();
            readonly int m_MaxEntries;
            int m_Index;

            public string Current => m_Entries.Count > 0 ? m_Entries[m_Index] : string.Empty;
            public bool CanGoBack => m_Index > 0;
            public bool CanGoForward => m_Index < m_Entries.Count - 1;
            public int Count => m_Entries.Count;

            public NavigationHistory(string homeUrl, int maxEntries = k_MaxHistoryEntries)
            {
                m_MaxEntries = Math.Max(2, maxEntries);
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
                if (m_Entries.Count > m_MaxEntries)
                {
                    var overflow = m_Entries.Count - m_MaxEntries;
                    m_Entries.RemoveRange(0, overflow);
                }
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
