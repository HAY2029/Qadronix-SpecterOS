using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Collections;
using CardboardXR.Stereo;
using UnityEngine;
using UnityEngine.Networking;

namespace CardboardXR.Hands
{
    /// <summary>Turns natural-language requests into a small set of AR window and background actions.</summary>
    public class AICommandController : MonoBehaviour
    {
        const string k_Endpoint = "https://api.groq.com/openai/v1/chat/completions";
        const string k_SystemPrompt =
            "You are an AR command controller. Convert the user's request into one action and respond with JSON only, " +
            "with this shape: {\"action\":\"resize_window|move_window|switch_background|recenter_window|snap_window|open_remote_desktop|enable_remote_control|toggle_drag_lock|send_shortcut|unknown\",\"parameters\":{...}}. " +
            "Use resize_window with {\"factor\":number}; the factor is the desired window scale from 0.5 to 2.5. " +
            "Use move_window with {\"x\":number,\"y\":number,\"z\":number}; offsets are small world-space meters. " +
            "Use switch_background with {\"mode\":\"passthrough\"} or {\"mode\":\"virtual\"}. " +
            "The parameters object always contains factor,x,y,z,mode,shortcut,snap_position; use 0 or empty string for unused values. " +
            "Use recenter_window to place the target window directly in front of the user's current view. " +
            "Use snap_window with snap_position center,left,right,near,or far; near means move closer and far means move farther. " +
            "Use open_remote_desktop, enable_remote_control, and toggle_drag_lock without extra values. " +
            "Use send_shortcut with {\"shortcut\":\"alt+tab|win+d|ctrl+c|ctrl+v|alt+f4|esc\"}. " +
            "If the request does not clearly match an action, use unknown and an empty parameters object.";
        const int k_TimeoutSeconds = 30;
        const string k_ModelsEndpoint = "https://api.groq.com/openai/v1/models";
        const string k_ModelPrefsKey = "CardboardXR.GroqModel";
        /// <summary>Models the AI / Voice settings page offers.</summary>
        public static readonly string[] AvailableModels =
        {
            "openai/gpt-oss-20b",
            "openai/gpt-oss-120b",
            "llama-3.3-70b-versatile",
        };

        [SerializeField] string m_Model = "openai/gpt-oss-20b";
        [SerializeField] string m_TranscriptionModel = "whisper-large-v3-turbo";
        // Keep empty in source and scenes. Set at runtime in the Inspector or provide GROQ_API_KEY.
        [SerializeField] string m_ApiKey;
        [SerializeField] WindowManipulator m_Window;
        [SerializeField] BackgroundModeController m_Background;
        [SerializeField, Min(3)] int m_MaxRecordingSeconds = 15;

        const string k_TranscriptionEndpoint = "https://api.groq.com/openai/v1/audio/transcriptions";
        const float kWakeCommandMaxSeconds = 8f;
        public const float DefaultWakeCommandSilenceSeconds = 0.7f;
        // Configurable silence wait (seconds) after speech before the capture stops; tune in the
        // Inspector or with launch option wakeSilenceMs.
        [SerializeField, Range(0.3f, 2f)] float m_WakeCommandSilenceSeconds = DefaultWakeCommandSilenceSeconds;
        const int kWakeCommandFrequency = 16000;
        const int kWakeAnalysisChunk = 1600;
        AudioClip m_Recording;
        bool m_IsRecording;
        bool m_WakeCapture;
        bool m_WakeSpeechSeen;
        float m_WakeSilenceSeconds;
        float m_WakeCaptureStartedAt;
        int m_WakeReadPosition;
        float[] m_WakeChunkBuffer;
        bool m_RequestingMicrophonePermission;
        float m_RecordStartedAt;
        int m_VoiceSequence;
        public bool IsListening => m_IsRecording;
        /// <summary>True when a Groq key is available (environment, saved on device, Inspector or build). The key itself is never exposed.</summary>
        public bool HasApiKey => GroqKeyStore.HasKey(m_ApiKey);
        public GroqKeyStore.KeySource ApiKeySource => GroqKeyStore.ResolveSource(m_ApiKey);
        public string ApiKeyStatusText => GroqKeyStore.StatusText(m_ApiKey);

        public const string ConnectionOk = "Connection OK";
        public const string ConnectionNoKey = "المفتاح غير مضبوط";

        // Immediate voice states shown on the HUD.
        public const string StatusListening = "أسمعك";
        public const string StatusThinking = "أفكر";
        public const string StatusDone = "تم";

        /// <summary>Silence wait in seconds after speech before a wake command stops recording (default 0.7 s).</summary>
        public float WakeCommandSilenceSeconds
        {
            get => Mathf.Clamp(m_WakeCommandSilenceSeconds, 0.3f, 2f);
            set => m_WakeCommandSilenceSeconds = Mathf.Clamp(value, 0.3f, 2f);
        }

        /// <summary>The model chosen in the AI / Voice settings page, or the Inspector default.</summary>
        public string CurrentModel
        {
            get
            {
                var saved = PlayerPrefs.GetString(k_ModelPrefsKey, string.Empty);
                if (!string.IsNullOrWhiteSpace(saved))
                    return saved;
                return string.IsNullOrWhiteSpace(m_Model) ? AvailableModels[0] : m_Model;
            }
        }

