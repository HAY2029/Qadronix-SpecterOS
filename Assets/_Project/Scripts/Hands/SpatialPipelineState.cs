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
            if (isCancelled)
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
            return status is "No speech recorded" or "No speech recognized"
                or "Groq key missing" or "Transcription failed" or "Voice command failed"
                or "Microphone permission" or "Microphone permission denied"
                or "No microphone" or "Microphone unavailable"
                or "Command failed; check the AI log for details"
                or "AI controller unavailable";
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

        /// <summary>Normalizes user input from the floating browser URL bar into a valid URL or search target.</summary>
        public static (string url, bool isSearch, string query) NormalizeUrl(string rawInput)
        {
            if (string.IsNullOrWhiteSpace(rawInput))
                return (DefaultHomeUrl, false, string.Empty);

            var trimmed = rawInput.Trim();
            if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                return (trimmed, false, string.Empty);

            if (trimmed.StartsWith("specter://", StringComparison.OrdinalIgnoreCase))
                return (trimmed, false, string.Empty);

            var hasSpace = trimmed.IndexOf(' ') >= 0;
            var looksLikeHost = !hasSpace && trimmed.IndexOf('.') > 0 && !trimmed.StartsWith(".", StringComparison.Ordinal) &&
                                !trimmed.EndsWith(".", StringComparison.Ordinal);
            if (looksLikeHost)
                return ("https://" + trimmed, false, string.Empty);

            var encoded = Uri.EscapeDataString(trimmed);
            return ("https://www.google.com/search?q=" + encoded, true, trimmed);
        }

        /// <summary>Formats a concise display title for the spatial browser surface.</summary>
        public static string FormatDisplayHost(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return "specter.local";
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
                return uri.Host;
            return url;
        }
    }
}
