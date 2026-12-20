using System;
using System.Threading.Tasks;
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
            "with this shape: {\"action\":\"resize_window|move_window|switch_background|unknown\",\"parameters\":{...}}. " +
            "Use resize_window with {\"factor\":number}; the factor is the desired window scale from 0.5 to 2.5. " +
            "Use move_window with {\"x\":number,\"y\":number,\"z\":number}; offsets are small world-space meters. " +
            "Use switch_background with {\"mode\":\"passthrough\"} or {\"mode\":\"virtual\"}. " +
            "If the request does not clearly match an action, use unknown and an empty parameters object.";
        const int k_TimeoutSeconds = 30;

        [SerializeField] string m_Model = "openai/gpt-oss-20b";
        // Keep empty in source and scenes. Set at runtime in the Inspector or provide GROQ_API_KEY.
        [SerializeField] string m_ApiKey;
        [SerializeField] WindowManipulator m_Window;
        [SerializeField] BackgroundModeController m_Background;

        void Awake()
        {
            if (m_Window == null)
                m_Window = FindObjectOfType<WindowManipulator>();
            if (m_Background == null)
                m_Background = FindObjectOfType<BackgroundModeController>();
            SessionLog.KeepTag("[AI]");
        }

        public async Task<string> ProcessCommand(string userText)
        {
            SessionLog.KeepTag("[AI]");
            Debug.Log($"[AI] Command received: {userText}");
            if (string.IsNullOrWhiteSpace(userText))
                return Result("Command is empty");

            try
            {
                var apiKey = Environment.GetEnvironmentVariable("GROQ_API_KEY");
                if (string.IsNullOrWhiteSpace(apiKey))
                    apiKey = m_ApiKey;
                if (string.IsNullOrWhiteSpace(apiKey))
                    return Result("Cannot process command: Groq API key is missing");

                var payload = new ChatRequest
                {
                    model = string.IsNullOrWhiteSpace(m_Model) ? "openai/gpt-oss-20b" : m_Model,
                    messages = new[]
                    {
                        new ChatMessage { role = "system", content = k_SystemPrompt },
                        new ChatMessage { role = "user", content = userText },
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

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[AI] Groq request failed ({request.responseCode}): {request.error}");
                    return Result("Groq request failed; check the network and API configuration");
                }

                var completion = JsonUtility.FromJson<CompletionResponse>(request.downloadHandler.text);
                if (completion?.choices == null || completion.choices.Length == 0 || completion.choices[0].message == null ||
                    string.IsNullOrWhiteSpace(completion.choices[0].message.content))
                    return Result("Groq returned an empty or invalid completion");

                var command = JsonUtility.FromJson<CommandDecision>(completion.choices[0].message.content);
                if (command == null || string.IsNullOrWhiteSpace(command.action))
                    return Result("Groq returned invalid command JSON");
                return Execute(command);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[AI] Command failed: {e.Message}");
                return Result("Command could not be processed; check the AI log for details");
            }
        }

        string Execute(CommandDecision command)
        {
            var parameters = command.parameters ?? new CommandParameters();
            switch (command.action.Trim().ToLowerInvariant())
            {
                case "resize_window":
                    if (m_Window == null)
                        return Result("Resize requested, but no WindowManipulator is available");
                    if (parameters.factor <= 0f || float.IsNaN(parameters.factor) || float.IsInfinity(parameters.factor))
                        return Result("Resize requested with an invalid scale factor");
                    m_Window.Resize(parameters.factor);
                    return Result($"Window resize applied for factor {parameters.factor:F2}");

                case "move_window":
                    if (m_Window == null)
                        return Result("Move requested, but no WindowManipulator is available");
                    var offset = new Vector3(parameters.x, parameters.y, parameters.z);
                    if (!IsFinite(offset))
                        return Result("Move requested with an invalid offset");
                    if (offset.sqrMagnitude > 0.75f * 0.75f)
                        return Result("Move requested with an offset larger than 0.75 m");
                    m_Window.MoveBy(offset);
                    return Result($"Window moved by {offset}");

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

                default:
                    return Result($"Command not understood: {command.action}");
            }
        }

        static string Result(string message)
        {
            Debug.Log($"[AI] {message}");
            return message;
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
                        action = new EnumSchema { type = "string", @enum = new[] { "resize_window", "move_window", "switch_background", "unknown" } },
                        parameters = new ParametersSchema
                        {
                            type = "object",
                            additionalProperties = false,
                            required = new[] { "factor", "x", "y", "z", "mode" },
                            properties = new ParameterProperties
                            {
                                factor = new TypeSchema { type = "number" },
                                x = new TypeSchema { type = "number" },
                                y = new TypeSchema { type = "number" },
                                z = new TypeSchema { type = "number" },
                                mode = new EnumSchema { type = "string", @enum = new[] { "passthrough", "virtual", "" } },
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
        }
    }
}