        /// <summary>Stores the chosen model in PlayerPrefs for the next request.</summary>
        public void SetModel(string model)
        {
            if (string.IsNullOrWhiteSpace(model))
                return;
            PlayerPrefs.SetString(k_ModelPrefsKey, model.Trim());
            PlayerPrefs.Save();
            Debug.Log("[AI] Model set to " + model.Trim());
        }

        /// <summary>
        /// Checks the key and the network with a small GET request to the models endpoint. The key is
        /// never returned, logged or shown.
        /// </summary>
        public async Task<string> TestConnectionAsync()
        {
            var key = GroqKeyStore.ResolveKey(m_ApiKey);
            if (string.IsNullOrWhiteSpace(key))
                return ConnectionNoKey;
            try
            {
                using var request = UnityWebRequest.Get(k_ModelsEndpoint);
                request.timeout = 10;
                request.SetRequestHeader("Authorization", $"Bearer {key}");
                await request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[AI] Connection test failed ({request.responseCode}): {request.error}");
                    return DescribeConnectionFailure(request.responseCode, request.error);
                }
                Debug.Log("[AI] Connection test OK");
                return ConnectionOk;
            }
            catch (Exception)
            {
                Debug.LogWarning("[AI] Connection test error");
                return "تعذر إكمال اختبار الاتصال";
            }
        }

        /// <summary>Explains why Test Connection failed without showing or logging the key. Pure.</summary>
        public static string DescribeConnectionFailure(long responseCode, string error)
        {
            if (responseCode == 401 || responseCode == 403)
                return $"المفتاح غير صالح (HTTP {responseCode})";
            if (responseCode == 429)
                return "تم تجاوز حد الطلبات (HTTP 429)";
            if (responseCode >= 500)
                return $"خطأ في خادم Groq (HTTP {responseCode})";
            if (responseCode > 0)
                return $"فشل الاتصال (HTTP {responseCode})";
            if (!string.IsNullOrWhiteSpace(error) &&
                error.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0)
                return "انتهت مهلة الاتصال";
            return "تعذر الاتصال بالشبكة";
        }

        /// <summary>Saves the Groq API key on the device in PlayerPrefs. Not encrypted; see GroqKeyStore. Never logs the key.</summary>
        public void SetApiKey(string key)
        {
            GroqKeyStore.Save(key);
            Debug.Log(string.IsNullOrWhiteSpace(key) ? "[AI] Groq API key cleared" : "[AI] Groq API key saved");
        }

        public void ClearApiKey()
        {
            GroqKeyStore.Clear();
            Debug.Log("[AI] Groq API key cleared");
        }
        public string Status { get; private set; } = "Ready";
        public event Action<string> StatusChanged;
        public static Func<bool> OpenRemoteDesktop;
        /// <summary>Set by VisionAssistant: runs a visual request ("ماذا ترى", "اشرح", "ترجم"...)
        /// and returns its status (StatusDone on success or ErrorPrefix + reason).</summary>
        public static Func<string, Task<string>> VisionRequested;

        void Awake()
        {
            if (m_Window == null)
                m_Window = WindowRegistry.PrimaryManipulator;
            if (m_Background == null)
                m_Background = FindAnyObjectByType<BackgroundModeController>();
            var wakeSilenceMs = LaunchOptions.GetInt("wakeSilenceMs", 0);
            if (wakeSilenceMs > 0)
                m_WakeCommandSilenceSeconds = Mathf.Clamp(wakeSilenceMs / 1000f, 0.3f, 2f);
            SessionLog.KeepTag("[AI]");
        }

        public Task<string> ProcessCommand(string userText) => ProcessCommandAsync(userText, 0f, 0f);

        async Task<string> ProcessCommandAsync(string userText, float recordingMs, float whisperMs)
        {
            SessionLog.KeepTag("[AI]");
            var text = userText ?? string.Empty;
            // Never write the spoken words to the log: only that a command arrived and its length.
            Debug.Log($"[AI] Command received ({text.Length} chars)");
            if (string.IsNullOrWhiteSpace(text))
            {
                LogStageTimings(recordingMs, whisperMs, 0f, 0f);
                return Result("Command is empty");
            }

            // Vision AI: on request only, when enabled: a visual question captures the screen once
            // and asks the vision model (VisionAssistant). The image is never logged.
            if (VisionSettings.Enabled && VisionIntent.IsVisual(text) && VisionRequested != null)
            {
                var visionResult = await VisionRequested(text);
                if (!string.IsNullOrEmpty(visionResult))
                    return visionResult;
            }

            // Simple open/close/enlarge/shrink commands run on the device right after Whisper; they do
            // not wait for the LLM model.
            if (LocalVoiceCommands.TryParse(text, out var local))
            {
                var localStart = Time.realtimeSinceStartup;
                var localResult = ExecuteLocal(local);
                LogStageTimings(recordingMs, whisperMs, 0f, ElapsedMs(localStart));
                return localResult;
            }

            var modelStart = Time.realtimeSinceStartup;
            var modelMs = 0f;
            try
            {
                var apiKey = GroqKeyStore.ResolveKey(m_ApiKey);
                if (string.IsNullOrWhiteSpace(apiKey))
                    apiKey = m_ApiKey;
                if (string.IsNullOrWhiteSpace(apiKey))
                {
                    LogStageTimings(recordingMs, whisperMs, 0f, 0f);
                    return Result("Cannot process command: Groq API key is missing. Open Dock > Quick > AI Key to enter it.");
                }

                var payload = new ChatRequest
                {
                    model = CurrentModel,
                    messages = new[]
                    {
                        new ChatMessage { role = "system", content = k_SystemPrompt },
                        new ChatMessage { role = "user", content = text },
                    },
                    response_format = StrictCommandFormat(),
                };
                var body = System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(payload));
                using var request = new UnityWebRequest(k_Endpoint, "POST")
                {
                    uploadHandler = new UploadHandlerRaw(body),
                    downloadHandler = new DownloadHandlerBuffer(),
                    timeout = k_TimeoutSeconds,
                };
                request.SetRequestHeader("Content-Type", "application/json");
                request.SetRequestHeader("Authorization", $"Bearer {apiKey}");
                await request.SendWebRequest();
                modelMs = ElapsedMs(modelStart);

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[AI] Groq request failed ({request.responseCode}): {request.error}");
                    LogStageTimings(recordingMs, whisperMs, modelMs, 0f);
                    return Result("Groq request failed; check the network and API configuration");
                }

