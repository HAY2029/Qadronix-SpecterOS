using System;
using System.Collections;
using System.Text;
using System.Threading.Tasks;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Vision AI: on request only (a visual keyword after Whisper, or the HUD's eye button) it takes
    /// one snapshot of the active screen, shrinks it to at most 1024 px wide with the aspect kept,
    /// encodes it as JPEG (75%, stepping down to 60%/50% or 768 px until it fits 500 KB) and asks
    /// the Groq vision model from VisionSettings with the existing Groq key. The HUD shows the
    /// immediate states "ألتقط الشاشة..." -> "أفكر" -> "تم", and the answer is shown on a floating
    /// Material card (Arabic shaped + RTL) with a Close button. When the reply carries a supported
    /// app command (open/close/enlarge/shrink), it runs through LocalVoiceCommands (the existing
    /// local command path); otherwise only the explanation or translation is shown.
    /// Privacy: the capture is refused while the Groq key panel is open. The image, its base64 and
    /// the key are never logged; only stage timings and image size go to the session log. Logs [Vision].
    /// Lives in the Core scene on the air-input root, created by CoreServices.
    /// </summary>
    public class VisionAssistant : MonoBehaviour
    {
        public const string StatusCapturing = "ألتقط الشاشة...";
        public const string ErrorPrefix = "خطأ الرؤية: ";
        public const string ManualQuestion =
            "ماذا ترى في الشاشة؟ صف ما يظهر فيها بإيجاز، ونبّهني إن كان فيها خطأ أو نص يحتاج ترجمة أو شرحاً.";
        const float k_TimeoutSeconds = 45f;
        const float k_CardDistance = 1.15f;
        const float k_CardPitch = -3f;
        const float k_FollowDeadZone = 25f;
        static readonly Vector2 k_CardSize = new(640f, 300f);

        static VisionAssistant s_Instance;

        [SerializeField] AICommandController m_AI;
        [SerializeField] GroqKeyPanel m_KeyPanel;
        [SerializeField] SpecterWindowHud m_Hud;
        StereoRig m_Rig;
        Transform m_Head;

        RectTransform m_Card;
        TMP_Text m_CardBody;
        bool m_Built;
        float m_CardYaw;
        bool m_Following;
        float m_YawSpeed;
        bool m_Busy;

        public bool IsBusy => m_Busy;
        public bool IsCardVisible => m_Card != null && m_Card.gameObject.activeSelf;
        public static VisionAssistant Instance => s_Instance;

        /// <summary>The HUD eye button: asks the vision assistant about the screen right now.</summary>
        public static bool AskManual()
        {
            if (s_Instance == null)
                return false;
            s_Instance.RequestManual();
            return true;
        }

        /// <summary>Hooks the assistant up. Called by CoreServices after its three collaborators exist.</summary>
        public void Bind(AICommandController ai, GroqKeyPanel keyPanel, SpecterWindowHud hud)
        {
            m_AI = ai;
            m_KeyPanel = keyPanel;
            m_Hud = hud;
            ResolveReferences();
        }

        void Awake()
        {
            s_Instance = this;
            SessionLog.KeepTag("[Vision]");
            ResolveReferences();
            BuildCard();
            if (m_Card != null)
                m_Card.gameObject.SetActive(false);
            AICommandController.VisionRequested = TryAskAsync;
        }

        void OnDestroy()
        {
            if (s_Instance == this)
            {
                s_Instance = null;
                AICommandController.VisionRequested = null;
            }
        }

        void ResolveReferences()
        {
            if (m_AI == null)
                m_AI = FindAnyObjectByType<AICommandController>();
            if (m_KeyPanel == null)
                m_KeyPanel = FindAnyObjectByType<GroqKeyPanel>();
            if (m_Hud == null)
                m_Hud = FindAnyObjectByType<SpecterWindowHud>();
            if (m_Rig == null)
                m_Rig = FindAnyObjectByType<StereoRig>();
            if (m_Head == null)
            {
                var fusion = FindAnyObjectByType<HeadPoseFusion>();
                if (fusion != null)
                    m_Head = fusion.transform;
            }
        }

        void Update()
        {
            if (m_Card == null || !m_Card.gameObject.activeSelf || m_Head == null)
                return;
            m_CardYaw = SettingsSummoner.FollowYaw(m_CardYaw, HeadYaw(), k_FollowDeadZone, ref m_Following,
                ref m_YawSpeed, Time.unscaledDeltaTime);
            PlaceCard();
        }

        // Called by AICommandController.ProcessCommandAsync after Whisper when vision is enabled and
        // the text asks about the screen. Returns StatusDone ("تم") on success, or ErrorPrefix + reason.
        async Task<string> TryAskAsync(string question)
        {
            if (m_Busy)
                return ErrorPrefix + "طلب بصري آخر قيد التنفيذ";
            return await RunAsync(question);
        }

        void RequestManual()
        {
            if (m_Busy)
            {
                ReportStatus(ErrorPrefix + "انتظر انتهاء الطلب الحالي");
                ShowCard(ErrorPrefix + "انتظر انتهاء الطلب الحالي");
                return;
            }
            _ = RunAsync(ManualQuestion);
        }

        async Task<string> RunAsync(string question)
        {
            ResolveReferences();
            var enabled = VisionSettings.Enabled;
            var keyPanelOpen = m_KeyPanel != null && m_KeyPanel.IsVisible;
            var hasKey = m_AI != null && m_AI.HasApiKey;
            if (!VisionPolicy.CanCapture(enabled, keyPanelOpen, hasKey, out var reason))
            {
                Debug.Log("[Vision] Capture blocked: " + (keyPanelOpen ? "key panel open" : enabled ? "no key" : "disabled"));
                ReportStatus(ErrorPrefix + reason);
                ShowCard(reason);
                return ErrorPrefix + reason;
            }

            var key = m_AI != null ? m_AI.ResolveApiKey() : GroqKeyStore.ResolveKey(string.Empty);
            if (string.IsNullOrWhiteSpace(key))
            {
                ReportStatus(ErrorPrefix + VisionPolicy.NoKeyReason);
                ShowCard(VisionPolicy.NoKeyReason);
                return ErrorPrefix + VisionPolicy.NoKeyReason;
            }

            m_Busy = true;
            CaptureResult shot = default;
            var modelMs = 0f;
            try
            {
                ReportStatus(StatusCapturing);
                ShowCard(StatusCapturing);
                shot = await CaptureJpegAsync();
                if (shot.Jpeg == null || shot.Jpeg.Length == 0)
                {
                    LogTimings(shot.CaptureMs, shot.CompressMs, 0f);
                    const string failed = "تعذر التقاط الشاشة أو ضغطها";
                    ReportStatus(ErrorPrefix + failed);
                    ShowCard(failed);
                    return ErrorPrefix + failed;
                }
                Debug.Log(VisionLog.FormatImageLog(shot.Width, shot.Height, shot.Jpeg.Length));

                ReportStatus(AICommandController.StatusThinking);
                ShowCard(AICommandController.StatusThinking);
                var body = VisionRequest.BuildJson(VisionSettings.Model, question, Convert.ToBase64String(shot.Jpeg));
                var modelStart = Time.realtimeSinceStartup;
                using var request = new UnityWebRequest(VisionRequest.Endpoint, "POST")
                {
                    uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)),
                    downloadHandler = new DownloadHandlerBuffer(),
                    timeout = Mathf.CeilToInt(k_TimeoutSeconds),
                };
                request.SetRequestHeader("Content-Type", "application/json");
                request.SetRequestHeader("Authorization", "Bearer " + key);
                await request.SendWebRequest();
                modelMs = ElapsedMs(modelStart);
                if (this == null)
                    return "Cancelled";
                if (request.result != UnityWebRequest.Result.Success)
                {
                    var failure = VisionResponse.DescribeFailure(request.responseCode, request.error);
                    Debug.LogWarning($"[Vision] Request failed ({request.responseCode})");
                    LogTimings(shot.CaptureMs, shot.CompressMs, modelMs);
                    ReportStatus(ErrorPrefix + failure);
                    ShowCard(failure);
                    return ErrorPrefix + failure;
                }

                var reply = VisionResponse.ParseCompletion(request.downloadHandler.text);
                LogTimings(shot.CaptureMs, shot.CompressMs, modelMs);
                if (reply == null || !reply.Ok || string.IsNullOrWhiteSpace(reply.Text))
                {
                    const string invalid = "أعاد النموذج رداً فارغاً أو غير صالح";
                    ReportStatus(ErrorPrefix + invalid);
                    ShowCard(invalid);
                    return ErrorPrefix + invalid;
                }

                var shown = reply.Text.Trim();
                // A supported app command in the reply runs through the existing local command path
                // (open/close/enlarge/shrink); anything else is only explained on the card.
                if (!string.IsNullOrWhiteSpace(reply.Command) && LocalVoiceCommands.TryParse(reply.Command, out var local))
                {
                    var outcome = m_AI != null ? m_AI.ExecuteLocalCommand(local) : "AI controller unavailable";
                    Debug.Log($"[Vision] Reply command run: {local.Action} {local.Target}");
                    shown += "\n\n✓ " + DescribeExecuted(local);
                    if (SpatialPipelineState.IsErrorStatus(outcome))
                        shown += " (" + outcome + ")";
                }
                ReportStatus(AICommandController.StatusDone);
                ShowCard(shown);
                return AICommandController.StatusDone;
            }
            catch (Exception e)
            {
                if (this == null)
                    return "Cancelled";
                Debug.LogWarning("[Vision] Request error: " + e.Message);
                LogTimings(shot.CaptureMs, shot.CompressMs, modelMs);
                const string failed = "تعذر إكمال الطلب البصري";
                ReportStatus(ErrorPrefix + failed);
                ShowCard(failed);
                return ErrorPrefix + failed;
            }
            finally
            {
                m_Busy = false;
            }
        }

        void ReportStatus(string status)
        {
            if (m_AI != null)
            {
                m_AI.ReportStatus(status);
                return;
            }
            if (m_Hud != null)
                m_Hud.SetStatusText(status, isProcessing: status == AICommandController.StatusThinking,
                    isResponse: status == AICommandController.StatusDone, isError: status.StartsWith(ErrorPrefix, StringComparison.Ordinal));
        }

        static float ElapsedMs(float startedAt) => Mathf.Max(0f, Time.realtimeSinceStartup - startedAt) * 1000f;

        static void LogTimings(float captureMs, float compressMs, float modelMs) =>
            Debug.Log(VisionLog.FormatTimingLog(captureMs, compressMs, modelMs));

        struct CaptureResult
        {
            public byte[] Jpeg;
            public int Width;
            public int Height;
            public float CaptureMs;
            public float CompressMs;
        }

        Task<CaptureResult> CaptureJpegAsync()
        {
            var tcs = new TaskCompletionSource<CaptureResult>();
            StartCoroutine(CaptureRoutine(tcs));
            return tcs.Task;
        }

        // One snapshot at the end of the frame (no frozen frames): the whole display, cropped to the
        // left eye when stereo, then the VisionImage ladder (1024 px @75% ... 768 px @50%) until the
        // JPEG fits 500 KB. Nothing is written to disk or logged besides the final size.
        IEnumerator CaptureRoutine(TaskCompletionSource<CaptureResult> tcs)
        {
            yield return new WaitForEndOfFrame();
            Texture2D full = null;
            try
            {
                if (m_Rig == null)
                    m_Rig = FindAnyObjectByType<StereoRig>();
                var captureStart = Time.realtimeSinceStartup;
                full = ScreenCapture.CaptureScreenshotAsTexture();
                var captureMs = ElapsedMs(captureStart);
                if (full == null)
                {
                    tcs.TrySetResult(default);
                    yield break;
                }
                var cropWidth = full.width;
                if (m_Rig != null && !m_Rig.IsMono && full.width >= 2)
                    cropWidth = full.width / 2;
                var compressStart = Time.realtimeSinceStartup;
                byte[] jpeg = null;
                var width = cropWidth;
                var height = full.height;
                for (var index = 0; VisionImage.StepAt(index, out var step); index++)
                {
                    var size = VisionImage.FitWidth(cropWidth, full.height, step.MaxWidth);
                    if (size.width <= 0 || size.height <= 0)
                        break;
                    jpeg = EncodeJpeg(full, cropWidth, size.width, size.height, step.Quality);
                    width = size.width;
                    height = size.height;
                    if (VisionImage.IsWithinLimit(jpeg != null ? jpeg.Length : 0))
                        break;
                    jpeg = null;
                }
                var compressMs = ElapsedMs(compressStart);
                tcs.TrySetResult(new CaptureResult
                {
                    Jpeg = jpeg,
                    Width = width,
                    Height = height,
                    CaptureMs = captureMs,
                    CompressMs = compressMs,
                });
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Vision] Capture failed: " + e.Message);
                tcs.TrySetResult(default);
            }
            finally
            {
                if (full != null)
                    Destroy(full);
            }
        }

        // Blits the left cropWidth part of source (the left eye in stereo) into a temporary texture at
        // targetWidth x targetHeight and returns its JPEG at quality (1-100).
        static byte[] EncodeJpeg(Texture2D source, int cropWidth, int targetWidth, int targetHeight, int quality)
        {
            var scale = new Vector2(Mathf.Clamp01((float)cropWidth / Mathf.Max(1, source.width)), 1f);
            var temporary = RenderTexture.GetTemporary(targetWidth, targetHeight, 0, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.sRGB);
            temporary.filterMode = FilterMode.Bilinear;
            var previous = RenderTexture.active;
            Texture2D resized = null;
            try
            {
                Graphics.Blit(source, temporary, scale, Vector2.zero);
                RenderTexture.active = temporary;
                resized = new Texture2D(targetWidth, targetHeight, TextureFormat.RGB24, false);
                resized.ReadPixels(new Rect(0f, 0f, targetWidth, targetHeight), 0, 0, false);
                resized.Apply(false, false);
                return resized.EncodeToJPG(Mathf.Clamp(quality, 1, 100));
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(temporary);
                if (resized != null)
                    Destroy(resized);
            }
        }

        static string DescribeExecuted(LocalVoiceCommand command)
        {
            switch (command.Action)
            {
                case LocalVoiceAction.Enlarge:
                    return "كُبّرت النافذة";
                case LocalVoiceAction.Shrink:
                    return "صُغّرت النافذة";
                case LocalVoiceAction.Open:
                    return command.Target switch
                    {
                        LocalVoiceTarget.Hud => "فُتحت الشاشة الرئيسية",
                        LocalVoiceTarget.Keyboard => "فُتحت لوحة المفاتيح",
                        LocalVoiceTarget.Settings => "فُتحت الإعدادات",
                        _ => "فُتح المتصفح",
                    };
                case LocalVoiceAction.Close:
                    return command.Target switch
                    {
                        LocalVoiceTarget.All => "أُغلقت كل النوافذ",
                        LocalVoiceTarget.Settings => "أُغلقت الإعدادات",
                        LocalVoiceTarget.Hud => "أُغلقت الشاشة الرئيسية",
                        LocalVoiceTarget.Keyboard => "أُغلقت لوحة المفاتيح",
                        _ => "أُغلق المتصفح",
                    };
                default:
                    return "نُفّذ الأمر";
            }
        }

        void BuildCard()
        {
            if (m_Built)
                return;
            m_Built = true;
            m_Card = M3.Canvas("Vision Answer", transform, k_CardSize, k_CardDistance, M3Theme.SurfaceContainer,
                M3Theme.k_ShapeDialog);
            m_Card.gameObject.AddComponent<GazeCanvas>();
            var border = M3.Surface("Answer Border", m_Card, Vector2.zero, k_CardSize, M3Theme.GlassBorder,
                M3Theme.k_ShapeDialog);
            GlassTheme.ApplyRing(border, M3Theme.k_ShapeDialog);
            GlassTheme.AddSoftShadow(border.rectTransform, M3Theme.k_ShapeDialog);
            var fill = M3.Surface("Answer Body", border.rectTransform, Vector2.zero,
                new Vector2(k_CardSize.x - 4f, k_CardSize.y - 4f), M3Theme.SurfaceContainer,
                M3Theme.k_ShapeDialog - 1f);
            GlassTheme.Register(fill, M3Theme.SurfaceContainer);
            var body = fill.rectTransform;

            M3.Icon("Vision Icon", body, "visibility", M3Theme.k_IconMedium, new Vector2(-286f, 118f),
                M3Theme.Primary);
            var title = M3.Text("Vision Title", body, "المساعد البصري", M3Theme.Type.TitleLarge,
                new Vector2(-170f, 118f), new Vector2(220f, 32f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            title.textWrappingMode = TextWrappingModes.NoWrap;
            M3.IconButton("Close Vision", body, "close", M3Button.Variant.Text, new Vector2(282f, 118f), HideCard, 40f);
            M3.Surface("Vision Divider", body, new Vector2(0f, 94f), new Vector2(560f, 1.5f), M3Theme.Divider, 0f);
            m_CardBody = M3.Text("Vision Answer Text", body, string.Empty, M3Theme.Type.BodyLarge,
                new Vector2(0f, -14f), new Vector2(560f, 184f), M3Theme.OnSurface, TextAlignmentOptions.Top);
            m_CardBody.maxVisibleLines = 8;
        }

        void ShowCard(string text)
        {
            if (m_Card == null)
                BuildCard();
            if (m_Card == null)
                return;
            var shown = string.IsNullOrEmpty(text) ? string.Empty : text;
            var rtl = ArabicText.ContainsArabic(shown);
            m_CardBody.isRightToLeftText = rtl;
            m_CardBody.alignment = rtl ? TextAlignmentOptions.TopRight : TextAlignmentOptions.TopLeft;
            m_CardBody.text = rtl ? ArabicText.Shape(shown) : shown;
            m_CardYaw = HeadYaw();
            m_Following = false;
            m_YawSpeed = 0f;
            PlaceCard();
            if (!m_Card.gameObject.activeSelf)
                M3Fade.Show(m_Card.gameObject);
        }

        /// <summary>The card's Close button.</summary>
        public void HideCard()
        {
            if (m_Card != null && m_Card.gameObject.activeSelf)
                M3Fade.Hide(m_Card.gameObject);
        }

        float HeadYaw()
        {
            if (m_Head == null)
                return m_CardYaw;
            var flat = Vector3.ProjectOnPlane(m_Head.forward, Vector3.up);
            return flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat.normalized).eulerAngles.y : m_CardYaw;
        }

        void PlaceCard()
        {
            if (m_Card == null || m_Head == null)
                return;
            var head = m_Head.position;
            var direction = Quaternion.Euler(-k_CardPitch, m_CardYaw, 0f) * Vector3.forward;
            m_Card.SetPositionAndRotation(head + direction * k_CardDistance, Quaternion.LookRotation(direction, Vector3.up));
        }
    }
}
