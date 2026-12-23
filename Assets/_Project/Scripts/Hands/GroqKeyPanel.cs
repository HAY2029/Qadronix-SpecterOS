using System;
using System.Collections.Generic;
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
    /// <summary>
    /// Small M3 "AI / Voice" settings panel: saves the Groq API key on the device (PlayerPrefs) while
    /// the user types it with AirKeyboard. The field is masked (ContentType.Password). It also picks
    /// the model and tests the connection without ever showing or logging the key.
    /// </summary>
    public class GroqKeyPanel : MonoBehaviour
    {
        static readonly Vector2 k_CanvasSize = new(660f, 420f);
        static readonly Color k_BorderColor = M3Theme.Primary;
        static readonly Color k_BodyColor = M3Theme.PanelFill;
        static readonly Color k_FieldBorderColor = M3Theme.BorderSubtle;
        static readonly Color k_FieldFillColor = M3Theme.FieldFill;
        static readonly Color k_OkColor = M3Theme.Connected;

        [SerializeField] Transform m_Head;
        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] AirKeyboard m_Keyboard;
        [SerializeField] AICommandController m_AICommands;
        [SerializeField] Vector2 m_HeadOffset = new(0f, 0.02f);
        [SerializeField, Min(0.4f)] float m_Distance = 1f;

        readonly List<M3Button> m_ModelButtons = new();
        RectTransform m_Surface;
        SpatialWindow m_Spatial;
        TMP_InputField m_Input;
        TMP_Text m_StatusText;
        TMP_Text m_HintText;
        bool m_IsVisible;
        bool m_Subscribed;
        bool m_Testing;
        Keyboard m_HardwareKeyboard;
        float m_LastSubmitTime = float.NegativeInfinity;

        public bool IsVisible => m_IsVisible;
        public TMP_InputField KeyInput => m_Input;

        /// <summary>Raised when the panel opens or closes, so the shell can hand keyboard focus over.</summary>
        public event Action<bool> VisibilityChanged;

        /// <summary>Wires the shared keyboard and AI controller. Called by CoreServices.</summary>
        public void Bind(AirKeyboard keyboard, AICommandController aiCommands)
        {
            Unsubscribe();
            m_Keyboard = keyboard;
            m_AICommands = aiCommands;
            RefreshStatus();
            RefreshModelButtons();
            if (isActiveAndEnabled)
                Subscribe();
        }

        void Awake()
        {
            SessionLog.KeepTag("[Key]");
            ResolveReferences();
            BuildPanel();
            ConfigureSpatialWindow();
            if (m_Spatial == null || !m_Spatial.TryApplySavedPose())
                PositionRelativeToHead();
            SetVisible(false);
        }

        void ConfigureSpatialWindow()
        {
            if (m_Surface == null)
                return;
            m_Spatial = m_Surface.GetComponent<SpatialWindow>();
            if (m_Spatial == null)
                m_Spatial = m_Surface.gameObject.AddComponent<SpatialWindow>();
            m_Spatial.Configure(WindowRegistry.KeyPanelId, m_Surface, m_Head);
            m_Spatial.RecenterRequested -= HandleRecenterRequested;
            m_Spatial.RecenterRequested += HandleRecenterRequested;
            WindowDeck.Register(WindowRegistry.KeyPanelId, "AI Key", "key", string.Empty,
                () => m_IsVisible, () => SetVisible(true), () => SetVisible(false));
        }

        void OnDestroy()
        {
            if (m_HardwareKeyboard != null)
                m_HardwareKeyboard.onTextInput -= HandleHardwareTextInput;
            WindowDeck.Unregister(WindowRegistry.KeyPanelId);
        }

        void HandleRecenterRequested() => PositionRelativeToHead();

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

        void Update()
        {
            PollHardwareKeyboard();
        }

        // Physical keyboard (Bluetooth, USB, or the Editor) types into the same key field as the
        // air keyboard. Skip while the TMP field itself has EventSystem selection.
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

        bool IsKeyFieldSelected()
        {
            var eventSystem = EventSystem.current;
            return eventSystem != null && m_Input != null &&
                   eventSystem.currentSelectedGameObject == m_Input.gameObject;
        }

        void PollHardwareKeyboard()
        {
            SyncHardwareKeyboard();
            if (m_HardwareKeyboard == null || !m_IsVisible || IsKeyFieldSelected())
                return;
            if (m_HardwareKeyboard.backspaceKey.wasPressedThisFrame)
                DeleteLastCharacter();
            if (m_HardwareKeyboard.enterKey.wasPressedThisFrame || m_HardwareKeyboard.numpadEnterKey.wasPressedThisFrame)
                SaveCurrentKey();
            if (m_HardwareKeyboard.escapeKey.wasPressedThisFrame)
                SetVisible(false);
        }

        void HandleHardwareTextInput(char character)
        {
            if (!m_IsVisible || IsKeyFieldSelected())
                return;
            if (!char.IsControl(character))
                InsertCharacter(character);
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
            m_Subscribed = false;
        }

        void BuildPanel()
        {
            m_Surface = M3.Canvas("Groq Key Panel", transform, k_CanvasSize, m_Distance);
            m_Surface.gameObject.AddComponent<GazeCanvas>();

            var border = M3.Surface("Panel Border", m_Surface, Vector2.zero, k_CanvasSize,
                GlassTheme.BorderColor(k_BorderColor), M3Theme.k_ShapePanel);
            GlassTheme.ApplyRing(border, M3Theme.k_ShapePanel);
            GlassTheme.AddSoftShadow(border.rectTransform, M3Theme.k_ShapePanel);
            var bodyFill = M3.Surface("Panel Body", border.rectTransform, Vector2.zero,
                new Vector2(k_CanvasSize.x - 4f, k_CanvasSize.y - 4f), k_BodyColor, M3Theme.k_ShapePanel - 1f);
            GlassTheme.Register(bodyFill, k_BodyColor);
            var body = bodyFill.rectTransform;

            var title = M3.Text("Title", body, "AI / Voice", M3Theme.Type.TitleMedium,
                new Vector2(0f, 180f), new Vector2(580f, 30f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            title.textWrappingMode = TextWrappingModes.NoWrap;

            m_StatusText = M3.Text("Key Status", body, GroqKeyStore.StatusText(string.Empty), M3Theme.Type.LabelLarge,
                new Vector2(0f, 142f), new Vector2(580f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);
            m_StatusText.textWrappingMode = TextWrappingModes.NoWrap;

            var fieldBorder = M3.Surface("Key Field Border", body, new Vector2(-22f, 86f),
                new Vector2(536f, 52f), k_FieldBorderColor, M3Theme.k_ShapeFull);
            var fieldFill = M3.Surface("Key Field Fill", fieldBorder.rectTransform, Vector2.zero,
                new Vector2(532f, 48f), k_FieldFillColor, M3Theme.k_ShapeFull).rectTransform;
            m_Input = CreateKeyInput(fieldFill, Vector2.zero, new Vector2(496f, 40f));

            // AirKeyboard has no underscore key; Groq keys start with one.
            M3.Button("Insert Underscore", body, "_", M3Button.Variant.Tonal,
                new Vector2(276f, 86f), InsertUnderscore, width: 64f);

            M3.Button("Save Key", body, "Save", M3Button.Variant.Filled,
                new Vector2(-204f, 10f), SaveCurrentKey, "check", width: 128f);
            M3.Button("Clear Key", body, "Clear", M3Button.Variant.Outlined,
                new Vector2(-68f, 10f), ClearSavedKey, width: 128f);
            M3.Button("Minimize Key Panel", body, "Min", M3Button.Variant.Outlined,
                new Vector2(68f, 10f), Minimize, width: 128f);
            M3.Button("Close Key Panel", body, "Close", M3Button.Variant.Text,
                new Vector2(204f, 10f), Close, width: 128f);

            var models = AICommandController.AvailableModels;
            for (var i = 0; i < models.Length && i < 3; i++)
            {
                var model = models[i];
                var button = M3.Button("Model " + model, body, ShortModelName(model), M3Button.Variant.Outlined,
                    new Vector2(-196f + i * 196f, -58f), () => SelectModel(model), width: 184f);
                m_ModelButtons.Add(button);
            }

            M3.Button("Test Connection", body, "اختبار الاتصال", M3Button.Variant.Tonal,
                new Vector2(0f, -126f), TestConnection, width: 220f);

            m_HintText = M3.Text("Hint", body, "Type the key with AirKeyboard. Enter saves, Esc closes.", M3Theme.Type.BodyMedium,
                new Vector2(0f, -186f), new Vector2(600f, 22f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_HintText.textWrappingMode = TextWrappingModes.NoWrap;
        }

        static string ShortModelName(string model)
        {
            if (string.IsNullOrEmpty(model))
                return string.Empty;
            var slash = model.LastIndexOf('/');
            return slash >= 0 && slash < model.Length - 1 ? model.Substring(slash + 1) : model;
        }

        TMP_InputField CreateKeyInput(RectTransform parent, Vector2 position, Vector2 size)
        {
            var root = new GameObject("Key Input", typeof(RectTransform));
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
            viewport.offsetMin = new Vector2(10f, 0f);
            viewport.offsetMax = new Vector2(-10f, 0f);

            var assets = M3Assets.Instance;
            var font = assets != null ? assets.Regular : null;
            var placeholder = NewInputText("Placeholder", viewport, font, "Type the key here",
                M3Theme.WithAlpha(M3Theme.OnSurfaceVariant, 0.78f), FontStyles.Italic);
            var text = NewInputText("Text", viewport, font, string.Empty, M3Theme.OnSurface, FontStyles.Normal);

            var input = root.AddComponent<TMP_InputField>();
            input.targetGraphic = hitTarget;
            input.textViewport = viewport;
            input.textComponent = text;
            input.placeholder = placeholder;
            if (font != null)
                input.fontAsset = font;
            input.contentType = TMP_InputField.ContentType.Password;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.richText = false;
            input.shouldHideSoftKeyboard = true;
            input.characterLimit = 200;
            input.customCaretColor = true;
            input.caretColor = M3Theme.Primary;
            input.selectionColor = M3Theme.WithAlpha(M3Theme.Primary, 0.35f);
            input.transition = Selectable.Transition.None;
            input.onSubmit.AddListener(_ => SaveCurrentKey());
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
            tmp.fontSize = 16f;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Left;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.raycastTarget = false;
            tmp.text = content;
            return tmp;
        }

        public void SetVisible(bool visible)
        {
            var changed = m_IsVisible != visible;
            m_IsVisible = visible;
            if (m_Surface != null)
            {
                if (visible)
                {
                    if (m_Head == null)
                        ResolveReferences();
                    // Typing the key needs the keyboard; opening it minimizes the touchpad.
                    if (m_Keyboard != null && !m_Keyboard.IsVisible)
                        m_Keyboard.SetVisible(true);
                    // First open: a spot clear of the windows already showing. Later opens: its own pose.
                    if (m_Spatial == null || !m_Spatial.TryApplySavedPose())
                        PositionRelativeToHead();
                    RefreshStatus();
                    RefreshModelButtons();
                }
                M3Fade.SetShown(m_Surface.gameObject, visible);
            }
            if (changed)
            {
                VisibilityChanged?.Invoke(visible);
                WindowDeck.NotifyVisibility(WindowRegistry.KeyPanelId, visible);
            }
        }

        public void ToggleVisible() => SetVisible(!m_IsVisible);

        public void Minimize() => SetVisible(false);

        public void Close() => SetVisible(false);

        /// <summary>Saves the typed key in PlayerPrefs (not encrypted; see GroqKeyStore) and clears the field.</summary>
        public void SaveCurrentKey()
        {
            if (m_Input == null)
                return;
            // TMP's onSubmit and AirKeyboard's KEY ENTER can both fire for one Enter press.
            if (!SpatialStability.ConsumeSubmit(ref m_LastSubmitTime, Time.unscaledTime))
                return;
            var key = (m_Input.text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(key))
            {
                SetStatusMessage("Enter a key first", isError: true);
                return;
            }
            GroqKeyStore.Save(key);
            m_Input.text = string.Empty;
            // Never log the key value, not even a part of it.
            Debug.Log("[Key] Groq API key saved");
            RefreshStatus();
        }

        public void ClearSavedKey()
        {
            GroqKeyStore.Clear();
            if (m_Input != null)
                m_Input.text = string.Empty;
            Debug.Log("[Key] Groq API key cleared");
            RefreshStatus();
        }

        /// <summary>Checks the key and network through AICommandController. Never shows or logs the key.</summary>
        public void TestConnection() => _ = TestConnectionAsync();

        async Task TestConnectionAsync()
        {
            if (m_Testing)
                return;
            if (m_AICommands == null)
            {
                SetStatusMessage("AI controller unavailable", isError: true);
                return;
            }
            m_Testing = true;
            SetStatusMessage("Testing connection...", isError: false);
            var result = await m_AICommands.TestConnectionAsync();
            m_Testing = false;
            if (this == null)
                return;
            var ok = result == AICommandController.ConnectionOk;
            if (ok)
            {
                GroqKeyStore.MarkVerified();
                var welcome = FindAnyObjectByType<WelcomeGreeting>();
                if (welcome != null)
                    welcome.ShowGreeting();
            }
            SetStatusMessage(result, isError: !ok, isSet: ok);
        }

        void SelectModel(string model)
        {
            if (m_AICommands == null)
            {
                SetStatusMessage("AI controller unavailable", isError: true);
                return;
            }
            m_AICommands.SetModel(model);
            RefreshModelButtons();
            SetStatusMessage("Model: " + ShortModelName(model), isError: false, isSet: true);
        }

        void RefreshStatus()
        {
            var status = m_AICommands != null ? m_AICommands.ApiKeyStatusText : GroqKeyStore.StatusText(string.Empty);
            var hasKey = m_AICommands != null ? m_AICommands.HasApiKey : GroqKeyStore.HasKey(string.Empty);
            SetStatusMessage(status, isError: false, isSet: hasKey);
        }

        void RefreshModelButtons()
        {
            var current = m_AICommands != null ? m_AICommands.CurrentModel : string.Empty;
            for (var i = 0; i < m_ModelButtons.Count && i < AICommandController.AvailableModels.Length; i++)
                m_ModelButtons[i].Selected = AICommandController.AvailableModels[i] == current;
            if (m_HintText != null)
                m_HintText.text = string.IsNullOrEmpty(current)
                    ? "Type the key with AirKeyboard. Enter saves, Esc closes."
                    : "Model: " + current + "  |  Key stays in memory for this session; re-enter after restart.";
        }

        void SetStatusMessage(string message, bool isError, bool isSet = false)
        {
            if (m_StatusText == null)
                return;
            var shown = message ?? string.Empty;
            var rtl = ArabicText.ContainsArabic(shown);
            m_StatusText.isRightToLeftText = rtl;
            m_StatusText.alignment = rtl ? TextAlignmentOptions.Right : TextAlignmentOptions.Center;
            m_StatusText.text = rtl ? ArabicText.Shape(shown) : shown;
            m_StatusText.color = isError ? M3Theme.Error : (isSet ? k_OkColor : M3Theme.OnSurfaceVariant);
        }

        void HandleKeyboardCommand(string command)
        {
            if (!m_IsVisible || string.IsNullOrEmpty(command))
                return;
            if (command.StartsWith("KEY_COMBO ", StringComparison.Ordinal))
                return;
            switch (command)
            {
                case "KEY SPACE":
                    InsertCharacter(' ');
                    break;
                case "KEY BACKSPACE":
                    DeleteLastCharacter();
                    break;
                case "KEY ENTER":
                    SaveCurrentKey();
                    break;
                case "KEY ESC":
                    SetVisible(false);
                    break;
            }
        }

        void HandleKeyPressed(char character)
        {
            if (!m_IsVisible)
                return;
            if (!char.IsControl(character))
                InsertCharacter(character);
        }

        void InsertUnderscore() => InsertCharacter('_');

        void InsertCharacter(char character)
        {
            if (m_Input == null)
                return;
            var current = m_Input.text ?? string.Empty;
            if (m_Input.characterLimit > 0 && current.Length >= m_Input.characterLimit)
                return;
            m_Input.text = current + character;
        }

        void DeleteLastCharacter()
        {
            if (m_Input == null)
                return;
            var current = m_Input.text ?? string.Empty;
            if (current.Length == 0)
                return;
            m_Input.text = current.Substring(0, current.Length - 1);
        }

        void PositionRelativeToHead()
        {
            if (m_Head == null || m_Surface == null)
                return;
            var flatForward = Vector3.ProjectOnPlane(m_Head.forward, Vector3.up);
            if (flatForward.sqrMagnitude < 1e-4f)
                flatForward = Vector3.forward;
            flatForward.Normalize();
            var offset = SpatialStability.ClampHeadOffset(new Vector3(m_HeadOffset.x, m_HeadOffset.y, m_Distance));
            var clearYaw = WindowRegistry.FindClearYaw(WindowRegistry.KeyPanelId, m_Head, offset, m_Distance,
                k_CanvasSize.x, k_CanvasSize.y);
            var yawRotation = Quaternion.LookRotation(flatForward, Vector3.up) * Quaternion.Euler(0f, clearYaw, 0f);
            var position = m_Head.position + yawRotation * offset;
            m_Surface.SetPositionAndRotation(position, yawRotation);
        }
    }
}
