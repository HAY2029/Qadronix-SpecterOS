using System;
using System.Collections.Generic;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Settings for the "Qadronix" wake word. Off by default; the chosen state is saved in PlayerPrefs
    /// and changed from the Wake Word button on the settings panel.
    /// </summary>
    public static class WakeWordSettings
    {
        public const string PrefsKey = "CardboardXR.WakeWord";

        /// <summary>Spellings Whisper may return for the wake word. Edit this list to add or remove them.</summary>
        public static readonly string[] DefaultAliases =
        {
            "qadronix", "kadronix", "cadronix", "قادرونكس", "كادرونكس",
        };

        /// <summary>The spellings matched right now. Replace it at runtime to try another list.</summary>
        public static string[] Aliases = DefaultAliases;

        public static bool Enabled => PlayerPrefs.GetInt(PrefsKey, 0) == 1;

        /// <summary>Raised after the setting changes (the settings button and the listener both follow it).</summary>
        public static event Action Changed;

        public static void SetEnabled(bool enabled)
        {
            var value = enabled ? 1 : 0;
            if (PlayerPrefs.GetInt(PrefsKey, 0) == value)
                return;
            PlayerPrefs.SetInt(PrefsKey, value);
            PlayerPrefs.Save();
            Debug.Log($"[Wake] Wake word {(enabled ? "on" : "off")}");
            Changed?.Invoke();
        }

        public static void Toggle() => SetEnabled(!Enabled);
    }

    /// <summary>Pure text rules for the wake word and the cancel words, so EditMode tests can check them.</summary>
    public static class WakeWordMatcher
    {
        static readonly string[] k_DefaultCancelWords = { "cancel", "إلغاء", "الغاء", "ألغ", "ألغي", "الغي", "الغِ" };

        static bool IsIgnoredArabic(char c) =>
            (c >= '\u064B' && c <= '\u0652') || c == '\u0640' || c == '\u0670';

        /// <summary>Lower case, unify Arabic letter variants, drop diacritics and punctuation, collapse spaces. Pure.</summary>
        public static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;
            var builder = new System.Text.StringBuilder(text.Length);
            var gap = false;
            for (var i = 0; i < text.Length; i++)
            {
                var raw = text[i];
                if (IsIgnoredArabic(raw))
                    continue;
                var c = char.ToLowerInvariant(raw);
                switch (c)
                {
                    case 'أ':
                    case 'إ':
                    case 'آ':
                    case 'ٱ':
                        c = 'ا';
                        break;
                    case 'ى':
                        c = 'ي';
                        break;
                    case 'ة':
                        c = 'ه';
                        break;
                    case 'ؤ':
                        c = 'و';
                        break;
                    case 'ئ':
                        c = 'ي';
                        break;
                    case 'ء':
                    case '\'':
                    case '’':
                        continue;
                }
                if (char.IsLetterOrDigit(c))
                {
                    if (gap && builder.Length > 0)
                        builder.Append(' ');
                    builder.Append(c);
                    gap = false;
                }
                else
                {
                    gap = true;
                }
            }
            return builder.ToString();
        }

        static string[] Tokens(string normalized) =>
            string.IsNullOrEmpty(normalized) ? Array.Empty<string>() : normalized.Split(' ');

        /// <summary>True when the transcript contains one of the wake word's spellings as a whole word. Pure.</summary>
        public static bool ContainsWakeWord(string transcript, IReadOnlyList<string> aliases = null)
        {
            var tokens = Tokens(Normalize(transcript));
            if (tokens.Length == 0)
                return false;
            var list = aliases ?? WakeWordSettings.Aliases;
            if (list == null)
                return false;
            for (var a = 0; a < list.Count; a++)
            {
                var aliasTokens = Tokens(Normalize(list[a]));
                if (aliasTokens.Length == 0 || aliasTokens.Length > tokens.Length)
                    continue;
                for (var i = 0; i <= tokens.Length - aliasTokens.Length; i++)
                {
                    var match = true;
                    for (var j = 0; j < aliasTokens.Length; j++)
                    {
                        if (!string.Equals(tokens[i + j], aliasTokens[j], StringComparison.Ordinal))
                        {
                            match = false;
                            break;
                        }
                    }
                    if (match)
                        return true;
                }
            }
            return false;
        }

        /// <summary>True when the whole transcript is a cancel word ("cancel" or "إلغاء"). Pure.</summary>
        public static bool IsCancel(string transcript, IReadOnlyList<string> cancelWords = null)
        {
            var text = Normalize(transcript);
            if (text.Length == 0)
                return false;
            var words = cancelWords ?? k_DefaultCancelWords;
            for (var i = 0; i < words.Count; i++)
            {
                var word = Normalize(words[i]);
                if (word.Length > 0 && string.Equals(text, word, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }
    }

    /// <summary>Local voice activity detection from frame loudness only: no network, no allocation. Pure.</summary>
    public static class WakeWordVad
    {
        public const int SampleRate = 16000;
        // Loudness (RMS of -1..1 samples) that starts a speech clip, and the level counted as silence.
        public const float SpeechRms = 0.025f;
        public const float SilenceRms = 0.015f;

        public static float Rms(float[] samples, int offset, int count)
        {
            if (samples == null)
                return 0f;
            if (offset < 0)
                offset = 0;
            var end = Mathf.Min(samples.Length, offset + Mathf.Max(0, count));
            if (end <= offset)
                return 0f;
            var sum = 0.0;
            for (var i = offset; i < end; i++)
                sum += samples[i] * samples[i];
            return Mathf.Sqrt((float)(sum / (end - offset)));
        }

        public static bool IsSpeech(float[] samples, int offset, int count) =>
            Rms(samples, offset, count) >= SpeechRms;

        public static bool IsSilent(float[] samples, int offset, int count) =>
            Rms(samples, offset, count) <= SilenceRms;
    }

    /// <summary>
    /// Limits wake-word checks to a set number of requests in a rolling minute and a cooldown
    /// between two, so the microphone is not streamed to the cloud. Pure.
    /// </summary>
    public sealed class WakeWordThrottle
    {
        readonly float m_CooldownSeconds;
        readonly int m_MaxPerMinute;
        readonly Queue<float> m_Requests = new();
        float m_LastRequest = float.NegativeInfinity;

        public WakeWordThrottle(int maxPerMinute = 6, float cooldownSeconds = 4f)
        {
            m_MaxPerMinute = Mathf.Max(1, maxPerMinute);
            m_CooldownSeconds = Mathf.Max(0f, cooldownSeconds);
        }

        public bool CanRequest(float now)
        {
            if (now - m_LastRequest < m_CooldownSeconds)
                return false;
            while (m_Requests.Count > 0 && now - m_Requests.Peek() >= 60f)
                m_Requests.Dequeue();
            return m_Requests.Count < m_MaxPerMinute;
        }

        public bool TryConsume(float now)
        {
            if (!CanRequest(now))
                return false;
            m_LastRequest = now;
            m_Requests.Enqueue(now);
            return true;
        }

        public void Reset()
        {
            m_Requests.Clear();
            m_LastRequest = float.NegativeInfinity;
        }
    }
}