                var completion = JsonUtility.FromJson<CompletionResponse>(request.downloadHandler.text);
                if (completion?.choices == null || completion.choices.Length == 0 || completion.choices[0].message == null ||
                    string.IsNullOrWhiteSpace(completion.choices[0].message.content))
                {
                    LogStageTimings(recordingMs, whisperMs, modelMs, 0f);
                    return Result("Groq returned an empty or invalid completion");
                }

                var command = JsonUtility.FromJson<CommandDecision>(completion.choices[0].message.content);
                if (command == null || string.IsNullOrWhiteSpace(command.action))
                {
                    LogStageTimings(recordingMs, whisperMs, modelMs, 0f);
                    return Result("Groq returned invalid command JSON");
                }
                var executeStart = Time.realtimeSinceStartup;
                var result = Execute(command);
                LogStageTimings(recordingMs, whisperMs, modelMs, ElapsedMs(executeStart));
                return result;
            }
            catch (Exception e)
            {
                if (modelMs <= 0f)
                    modelMs = ElapsedMs(modelStart);
                Debug.LogWarning($"[AI] Command failed: {e.Message}");
                LogStageTimings(recordingMs, whisperMs, modelMs, 0f);
                return Result("Command could not be processed; check the AI log for details");
            }
        }

        /// <summary>Stage timings log line: recording, Whisper, model, execution. Never includes speech text.</summary>
        public static string FormatTimingLog(float recordingMs, float whisperMs, float modelMs, float executionMs) =>
            $"[AI] Timing recording={Mathf.RoundToInt(Mathf.Max(0f, recordingMs))}ms whisper={Mathf.RoundToInt(Mathf.Max(0f, whisperMs))}ms model={Mathf.RoundToInt(Mathf.Max(0f, modelMs))}ms execution={Mathf.RoundToInt(Mathf.Max(0f, executionMs))}ms";

        static void LogStageTimings(float recordingMs, float whisperMs, float modelMs, float executionMs)
        {
            Debug.Log(FormatTimingLog(recordingMs, whisperMs, modelMs, executionMs));
        }

        static float ElapsedMs(float startedAt) => Mathf.Max(0f, Time.realtimeSinceStartup - startedAt) * 1000f;

        string ExecuteLocal(LocalVoiceCommand command)
        {
            switch (command.Action)
            {
                case LocalVoiceAction.Enlarge:
                case LocalVoiceAction.Shrink:
                    if (m_Window == null)
                        m_Window = WindowRegistry.PrimaryManipulator;
                    if (m_Window == null)
                        return Result("Resize requested, but no WindowManipulator is available");
                    m_Window.ResizeBy(command.Action == LocalVoiceAction.Enlarge ? 1.25f : 0.8f);
                    return Result(command.Action == LocalVoiceAction.Enlarge
                        ? "Window enlarged locally" : "Window shrunk locally");

                case LocalVoiceAction.Open:
                    return OpenLocal(command.Target);

                case LocalVoiceAction.Close:
                    return CloseLocal(command.Target);

                default:
                    return Result("Command not understood: local");
            }
        }

        string OpenLocal(LocalVoiceTarget target)
        {
            if (target == LocalVoiceTarget.Settings)
            {
                SettingsPanelHub.Open();
                return Result("Settings opened locally");
            }
            var id = target switch
            {
                LocalVoiceTarget.Hud => WindowRegistry.HudId,
                LocalVoiceTarget.Keyboard => WindowRegistry.KeyboardId,
                _ => WindowRegistry.BrowserId,
            };
            if (!WindowDeck.TryGet(id, out var entry))
                return Result($"Open requested, but {target} window is not available");
            WindowDeck.Open(id);
            return Result($"Opened {entry.Title} locally");
        }

        string CloseLocal(LocalVoiceTarget target)
        {
            if (target == LocalVoiceTarget.All)
            {
                WindowDeck.CloseAll();
                return Result("Closed all windows locally");
            }
            if (target == LocalVoiceTarget.Settings)
            {
                var settings = FindAnyObjectByType<SettingsSummoner>();
                if (settings == null)
                    return Result("Close requested, but Settings window is not available");
                settings.Close();
                return Result("Closed Settings locally");
            }
            if (target == LocalVoiceTarget.Default)
            {
                if (WindowDeck.IsOpen(WindowRegistry.BrowserId))
                    target = LocalVoiceTarget.Browser;
                else if (WindowDeck.IsOpen(WindowRegistry.HudId))
                    target = LocalVoiceTarget.Hud;
                else
                    return Result("Close requested, but no window is open");
            }
            var id = target switch
            {
                LocalVoiceTarget.Browser => WindowRegistry.BrowserId,
                LocalVoiceTarget.Hud => WindowRegistry.HudId,
                LocalVoiceTarget.Keyboard => WindowRegistry.KeyboardId,
                _ => null,
            };
            if (id == null || !WindowDeck.TryGet(id, out var entry))
                return Result($"Close requested, but {target} window is not available");
            entry.Hide?.Invoke();
            return Result($"Closed {entry.Title} locally");
        }

        string Execute(CommandDecision command)
        {
            var parameters = command.parameters ?? new CommandParameters();
            switch (command.action.Trim().ToLowerInvariant())
            {
                case "resize_window":
                    if (m_Window == null)
                        m_Window = WindowRegistry.PrimaryManipulator;
                    if (m_Window == null)
                        return Result("Resize requested, but no WindowManipulator is available");
                    if (parameters.factor <= 0f || float.IsNaN(parameters.factor) || float.IsInfinity(parameters.factor))
                        return Result("Resize requested with an invalid scale factor");
                    m_Window.Resize(parameters.factor);
                    return Result($"Window resize applied for factor {parameters.factor:F2}");

                case "move_window":
                    if (m_Window == null)
                        m_Window = WindowRegistry.PrimaryManipulator;
                    if (m_Window == null)
                        return Result("Move requested, but no WindowManipulator is available");
                    var offset = new Vector3(parameters.x, parameters.y, parameters.z);
                    if (!IsFinite(offset))
                        return Result("Move requested with an invalid offset");
                    if (offset.sqrMagnitude > 0.75f * 0.75f)
                        return Result("Move requested with an offset larger than 0.75 m");
                    m_Window.MoveBy(offset);
                    return Result($"Window moved by {offset}");

                case "recenter_window":
                    if (m_Window == null)
                        m_Window = WindowRegistry.PrimaryManipulator;
                    if (m_Window == null)
                        return Result("Recenter requested, but no WindowManipulator is available");
                    m_Window.RecenterInFrontOfUser();
                    return Result("Window recentered in front of you");

                case "snap_window":
                    if (m_Window == null)
                        m_Window = WindowRegistry.PrimaryManipulator;
                    if (m_Window == null)
                        return Result("Snap requested, but no WindowManipulator is available");
                    if (!Enum.TryParse(parameters.snap_position, true, out WindowSnapPosition snapPosition) ||
                        !Enum.IsDefined(typeof(WindowSnapPosition), snapPosition))
                        return Result("Snap position must be center, left, right, near, or far");
                    m_Window.SnapTo(snapPosition);
                    return Result($"Window snapping to {snapPosition}");

                case "switch_background":
                    if (m_Background == null)
                        return Result("Background switch requested, but no BackgroundModeController is available");
                    if (string.Equals(parameters.mode, "passthrough", StringComparison.OrdinalIgnoreCase))
                        m_Background.SetMode(BackgroundMode.Passthrough);
                    else if (string.Equals(parameters.mode, "virtual", StringComparison.OrdinalIgnoreCase))
                        m_Background.SetMode(BackgroundMode.Virtual);
                    else
                        return Result("Background switch requested with an unknown mode");
                    return Result($"Background switched to {parameters.mode}");

                case "open_remote_desktop":
                    return Result(OpenRemoteDesktop != null && OpenRemoteDesktop()
                        ? "Opening RemoteDesktop" : "RemoteDesktop is not available in the demo catalog");

                case "enable_remote_control":
                    if (!InputHub.RemoteControlRegistered && (OpenRemoteDesktop == null || !OpenRemoteDesktop()))
                        return Result("RemoteDesktop is not available");
                    InputHub.RequestRemoteControl(true);
                    return Result(InputHub.RemoteControlRegistered
                        ? "Remote control enabled" : "Opening RemoteDesktop; control will enable when ready");

                case "toggle_drag_lock":
                    if (!InputHub.RemoteControlRegistered)
                        return Result("Open RemoteDesktop before toggling Drag Lock");
                    return Result(InputHub.RequestDragLock() ? "Drag Lock toggled" : "Enable remote control first");

                case "send_shortcut":
                    var shortcut = (parameters.shortcut ?? "").Trim().ToLowerInvariant();
                    if (shortcut != "esc" && shortcut != "alt+tab" && shortcut != "win+d" && shortcut != "ctrl+c" &&
                        shortcut != "ctrl+v" && shortcut != "alt+f4")
                        return Result("Shortcut is not in the allowed list");
                    var protocolCommand = shortcut == "esc" ? "KEY esc" : "KEY_COMBO " + shortcut;
                    return Result(InputHub.SendRemoteCommand(protocolCommand)
                        ? $"Sent shortcut {shortcut}" : "Open RemoteDesktop and enable remote control first");

                default:
                    return Result($"Command not understood: {command.action}");
            }
        }

        static string Result(string message)
        {
            Debug.Log($"[AI] {message}");
            return message;
        }

        /// <summary>Shows a short status on the HUD (the vision assistant's immediate states).</summary>
        public string ReportStatus(string status) => SetStatus(status);

        /// <summary>Runs a parsed local command through the existing on-device path (used by vision replies).</summary>
        public string ExecuteLocalCommand(LocalVoiceCommand command) => ExecuteLocal(command);

        /// <summary>The active Groq key for an in-app request. Never log the returned value.</summary>
        internal string ResolveApiKey() => GroqKeyStore.ResolveKey(m_ApiKey);

        public void ToggleListening()
        {
            if (m_IsRecording)
                _ = StopAndTranscribe();
            else
                StartListening();
        }

        public void StartListening()
        {
            if (m_IsRecording)
                return;
            m_VoiceSequence++;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Application.HasUserAuthorization(UserAuthorization.Microphone))
            {
                if (!m_RequestingMicrophonePermission)
                    StartCoroutine(RequestMicrophonePermission());
                SetStatus("Microphone permission");
                return;
            }
