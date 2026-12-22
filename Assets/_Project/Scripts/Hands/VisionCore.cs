using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Settings of the Vision AI assistant (settings > AI section). On by default; the choice and an
    /// optional model override are saved in PlayerPrefs. The model defaults to Groq's
    /// meta-llama/llama-4-scout-17b-16e-instruct and can be changed with the Vision.Model PlayerPrefs
    /// key or VisionSettings.ModelPrefsKey. Never holds a key: GroqKeyStore provides that.
    /// </summary>
    public static class VisionSettings
    {
        public const string PrefsKey = "CardboardXR.Vision.Enabled";
        public const string ModelPrefsKey = "CardboardXR.Vision.Model";
        public const int DefaultEnabledValue = 1;
        /// <summary>Groq's vision model used for screen questions unless overridden.</summary>
        public const string DefaultModel = "meta-llama/llama-4-scout-17b-16e-instruct";

        public static bool Enabled => PlayerPrefs.GetInt(PrefsKey, DefaultEnabledValue) == 1;
        public static string Model => ResolveModel(PlayerPrefs.GetString(ModelPrefsKey, string.Empty));

        /// <summary>The model to ask: the saved override when set, else DefaultModel. Pure.</summary>
        public static string ResolveModel(string saved) =>
            string.IsNullOrWhiteSpace(saved) ? DefaultModel : saved.Trim();

        public static event Action Changed;

        public static void SetEnabled(bool enabled)
        {
            PlayerPrefs.SetInt(PrefsKey, enabled ? 1 : 0);
            PlayerPrefs.Save();
            Debug.Log(enabled ? "[Vision] Assistant enabled" : "[Vision] Assistant disabled");
            Changed?.Invoke();
        }

        public static void Toggle() => SetEnabled(!Enabled);
    }

    /// <summary>
    /// Pure matcher for visual requests, in Arabic or English. The text is first normalized like the
    /// wake word (lower case, Arabic letter variants unified, diacritics and punctuation dropped), and
    /// a keyword only counts as a whole phrase, so "ماذا تريد" is not "ماذا ترى". Pure.
    /// </summary>
    public static class VisionIntent
    {
        // Written in normalized form: ة -> ه, أإآ -> ا, ى -> ي, no diacritics or punctuation.
        static readonly string[] k_ArabicKeywords =
        {
            "ماذا تري", "ماذا ترا", "وش تري", "ايش تري", "ماذا تشاهد", "ما الذي تراه", "ما تراه",
            "انظر", "انظر الي", "انظر الى", "انظر للشاشه",
            "اشرح", "فسر", "ترجم", "ترجمه", "اقرا", "اقرا الشاشه", "اقرا لي",
            "ما هذا", "ما هذه", "ما الخطا", "ما هذا الخطا", "وش هذا", "ايش هذا", "ما المشكله",
            "حلل الشاشه", "صف الشاشه", "صف لي الشاشه", "ساعدني في الشاشه", "افحص الشاشه",
        };

        static readonly string[] k_EnglishKeywords =
        {
            "what do you see", "what can you see", "what is on the screen", "whats on the screen",
            "describe the screen", "look at the screen", "read screen", "read the screen",
            "what is this error", "whats this error", "explain", "translate",
            "what is this", "whats this",
        };

        /// <summary>True when the request asks the assistant to look at the screen. Pure.</summary>
        public static bool IsVisual(string text)
        {
            var normalized = WakeWordMatcher.Normalize(text);
            if (string.IsNullOrEmpty(normalized))
                return false;
            for (var i = 0; i < k_ArabicKeywords.Length; i++)
            {
                if (ContainsPhrase(normalized, k_ArabicKeywords[i]))
                    return true;
            }
            for (var i = 0; i < k_EnglishKeywords.Length; i++)
            {
                if (ContainsPhrase(normalized, k_EnglishKeywords[i]))
                    return true;
            }
            return false;
        }

        // The keyword must stand as whole words in the normalized text (spaces are the only separators).
        static bool ContainsPhrase(string normalized, string keyword)
        {
            var start = 0;
            while ((start = normalized.IndexOf(keyword, start, StringComparison.Ordinal)) >= 0)
            {
                var before = start == 0 || normalized[start - 1] == ' ';
                var end = start + keyword.Length;
                var after = end == normalized.Length || normalized[end] == ' ';
                if (before && after)
                    return true;
                start = end;
            }
            return false;
        }
    }

    /// <summary>Pure guard for the screenshot: when it may be taken, and the Arabic reason when not.</summary>
    public static class VisionPolicy
    {
        public const string DisabledReason = "المساعد البصري متوقف. فعّله من الإعدادات.";
        public const string KeyPanelReason = "لوحة إدخال المفتاح مفتوحة. أغلقها أولاً حتى لا تُلتقط مفاتيحك.";
        public const string NoKeyReason = "المفتاح غير مضبوط. افتح Dock > Quick > AI Key لإدخاله.";

        /// <summary>True only when vision is on, a Groq key is set and the key panel is closed. Pure.</summary>
        public static bool CanCapture(bool enabled, bool keyPanelOpen, bool hasKey, out string reason)
        {
            if (keyPanelOpen)
            {
                reason = KeyPanelReason;
                return false;
            }
            if (!enabled)
            {
                reason = DisabledReason;
                return false;
            }
            if (!hasKey)
            {
                reason = NoKeyReason;
                return false;
            }
            reason = string.Empty;
            return true;
        }
    }

    /// <summary>
    /// Pure rules for the snapshot image: at most 1024 px wide with the aspect kept, JPEG at 75%,
    /// then 60% and 50% and finally 768 px wide at 60% and 50% until the JPEG fits 500 KB.
    /// </summary>
    public static class VisionImage
    {
        public const int MaxWidth = 1024;
        public const int MaxBytes = 500 * 1024;
        public const int InitialQuality = 75;

        public struct Step
        {
            public int MaxWidth;
            public int Quality;
        }

        // The compression ladder, tried in order; the first JPEG under MaxBytes wins.
        public static readonly Step[] Ladder =
        {
            new Step { MaxWidth = 1024, Quality = 75 },
            new Step { MaxWidth = 1024, Quality = 60 },
            new Step { MaxWidth = 1024, Quality = 50 },
            new Step { MaxWidth = 768, Quality = 60 },
            new Step { MaxWidth = 768, Quality = 50 },
        };

        /// <summary>The ladder step at index, or false when the list is done. Pure.</summary>
        public static bool StepAt(int index, out Step step)
        {
            if (index < 0 || index >= Ladder.Length)
            {
                step = default;
                return false;
            }
            step = Ladder[index];
            return true;
        }

        /// <summary>Scales width/height down so width is at most maxWidth, keeping the aspect; never upscales. Pure.</summary>
        public static (int width, int height) FitWidth(int width, int height, int maxWidth)
        {
            if (width <= 0 || height <= 0 || maxWidth <= 0)
                return (0, 0);
            if (width <= maxWidth)
                return (width, height);
            var scaledHeight = (int)Math.Round(height * (double)maxWidth / width, MidpointRounding.AwayFromZero);
            return (maxWidth, Math.Max(1, scaledHeight));
        }

        /// <summary>True for a JPEG of 1..MaxBytes bytes. Pure.</summary>
        public static bool IsWithinLimit(int byteCount) => byteCount > 0 && byteCount <= MaxBytes;
    }

    /// <summary>
    /// Builds the Groq vision chat-completions request body: a system instruction, then one user
    /// message with the question and the JPEG as data:image/jpeg;base64,... (OpenAI-style content
    /// parts). Pure text in, JSON out; the image is only passed through, never logged.
    /// </summary>
    public static class VisionRequest
    {
        public const string Endpoint = "https://api.groq.com/openai/v1/chat/completions";
        public const int MaxTokens = 500;
        public const string ImagePrefix = "data:image/jpeg;base64,";
        public const string DefaultQuestion = "ماذا ترى في الشاشة؟ صف ما يظهر فيها بإيجاز.";

        public const string SystemPrompt =
            "You are Qadronix Vision, the visual assistant of an AR headset app. The user sends a snapshot " +
            "of what they currently see (their HUD, browser, remote desktop stream or camera view) and a " +
            "question. Answer in the user's language (Arabic for Arabic questions), briefly and clearly " +
            "(at most about 70 words): explain code or content, translate text, read errors and say how " +
            "to fix them, or answer the question about the image. Reply with JSON only, no markdown: " +
            "{\"reply\":\"<the answer text in the user's language>\",\"command\":\"<optional app command or empty>\"}. " +
            "Put a command in \"command\" only when the user clearly asks the app to open, close, enlarge or " +
            "shrink something, using one of these phrases: \"افتح المتصفح\", \"افتح الشاشة\", \"افتح لوحة المفاتيح\", " +
            "\"افتح الإعدادات\", \"أغلق المتصفح\", \"أغلق الشاشة\", \"أغلق لوحة المفاتيح\", \"أغلق الإعدادات\", " +
            "\"أغلق كل النوافذ\", \"كبّر الشاشة\", \"صغّر الشاشة\". Otherwise set \"command\" to \"\".";

        /// <summary>The complete request body for one screen question. Pure.</summary>
        public static string BuildJson(string model, string question, string imageBase64, string systemPrompt = null)
        {
            var chosenModel = string.IsNullOrWhiteSpace(model) ? VisionSettings.DefaultModel : model.Trim();
            var prompt = string.IsNullOrWhiteSpace(systemPrompt) ? SystemPrompt : systemPrompt;
            var asked = string.IsNullOrWhiteSpace(question) ? DefaultQuestion : question.Trim();
            var image = imageBase64 ?? string.Empty;
            var builder = new StringBuilder(1536 + image.Length);
            builder.Append("{\"model\":\"").Append(Escape(chosenModel)).Append("\",");
            builder.Append("\"messages\":[");
            builder.Append("{\"role\":\"system\",\"content\":[{\"type\":\"text\",\"text\":\"")
                .Append(Escape(prompt)).Append("\"}]},");
            builder.Append("{\"role\":\"user\",\"content\":[{\"type\":\"text\",\"text\":\"")
                .Append(Escape(asked)).Append("\"},");
            builder.Append("{\"type\":\"image_url\",\"image_url\":{\"url\":\"")
                .Append(ImagePrefix).Append(Escape(image)).Append("\"}}]}],");
            builder.Append("\"max_tokens\":").Append(MaxTokens.ToString(CultureInfo.InvariantCulture)).Append(",");
            builder.Append("\"temperature\":0.2}");
            return builder.ToString();
        }

        /// <summary>The data URL for a base64 JPEG. Pure.</summary>
        public static string DataUrl(string imageBase64) => ImagePrefix + (imageBase64 ?? string.Empty);

        static string Escape(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;
            var builder = new StringBuilder(text.Length + 8);
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                switch (c)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    case '\b': builder.Append("\\b"); break;
                    case '\f': builder.Append("\\f"); break;
                    default:
                        if (c < 32)
                            builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            builder.Append(c);
                        break;
                }
            }
            return builder.ToString();
        }
    }

    /// <summary>One parsed vision answer: the text to show and an optional app command to run.</summary>
    public sealed class VisionReply
    {
        public bool Ok;
        public string Text = string.Empty;
        public string Command = string.Empty;
    }

    /// <summary>
    /// Parses the vision model's chat completion. Expected content is JSON
    /// {"reply":"...","command":"..."} (code fences and surrounding prose allowed); plain text is
    /// accepted as the reply with no command. Pure apart from JsonUtility.
    /// </summary>
    public static class VisionResponse
    {
        [Serializable]
        class CompletionEnvelope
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
        class ReplyPayload
        {
            public string reply;
            public string command;
        }

        /// <summary>Parses the raw chat-completions response body. Pure.</summary>
        public static VisionReply ParseCompletion(string completionJson)
        {
            if (string.IsNullOrWhiteSpace(completionJson))
                return new VisionReply { Ok = false };
            try
            {
                var envelope = JsonUtility.FromJson<CompletionEnvelope>(completionJson);
                if (envelope?.choices == null || envelope.choices.Length == 0 || envelope.choices[0]?.message == null)
                    return new VisionReply { Ok = false };
                return ParseContent(envelope.choices[0].message.content);
            }
            catch (Exception)
            {
                return new VisionReply { Ok = false };
            }
        }

        /// <summary>Parses the message content: JSON reply/command, or plain text as the reply. Pure.</summary>
        public static VisionReply ParseContent(string content)
        {
            if (string.IsNullOrWhiteSpace(content))
                return new VisionReply { Ok = false };
            var original = content.Trim();
            var stripped = StripCodeFences(original);
            var first = stripped.IndexOf('{');
            var last = stripped.LastIndexOf('}');
            if (first >= 0 && last > first)
            {
                var json = stripped.Substring(first, last - first + 1);
                try
                {
                    var payload = JsonUtility.FromJson<ReplyPayload>(json);
                    if (payload != null &&
                        (!string.IsNullOrWhiteSpace(payload.reply) || !string.IsNullOrWhiteSpace(payload.command)))
                    {
                        return new VisionReply
                        {
                            Ok = true,
                            Text = (payload.reply ?? string.Empty).Trim(),
                            Command = (payload.command ?? string.Empty).Trim(),
                        };
                    }
                }
                catch (Exception)
                {
                    // Not JSON after all: fall through to plain text.
                }
            }
            return new VisionReply { Ok = true, Text = original, Command = string.Empty };
        }

        /// <summary>Removes markdown code fences around the content. Pure.</summary>
        public static string StripCodeFences(string content)
        {
            if (string.IsNullOrEmpty(content))
                return string.Empty;
            var text = content.Trim();
            if (text.StartsWith("```", StringComparison.Ordinal))
            {
                var firstLineEnd = text.IndexOf('\n');
                text = firstLineEnd >= 0 ? text.Substring(firstLineEnd + 1).TrimStart() : string.Empty;
            }
            if (text.EndsWith("```", StringComparison.Ordinal))
                text = text.Substring(0, text.Length - 3).TrimEnd();
            return text.Trim();
        }

        /// <summary>Arabic explanation for a failed vision request; no key or body is echoed. Pure.</summary>
        public static string DescribeFailure(long responseCode, string error)
        {
            if (responseCode == 400 || responseCode == 404 || responseCode == 421 || responseCode == 422)
                return $"نموذج الرؤية غير متاح أو الطلب غير مدعوم (HTTP {responseCode})";
            if (responseCode == 413)
                return "الصورة كبيرة جداً على الخادم (HTTP 413)";
            if (responseCode == 429)
                return "تم تجاوز حد طلبات الرؤية (HTTP 429). انتظر قليلاً ثم أعد المحاولة.";
            return AICommandController.DescribeConnectionFailure(responseCode, error);
        }
    }

    /// <summary>Formats the vision stage timings and image size for the session log. Never logs pixels or keys. Pure.</summary>
    public static class VisionLog
    {
        public static string FormatTimingLog(float captureMs, float compressMs, float modelMs) =>
            $"[Vision] Timing capture={Mathf.RoundToInt(Mathf.Max(0f, captureMs))}ms " +
            $"compress={Mathf.RoundToInt(Mathf.Max(0f, compressMs))}ms " +
            $"model={Mathf.RoundToInt(Mathf.Max(0f, modelMs))}ms";

        public static string FormatImageLog(int width, int height, int bytes) =>
            $"[Vision] Image {width}x{height} {Mathf.Max(0, bytes) / 1024}KB";
    }
}
