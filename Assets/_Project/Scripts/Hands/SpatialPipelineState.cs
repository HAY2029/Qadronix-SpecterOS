using System;

namespace CardboardXR.Hands
{
    /// <summary>Tracking layer status surfaced by the spatial shell with safe non-AR fallback.</summary>
    public enum SpatialTrackingFallback
    {
        ArCore6Dof,
        ThreeDofGyro,
        HudLockedFallback,
    }

    /// <summary>Explicit state machine stages for the voice and AI command pipeline.</summary>
    public enum VoicePipelineStage
    {
        Idle,
        Listening,
        Processing,
        Executing,
        Cancelled,
        Error,
        Completed,
    }

    /// <summary>Lightweight snapshot describing the active layered XR system state.</summary>
    public readonly struct SystemLayerSnapshot
    {
        public readonly bool PassthroughActive;
        public readonly bool StereoActive;
        public readonly SpatialTrackingFallback TrackingFallback;
        public readonly bool HandTrackingActive;
        public readonly VoicePipelineStage VoiceStage;
        public readonly bool BrowserAnchored;

        public SystemLayerSnapshot(
            bool passthroughActive,
            bool stereoActive,
            SpatialTrackingFallback trackingFallback,
            bool handTrackingActive,
            VoicePipelineStage voiceStage,
            bool browserAnchored)
        {
            PassthroughActive = passthroughActive;
            StereoActive = stereoActive;
            TrackingFallback = trackingFallback;
            HandTrackingActive = handTrackingActive;
            VoiceStage = voiceStage;
            BrowserAnchored = browserAnchored;
        }
    }

    /// <summary>Pure helper functions for spatial tracking fallback, voice pipeline states, and browser URLs.</summary>
    public static class SpatialPipelineState
    {
        public const string DefaultPipelineLabel = "Speech-to-Text → LLM";
        public const string DefaultHomeUrl = "https://specter.local/home";
        const string k_SearchUrlPrefix = "https://www.google.com/search?q=";

        /// <summary>Maps current head-pose tracking availability to a safe presentation mode.</summary>
        public static SpatialTrackingFallback ResolveTrackingFallback(bool hasFusion, bool isSixDof, bool isArTracking)
        {
            if (!hasFusion)
                return SpatialTrackingFallback.HudLockedFallback;
            if (!isSixDof)
                return SpatialTrackingFallback.ThreeDofGyro;
            return isArTracking ? SpatialTrackingFallback.ArCore6Dof : SpatialTrackingFallback.HudLockedFallback;
        }

        public static string FormatTrackingLabel(SpatialTrackingFallback fallback) => fallback switch
        {
            SpatialTrackingFallback.ArCore6Dof => "6DoF AR",
            SpatialTrackingFallback.ThreeDofGyro => "3DoF Gyro",
            _ => "HUD Fallback",
        };

        /// <summary>Classifies an AI/voice controller status string into a structured pipeline stage.</summary>
        public static VoicePipelineStage ResolveVoiceStage(string aiStatus, bool isListening, bool isCancelled)
        {
            if (isCancelled || string.Equals(aiStatus, "Cancelled", StringComparison.OrdinalIgnoreCase))
                return VoicePipelineStage.Cancelled;
            if (isListening || aiStatus == "Listening...")
                return VoicePipelineStage.Listening;
            if (aiStatus == "Thinking...")
                return VoicePipelineStage.Processing;
            if (string.IsNullOrWhiteSpace(aiStatus) || aiStatus == "Ready" || aiStatus == "Not listening")
                return VoicePipelineStage.Idle;
            if (aiStatus.StartsWith("Opening ", StringComparison.OrdinalIgnoreCase) ||
                aiStatus.StartsWith("Window snapping", StringComparison.OrdinalIgnoreCase))
                return VoicePipelineStage.Executing;
            if (IsErrorStatus(aiStatus))
                return VoicePipelineStage.Error;
            return VoicePipelineStage.Completed;
        }

        public static bool IsErrorStatus(string status)
        {
            if (string.IsNullOrWhiteSpace(status))
                return false;
            if (status is "No speech recorded" or "No speech recognized"
                or "Groq key missing" or "Transcription failed" or "Voice command failed"
                or "Microphone permission" or "Microphone permission denied"
                or "No microphone" or "Microphone unavailable" or "Microphone muted"
                or "Command failed; check the AI log for details"
                or "AI controller unavailable"
                or "Command is empty"
                or "Cannot process command: Groq API key is missing"
                or "Groq request failed; check the network and API configuration"
                or "Groq returned an empty or invalid completion"
                or "Groq returned invalid command JSON"
                or "Command could not be processed; check the AI log for details"
                or "Enable remote control first"
                or "Shortcut is not in the allowed list"
                or "RemoteDesktop is not available"
                or "RemoteDesktop is not available in the demo catalog")
                return true;

            return status.StartsWith("Command not understood:", StringComparison.OrdinalIgnoreCase) ||
                   status.StartsWith("Cannot process command: Groq API key is missing", StringComparison.OrdinalIgnoreCase) ||
                   status.StartsWith("Groq key missing", StringComparison.OrdinalIgnoreCase) ||
                   status.StartsWith("Resize requested,", StringComparison.OrdinalIgnoreCase) ||
                   status.StartsWith("Resize requested with", StringComparison.OrdinalIgnoreCase) ||
                   status.StartsWith("Move requested,", StringComparison.OrdinalIgnoreCase) ||
                   status.StartsWith("Move requested with", StringComparison.OrdinalIgnoreCase) ||
                   status.StartsWith("Recenter requested,", StringComparison.OrdinalIgnoreCase) ||
                   status.StartsWith("Snap requested,", StringComparison.OrdinalIgnoreCase) ||
                   status.StartsWith("Snap position must be", StringComparison.OrdinalIgnoreCase) ||
                   status.StartsWith("Background switch requested,", StringComparison.OrdinalIgnoreCase) ||
                   status.StartsWith("Background switch requested with", StringComparison.OrdinalIgnoreCase) ||
                   status.StartsWith("Open RemoteDesktop", StringComparison.OrdinalIgnoreCase);
        }