#endif
            if (Microphone.devices == null || Microphone.devices.Length == 0)
            {
                SetStatus("No microphone");
                return;
            }
            try
            {
                WakeWordListener.NotifyMicrophoneRequested();
                m_WakeCapture = false;
                m_Recording = Microphone.Start(null, false, Mathf.Clamp(m_MaxRecordingSeconds, 3, 60), 16000);
                if (m_Recording == null)
                {
                    SetStatus("Microphone unavailable");
                    return;
                }
                m_IsRecording = true;
                m_RecordStartedAt = Time.realtimeSinceStartup;
                SetStatus(StatusListening);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AI] Microphone start failed: " + e.Message);
                SetStatus("Microphone unavailable");
            }
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        IEnumerator RequestMicrophonePermission()
        {
            m_RequestingMicrophonePermission = true;
            yield return Application.RequestUserAuthorization(UserAuthorization.Microphone);
            m_RequestingMicrophonePermission = false;
            if (Application.HasUserAuthorization(UserAuthorization.Microphone))
                StartListening();
            else
                SetStatus("Microphone permission denied");
        }
#endif

        /// <summary>Stops an active recording or ignores an in-flight voice transcription without executing it.</summary>
        public void CancelListening()
        {
            m_VoiceSequence++;
            m_WakeCapture = false;
            if (m_IsRecording)
            {
                var clip = m_Recording;
                Microphone.End(null);
                m_IsRecording = false;
                m_Recording = null;
                if (clip != null)
                    Destroy(clip);
            }
            SetStatus("Cancelled");
        }

        public async Task<string> StopAndTranscribe()
        {
            if (!m_IsRecording || m_Recording == null)
                return SetStatus("Not listening");
            m_WakeCapture = false;
            var sequence = m_VoiceSequence;
            var clip = m_Recording;
            var frames = Mathf.Clamp(Microphone.GetPosition(null), 0, clip.samples);
            var recordingMs = m_RecordStartedAt > 0f ? ElapsedMs(m_RecordStartedAt) : 0f;
            m_RecordStartedAt = 0f;
            Microphone.End(null);
            m_IsRecording = false;
            m_Recording = null;
            if (frames < 1600)
            {
                Destroy(clip);
                return SetStatus("No speech recorded");
            }

            var whisperStart = Time.realtimeSinceStartup;
            try
            {
                SetStatus(StatusThinking);
                var samples = new float[clip.samples * clip.channels];
                clip.GetData(samples, 0);
                var wav = EncodeWav(samples, frames, clip.channels, clip.frequency);
                Destroy(clip);
                clip = null;
                var key = GroqKeyStore.ResolveKey(m_ApiKey);
                if (string.IsNullOrWhiteSpace(key)) key = m_ApiKey;
                if (string.IsNullOrWhiteSpace(key))
                {
                    LogStageTimings(recordingMs, ElapsedMs(whisperStart), 0f, 0f);
                    return SetStatus("Groq key missing. Open Dock > Quick > AI Key to enter it.");
                }

                var form = new WWWForm();
                form.AddField("model", string.IsNullOrWhiteSpace(m_TranscriptionModel) ? "whisper-large-v3-turbo" : m_TranscriptionModel);
                form.AddField("response_format", "json");
                form.AddBinaryData("file", wav, "command.wav", "audio/wav");
                using var request = UnityWebRequest.Post(k_TranscriptionEndpoint, form);
                request.timeout = k_TimeoutSeconds;
                request.SetRequestHeader("Authorization", $"Bearer {key}");
                await request.SendWebRequest();
                var whisperMs = ElapsedMs(whisperStart);
                if (this == null || sequence != m_VoiceSequence)
                    return "Cancelled";
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[AI] Transcription failed ({request.responseCode}): {request.error}");
                    LogStageTimings(recordingMs, whisperMs, 0f, 0f);
                    return SetStatus("Transcription failed");
                }
                var transcription = JsonUtility.FromJson<TranscriptionResponse>(request.downloadHandler.text);
                if (transcription == null || string.IsNullOrWhiteSpace(transcription.text))
                {
                    LogStageTimings(recordingMs, whisperMs, 0f, 0f);
                    return SetStatus("No speech recognized");
                }
                // Speech text is never logged. Local simple commands skip the model and finish now.
                var result = await ProcessCommandAsync(transcription.text, recordingMs, whisperMs);
                if (this == null || sequence != m_VoiceSequence)
                    return "Cancelled";
                return SetStatus(SpatialPipelineState.IsErrorStatus(result) ? result : StatusDone);
            }
            catch (Exception e)
            {
                if (this == null || sequence != m_VoiceSequence)
                    return "Cancelled";
                Debug.LogWarning("[AI] Voice command failed: " + e.Message);
                return SetStatus("Voice command failed");
            }
            finally
            {
                if (clip != null) Destroy(clip);
            }
        }

        // While a wake-word command is recording: reads new microphone samples and stops at the
        // configured silence wait after speech started (default 0.7 s), or at 8 s.
        void Update()
        {
            if (!m_WakeCapture || !m_IsRecording || m_Recording == null)
                return;
            var position = Microphone.GetPosition(null);
            if (position < m_WakeReadPosition)
                return;
            var available = position - m_WakeReadPosition;
            if (available > 0)
            {
                if (m_WakeChunkBuffer == null)
                    m_WakeChunkBuffer = new float[kWakeAnalysisChunk];
                while (available > 0 && m_WakeCapture)
                {
                    var count = Mathf.Min(available, kWakeAnalysisChunk);
                    m_Recording.GetData(m_WakeChunkBuffer, m_WakeReadPosition);
                    m_WakeReadPosition += count;
                    available -= count;
                    var rms = WakeWordVad.Rms(m_WakeChunkBuffer, 0, count);
                    if (rms >= WakeWordVad.SpeechRms)
                    {
                        m_WakeSpeechSeen = true;
                        m_WakeSilenceSeconds = 0f;
                    }
                    else if (m_WakeSpeechSeen && rms <= WakeWordVad.SilenceRms)
                    {
                        m_WakeSilenceSeconds += count / (float)kWakeCommandFrequency;
                    }
                    if (m_WakeSpeechSeen && m_WakeSilenceSeconds >= WakeCommandSilenceSeconds)
                    {
                        _ = StopAndTranscribeWakeAsync();
                        return;
                    }
                }
            }
            if (Time.unscaledTime - m_WakeCaptureStartedAt >= kWakeCommandMaxSeconds)
                _ = StopAndTranscribeWakeAsync();
        }

        /// <summary>Starts recording a command after the wake word: until the configured silence wait
        /// (default 0.7 s) after speech, or 8 s at most. The HUD shows the listening state and its Cancel button stops it.</summary>
        public void BeginWakeCommand()
        {
            if (m_IsRecording)
                return;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Application.HasUserAuthorization(UserAuthorization.Microphone))
            {
                if (!m_RequestingMicrophonePermission)
                    StartCoroutine(RequestMicrophonePermission());
                SetStatus("Microphone permission");
                return;
            }