        public static string FormatVoiceStageLabel(VoicePipelineStage stage) => stage switch
        {
            VoicePipelineStage.Listening => "Mic → Speech-to-Text",
            VoicePipelineStage.Processing => "Speech-to-Text → LLM",
            VoicePipelineStage.Executing => "LLM → Action Executor",
            VoicePipelineStage.Cancelled => "Cancelled",
            VoicePipelineStage.Error => "Pipeline Error",
            VoicePipelineStage.Completed => "Action Complete",
            _ => DefaultPipelineLabel,
        };

        /// <summary>Returns true when the URL uses an HTTP or HTTPS scheme safe for UnityWebRequest and handoff.</summary>
        public static bool IsHttpUrl(string url) =>
            !string.IsNullOrWhiteSpace(url) &&
            (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
             url.StartsWith("http://", StringComparison.OrdinalIgnoreCase));

        /// <summary>Normalizes user input from the floating browser URL bar into a valid URL or search target.</summary>
        public static (string url, bool isSearch, string query) NormalizeUrl(string rawInput)
        {
            if (string.IsNullOrWhiteSpace(rawInput))
                return (DefaultHomeUrl, false, string.Empty);

            var trimmed = rawInput.Trim();
            if (string.Equals(trimmed, "specter://home", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, DefaultHomeUrl, StringComparison.OrdinalIgnoreCase))
                return (DefaultHomeUrl, false, string.Empty);

            if (IsHttpUrl(trimmed))
            {
                if (TryExtractSearchQuery(trimmed, out var existingQuery))
                    return (trimmed, true, existingQuery);
                return (trimmed, false, string.Empty);
            }

            if (trimmed.StartsWith("specter://", StringComparison.OrdinalIgnoreCase))
                return (DefaultHomeUrl, false, string.Empty);

            // Preserve non-HTTP schemes as-is so callers can reject them safely instead of prefixing https://.
            var schemeSep = trimmed.IndexOf("://", StringComparison.Ordinal);
            if (schemeSep > 0 && HasValidSchemePrefix(trimmed, schemeSep))
                return (trimmed, false, string.Empty);

            if (IsLocalhostTarget(trimmed))
                return ("http://" + trimmed, false, string.Empty);

            var hasSpace = trimmed.IndexOf(' ') >= 0;
            var dotIndex = trimmed.IndexOf('.');
            var looksLikeHost = !hasSpace && dotIndex > 0 &&
                                !trimmed.StartsWith(".", StringComparison.Ordinal) &&
                                !trimmed.EndsWith(".", StringComparison.Ordinal) &&
                                trimmed.IndexOf("..", StringComparison.Ordinal) < 0 &&
                                Uri.TryCreate("https://" + trimmed, UriKind.Absolute, out var candidate) &&
                                !string.IsNullOrEmpty(candidate.Host) &&
                                candidate.Host.IndexOf('.') > 0;
            if (looksLikeHost)
                return ("https://" + trimmed, false, string.Empty);

            var encoded = Uri.EscapeDataString(trimmed);
            return (k_SearchUrlPrefix + encoded, true, trimmed);
        }

        /// <summary>Extracts the decoded search query from a browser search URL if present.</summary>
        public static bool TryExtractSearchQuery(string url, out string query)
        {
            query = string.Empty;
            if (string.IsNullOrWhiteSpace(url) || !url.StartsWith(k_SearchUrlPrefix, StringComparison.OrdinalIgnoreCase))
                return false;
            var rawQuery = url.Substring(k_SearchUrlPrefix.Length);
            var ampIndex = rawQuery.IndexOf('&');
            if (ampIndex >= 0)
                rawQuery = rawQuery.Substring(0, ampIndex);
            var decoded = Uri.UnescapeDataString(rawQuery.Replace('+', ' ')).Trim();
            if (string.IsNullOrEmpty(decoded))
                return false;
            query = decoded;
            return true;
        }

        /// <summary>Formats a concise display title for the spatial browser surface.</summary>
        public static string FormatDisplayHost(string url)
        {
            if (string.IsNullOrWhiteSpace(url) ||
                string.Equals(url, DefaultHomeUrl, StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("specter://", StringComparison.OrdinalIgnoreCase))
                return "specter.local";
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
                return uri.Host;
            return url;
        }

        static bool HasValidSchemePrefix(string value, int length)
        {
            if (!char.IsLetter(value[0]))
                return false;
            for (var i = 1; i < length; i++)
            {
                var c = value[i];
                if (!char.IsLetterOrDigit(c) && c != '+' && c != '-' && c != '.')
                    return false;
            }
            return true;
        }

        static bool IsLocalhostTarget(string value)
        {
            if (value.IndexOf(' ') >= 0)
                return false;
            return string.Equals(value, "localhost", StringComparison.OrdinalIgnoreCase) ||
                   value.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase) ||
                   value.StartsWith("localhost/", StringComparison.OrdinalIgnoreCase);
        }
    }
}