#endif
            if (Microphone.devices == null || Microphone.devices.Length == 0)
            {
                SetStatus("No microphone");
                return;
            }
            try
            {
                WakeWordListener.NotifyMicrophoneRequested();
                m_VoiceSequence++;
                m_Recording = Microphone.Start(null, false, Mathf.CeilToInt(kWakeCommandMaxSeconds) + 1,
                    kWakeCommandFrequency);
                if (m_Recording == null)
                {
                    SetStatus("Microphone unavailable");
                    return;
                }
                m_IsRecording = true;
                m_WakeCapture = true;
                m_WakeSpeechSeen = false;
                m_WakeSilenceSeconds = 0f;
                m_WakeCaptureStartedAt = Time.unscaledTime;
                m_WakeReadPosition = 0;
                m_RecordStartedAt = Time.realtimeSinceStartup;
                SetStatus(StatusListening);
            }
            catch (Exception e)
            {
                m_WakeCapture = false;
                Debug.LogWarning("[AI] Microphone start failed: " + e.Message);
                SetStatus("Microphone unavailable");
            }
        }

        // Transcribes the wake command's clip: cancel words stop it without running a command; any
        // other words go through the existing ProcessCommand. Speech text is never logged.
        async Task<string> StopAndTranscribeWakeAsync()
        {
            if (!m_IsRecording || m_Recording == null)
                return "Not listening";
            m_WakeCapture = false;
            var sequence = m_VoiceSequence;
            var clip = m_Recording;
            var frames = Mathf.Clamp(Microphone.GetPosition(null), 0, clip.samples);
            var recordingMs = m_RecordStartedAt > 0f ? ElapsedMs(m_RecordStartedAt) : 0f;
            m_RecordStartedAt = 0f;
            Microphone.End(null);
            m_IsRecording = false;
            m_Recording = null;
            if (frames < 1600)
            {
                Destroy(clip);
                return SetStatus("No speech recorded");
            }
            var whisperStart = Time.realtimeSinceStartup;
            try
            {
                SetStatus(StatusThinking);
                var samples = new float[clip.samples * clip.channels];
                clip.GetData(samples, 0);
                var wav = EncodeWav(samples, frames, clip.channels, clip.frequency);
                Destroy(clip);
                clip = null;
                var key = GroqKeyStore.ResolveKey(m_ApiKey);
                if (string.IsNullOrWhiteSpace(key))
                    key = m_ApiKey;
                if (string.IsNullOrWhiteSpace(key))
                {
                    LogStageTimings(recordingMs, ElapsedMs(whisperStart), 0f, 0f);
                    return SetStatus("Groq key missing. Open Dock > Quick > AI Key to enter it.");
                }
                using var request = BuildTranscriptionRequest(wav, key);
                await request.SendWebRequest();
                var whisperMs = ElapsedMs(whisperStart);
                if (this == null || sequence != m_VoiceSequence)
                    return "Cancelled";
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[AI] Wake command transcription failed ({request.responseCode})");
                    LogStageTimings(recordingMs, whisperMs, 0f, 0f);
                    return SetStatus("Transcription failed");
                }
                var transcription = JsonUtility.FromJson<TranscriptionResponse>(request.downloadHandler.text);
                if (transcription == null || string.IsNullOrWhiteSpace(transcription.text))
                {
                    LogStageTimings(recordingMs, whisperMs, 0f, 0f);
                    return SetStatus("No speech recognized");
                }
                var text = transcription.text.Trim();
                if (WakeWordMatcher.IsCancel(text))
                {
                    LogStageTimings(recordingMs, whisperMs, 0f, 0f);
                    m_VoiceSequence++;
                    return SetStatus("Cancelled");
                }
                // Speech text is never logged. Local simple commands skip the model and finish now.
                var result = await ProcessCommandAsync(text, recordingMs, whisperMs);
                if (this == null || sequence != m_VoiceSequence)
                    return "Cancelled";
                return SetStatus(SpatialPipelineState.IsErrorStatus(result) ? result : StatusDone);
            }
            catch (Exception e)
            {
                if (this == null || sequence != m_VoiceSequence)
                    return "Cancelled";
                Debug.LogWarning("[AI] Wake command failed: " + e.Message);
                return SetStatus("Voice command failed");
            }
            finally
            {
                if (clip != null)
                    Destroy(clip);
            }
        }

        /// <summary>Sends a short clip (at most 2 s) to the existing Whisper endpoint for the wake word
        /// check and returns its text, or an empty string on failure. The text is never logged.</summary>
        public async Task<string> TranscribeClipAsync(float[] samples, int frames, int frequency)
        {
            if (samples == null || frames <= 0 || frequency <= 0)
                return string.Empty;
            var key = GroqKeyStore.ResolveKey(m_ApiKey);
            if (string.IsNullOrWhiteSpace(key))
                key = m_ApiKey;
            if (string.IsNullOrWhiteSpace(key))
                return string.Empty;
            try
            {
                var length = Mathf.Min(frames, samples.Length);
                var wav = EncodeWav(samples, length, 1, frequency);
                using var request = BuildTranscriptionRequest(wav, key);
                await request.SendWebRequest();
                if (this == null)
                    return string.Empty;
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[AI] Wake check transcription failed ({request.responseCode})");
                    return string.Empty;
                }
                var transcription = JsonUtility.FromJson<TranscriptionResponse>(request.downloadHandler.text);
                return transcription != null && transcription.text != null ? transcription.text : string.Empty;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AI] Wake check transcription error: " + e.Message);
                return string.Empty;
            }
        }

        UnityWebRequest BuildTranscriptionRequest(byte[] wav, string key)
        {
            var form = new WWWForm();
            form.AddField("model", string.IsNullOrWhiteSpace(m_TranscriptionModel) ? "whisper-large-v3-turbo" : m_TranscriptionModel);
            form.AddField("response_format", "json");
            form.AddBinaryData("file", wav, "command.wav", "audio/wav");
            var request = UnityWebRequest.Post(k_TranscriptionEndpoint, form);
            request.timeout = k_TimeoutSeconds;
            request.SetRequestHeader("Authorization", $"Bearer {key}");
            return request;
        }

        string SetStatus(string status)
        {
            Status = status;
            StatusChanged?.Invoke(status);
            Debug.Log("[AI] " + status);
            return status;
        }

        static byte[] EncodeWav(float[] samples, int frames, int channels, int frequency)
        {
            var count = frames * channels;
            var bytes = new byte[44 + count * 2];
            using var stream = new MemoryStream(bytes);
            using var writer = new BinaryWriter(stream);
            writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + count * 2);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1);
            writer.Write((short)channels); writer.Write(frequency); writer.Write(frequency * channels * 2);
            writer.Write((short)(channels * 2)); writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(count * 2);
            for (var i = 0; i < count; i++)
                writer.Write((short)Mathf.Clamp(Mathf.RoundToInt(samples[i] * 32767f), short.MinValue, short.MaxValue));
            return bytes;
        }

        static bool IsFinite(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);

        static ResponseFormat StrictCommandFormat() => new()
        {
            type = "json_schema",
            json_schema = new JsonSchema
            {
                name = "ar_command",
                strict = true,
                schema = new CommandSchema
                {
                    type = "object",
                    additionalProperties = false,
                    required = new[] { "action", "parameters" },
                    properties = new DecisionProperties
                    {
                        action = new EnumSchema { type = "string", @enum = new[] { "resize_window", "move_window", "switch_background", "recenter_window", "snap_window", "open_remote_desktop", "enable_remote_control", "toggle_drag_lock", "send_shortcut", "unknown" } },
                        parameters = new ParametersSchema
                        {
                            type = "object",
                            additionalProperties = false,
                            required = new[] { "factor", "x", "y", "z", "mode", "shortcut", "snap_position" },
                            properties = new ParameterProperties
                            {
                                factor = new TypeSchema { type = "number" },
                                x = new TypeSchema { type = "number" },
                                y = new TypeSchema { type = "number" },
                                z = new TypeSchema { type = "number" },
                                mode = new EnumSchema { type = "string", @enum = new[] { "passthrough", "virtual", "" } },
                                shortcut = new EnumSchema { type = "string", @enum = new[] { "alt+tab", "win+d", "ctrl+c", "ctrl+v", "alt+f4", "esc", "" } },
                                snap_position = new EnumSchema { type = "string", @enum = new[] { "center", "left", "right", "near", "far", "" } },
                            },
                        },
                    },
                },
            },
        };

        [Serializable]
        class ChatRequest
        {
            public string model;
            public ChatMessage[] messages;
            public ResponseFormat response_format;
        }

        [Serializable]
        class ChatMessage
        {
            public string role;
            public string content;
        }

        [Serializable]
        class ResponseFormat
        {
            public string type;
            public JsonSchema json_schema;
        }

        [Serializable]
        class JsonSchema
        {
            public string name;
            public bool strict;
            public CommandSchema schema;
        }

        [Serializable]
        class CommandSchema
        {
            public string type;
            public bool additionalProperties;
            public string[] required;
            public DecisionProperties properties;
        }

        [Serializable]
        class DecisionProperties
        {
            public EnumSchema action;
            public ParametersSchema parameters;
        }

        [Serializable]
        class ParametersSchema
        {
            public string type;
            public bool additionalProperties;
            public string[] required;
            public ParameterProperties properties;
        }

        [Serializable]
        class ParameterProperties
        {
            public TypeSchema factor;
            public TypeSchema x;
            public TypeSchema y;
            public TypeSchema z;
            public EnumSchema mode;
            public EnumSchema shortcut;
            public EnumSchema snap_position;
        }

        [Serializable]
        class TypeSchema
        {
            public string type;
        }

        [Serializable]
        class EnumSchema
        {
            public string type;
            public string[] @enum;
        }

        [Serializable]
        class CompletionResponse
        {
            public Choice[] choices;
        }

        [Serializable]
        class Choice
        {
            public CompletionMessage message;
        }

        [Serializable]
        class CompletionMessage
        {
            public string content;
        }

        [Serializable]
        class CommandDecision
        {
            public string action;
            public CommandParameters parameters;
        }

        [Serializable]
        class CommandParameters
        {
            public float factor;
            public float x;
            public float y;
            public float z;
            public string mode;
            public string shortcut;
            public string snap_position;
        }

        [Serializable]
        class TranscriptionResponse { public string text; }
    }

    public enum LocalVoiceAction { None, Open, Close, Enlarge, Shrink }

    public enum LocalVoiceTarget { Default, Browser, Hud, Keyboard, Settings, All }

    public readonly struct LocalVoiceCommand
    {
        public LocalVoiceAction Action { get; }
        public LocalVoiceTarget Target { get; }

        public LocalVoiceCommand(LocalVoiceAction action, LocalVoiceTarget target)
        {
            Action = action;
            Target = target;
        }
    }

    /// <summary>Pure matcher for simple commands handled on the device right after Whisper, without the LLM.</summary>
    public static class LocalVoiceCommands
    {
        public static bool TryParse(string text, out LocalVoiceCommand command)
        {
            command = default;
            var normalized = WakeWordMatcher.Normalize(text);
            if (string.IsNullOrEmpty(normalized))
                return false;

            LocalVoiceAction action;
            if (HasAny(normalized, "كبر", "تكبير", "enlarge", "bigger", "larger", "zoom in", "increase size"))
                action = LocalVoiceAction.Enlarge;
            else if (HasAny(normalized, "صغر", "تصغير", "shrink", "smaller", "zoom out", "reduce size"))
                action = LocalVoiceAction.Shrink;
            else if (HasAny(normalized, "اغلق", "اقفل", "غلق", "close", "hide"))
                action = LocalVoiceAction.Close;
            else if (HasAny(normalized, "افتح", "فتح", "open", "show"))
                action = LocalVoiceAction.Open;
            else
                return false;

            command = new LocalVoiceCommand(action, ResolveTarget(normalized));
            return true;
        }

        static LocalVoiceTarget ResolveTarget(string normalized)
        {
            if (HasToken(normalized, "all", "everything", "كل", "الكل", "جميع"))
                return LocalVoiceTarget.All;
            if (HasAny(normalized, "الاعدادات", "اعدادات", "settings", "setting"))
                return LocalVoiceTarget.Settings;
            if (HasAny(normalized, "لوحه المفاتيح", "المفاتيح", "keyboard"))
                return LocalVoiceTarget.Keyboard;
            if (HasAny(normalized, "المتصفح", "متصفح", "browser", "الويب", "web"))
                return LocalVoiceTarget.Browser;
            if (HasAny(normalized, "الشاشه", "الواجهه", "hud"))
                return LocalVoiceTarget.Hud;
            return LocalVoiceTarget.Default;
        }

        static bool HasAny(string text, params string[] needles)
        {
            for (var i = 0; i < needles.Length; i++)
            {
                if (text.IndexOf(needles[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        static bool HasToken(string text, params string[] words)
        {
            var tokens = text.Split(' ');
            for (var i = 0; i < tokens.Length; i++)
            {
                for (var j = 0; j < words.Length; j++)
                {
                    if (string.Equals(tokens[i], words[j], StringComparison.Ordinal))
                        return true;
                }
            }
            return false;
        }
    }
}
