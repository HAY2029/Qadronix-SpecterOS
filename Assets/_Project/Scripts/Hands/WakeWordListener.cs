using System;
using System.Threading.Tasks;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Listens locally for the "Qadronix" wake word while it is enabled. A voice activity detector
    /// (VAD) watches the microphone level; only a short clip (at most 2 s) around speech activity is
    /// sent to the existing Whisper transcription endpoint to check for the wake word, and a throttle
    /// limits how often that can happen. Off by default. It stops when the microphone is muted, the
    /// app is in the background, or another recording starts. On a match it plays a short beep, hands
    /// the microphone to AICommandController (which records the command until 1.2 s of silence or 8 s
    /// and runs the existing ProcessCommand). Speech text is never logged.
    /// </summary>
    public class WakeWordListener : MonoBehaviour
    {
        const int k_SampleRate = WakeWordVad.SampleRate;
        const int k_MaxClipSamples = k_SampleRate * 2;
        const int k_PreRollSamples = k_SampleRate / 4;
        const int k_ChunkSamples = k_SampleRate / 10;
        const int k_MinSpeechSamples = k_SampleRate / 4;
        const float k_SpeechEndSilenceSeconds = 0.35f;

        AICommandController m_AICommands;
        SpecterWindowHud m_Hud;
        SpecterDockBar m_Dock;
        readonly WakeWordThrottle m_Throttle = new(maxPerMinute: 6, cooldownSeconds: 4f);

        readonly float[] m_Chunk = new float[k_ChunkSamples];
        readonly float[] m_PreRoll = new float[k_PreRollSamples];
        readonly float[] m_Clip = new float[k_MaxClipSamples];
        AudioClip m_MicClip;
        AudioSource m_CueSource;
        AudioClip m_CueClip;
        int m_PreRollWrite;
        int m_PreRollCount;
        int m_ClipCount;
        int m_LastPosition;
        int m_SpeechSamples;
        float m_SilenceSeconds;
        bool m_Monitoring;
        bool m_OwnsMic;
        bool m_Collecting;
        bool m_Paused;
        bool m_Sending;

        /// <summary>Raised just before AICommandController starts its own microphone recording, so this
        /// listener releases the microphone first.</summary>
        public static event Action MicrophoneRequested;

        public static void NotifyMicrophoneRequested() => MicrophoneRequested?.Invoke();

        public void Bind(AICommandController aiCommands, SpecterWindowHud hud, SpecterDockBar dock)
        {
            m_AICommands = aiCommands;
            m_Hud = hud;
            m_Dock = dock;
        }

        void OnEnable()
        {
            WakeWordSettings.Changed += HandleSettingsChanged;
            MicrophoneRequested += HandleMicrophoneRequested;
        }

        void OnDisable()
        {
            WakeWordSettings.Changed -= HandleSettingsChanged;
            MicrophoneRequested -= HandleMicrophoneRequested;
            StopMonitoring(releaseMic: m_OwnsMic);
        }

        void OnApplicationPause(bool paused)
        {
            m_Paused = paused;
            if (paused)
                StopMonitoring(releaseMic: m_OwnsMic);
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused)
                StopMonitoring(releaseMic: m_OwnsMic);
        }

        void HandleSettingsChanged()
        {
            if (!WakeWordSettings.Enabled)
                StopMonitoring(releaseMic: m_OwnsMic);
        }

        void HandleMicrophoneRequested()
        {
            StopMonitoring(releaseMic: m_OwnsMic || m_Monitoring);
        }

        bool IsBlocked()
        {
            if (!WakeWordSettings.Enabled || m_Paused || !Application.isFocused)
                return true;
            if (m_AICommands == null || !m_AICommands.HasApiKey)
                return true;
            if (m_AICommands.IsListening || (m_Hud != null && m_Hud.IsProcessing))
                return true;
            if (m_Hud != null && m_Hud.IsMicMuted)
                return true;
            return m_Dock != null && m_Dock.IsMicMuted;
        }

        void Update()
        {
            if (m_Sending || IsBlocked())
            {
                if (m_Monitoring || m_OwnsMic)
                    StopMonitoring(releaseMic: m_OwnsMic);
                return;
            }
            if (!m_Monitoring)
                StartMonitoring();
            if (!m_Monitoring || m_MicClip == null || !Microphone.IsRecording(null))
                return;
            DrainAndProcess();
        }

        void StartMonitoring()
        {
            if (Microphone.devices == null || Microphone.devices.Length == 0)
                return;
            m_MicClip = Microphone.Start(null, true, 1, k_SampleRate);
            if (m_MicClip == null)
                return;
            m_Monitoring = true;
            m_OwnsMic = true;
            m_LastPosition = 0;
            m_Collecting = false;
            m_ClipCount = 0;
            m_SilenceSeconds = 0f;
            m_SpeechSamples = 0;
            m_PreRollWrite = 0;
            m_PreRollCount = 0;
            m_Throttle.Reset();
        }

        void StopMonitoring(bool releaseMic)
        {
            m_Monitoring = false;
            m_Collecting = false;
            m_ClipCount = 0;
            m_SilenceSeconds = 0f;
            m_SpeechSamples = 0;
            m_PreRollCount = 0;
            m_PreRollWrite = 0;
            if (releaseMic && m_OwnsMic)
                Microphone.End(null);
            m_OwnsMic = false;
            m_MicClip = null;
        }

        // Reads the microphone's one-second ring buffer from where the last read stopped. When the
        // throttle is closed the samples are only discarded, so nothing is buffered for the cloud.
        void DrainAndProcess()
        {
            var ring = Mathf.Max(1, m_MicClip.samples);
            var position = Microphone.GetPosition(null);
            if (position < 0 || position >= ring)
                position = 0;
            var available = position - m_LastPosition;
            if (available < 0)
                available += ring;
            if (available <= 0)
                return;
            var allowCheck = m_Throttle.CanRequest(Time.unscaledTime);
            while (available > 0)
            {
                var count = Mathf.Min(available, k_ChunkSamples);
                count = Mathf.Min(count, ring - m_LastPosition);
                if (count <= 0)
                    break;
                m_MicClip.GetData(m_Chunk, m_LastPosition);
                m_LastPosition = (m_LastPosition + count) % ring;
                available -= count;
                if (allowCheck)
                    ProcessChunk(count);
            }
        }

        void ProcessChunk(int count)
        {
            var rms = WakeWordVad.Rms(m_Chunk, 0, count);
            var seconds = count / (float)k_SampleRate;
            if (m_Collecting)
            {
                AppendClip(count);
                if (rms >= WakeWordVad.SpeechRms)
                {
                    m_SilenceSeconds = 0f;
                    m_SpeechSamples += count;
                }
                else if (rms <= WakeWordVad.SilenceRms)
                {
                    m_SilenceSeconds += seconds;
                }
            }
            else if (rms >= WakeWordVad.SpeechRms)
            {
                m_Collecting = true;
                m_SpeechSamples = count;
                m_SilenceSeconds = 0f;
                CopyPreRollToClip();
                AppendClip(count);
            }
            PushPreRoll(count);
            if (!m_Collecting)
                return;
            var full = m_ClipCount >= k_MaxClipSamples;
            var doneSpeaking = m_SpeechSamples >= k_MinSpeechSamples && m_SilenceSeconds >= k_SpeechEndSilenceSeconds;
            if (full || doneSpeaking)
                FinishClip();
        }

        void AppendClip(int count)
        {
            if (count <= 0 || m_ClipCount >= m_Clip.Length)
                return;
            var take = Mathf.Min(count, m_Clip.Length - m_ClipCount);
            Array.Copy(m_Chunk, 0, m_Clip, m_ClipCount, take);
            m_ClipCount += take;
        }

        void PushPreRoll(int count)
        {
            for (var i = 0; i < count; i++)
            {
                m_PreRoll[m_PreRollWrite] = m_Chunk[i];
                m_PreRollWrite = (m_PreRollWrite + 1) % m_PreRoll.Length;
            }
            m_PreRollCount = Mathf.Min(m_PreRoll.Length, m_PreRollCount + count);
        }

        void CopyPreRollToClip()
        {
            m_ClipCount = 0;
            var start = (m_PreRollWrite - m_PreRollCount + m_PreRoll.Length) % m_PreRoll.Length;
            for (var i = 0; i < m_PreRollCount; i++)
            {
                m_Clip[m_ClipCount++] = m_PreRoll[(start + i) % m_PreRoll.Length];
                if (m_ClipCount >= m_Clip.Length)
                    break;
            }
        }

        void FinishClip()
        {
            m_Collecting = false;
            var frames = m_ClipCount;
            m_ClipCount = 0;
            m_SilenceSeconds = 0f;
            m_SpeechSamples = 0;
            if (frames <= 0 || !m_Throttle.TryConsume(Time.unscaledTime))
                return;
            var data = new float[frames];
            Array.Copy(m_Clip, data, frames);
            _ = CheckWakeWordAsync(data, frames);
        }

        async Task CheckWakeWordAsync(float[] samples, int frames)
        {
            m_Sending = true;
            try
            {
                if (m_AICommands == null)
                    return;
                var text = await m_AICommands.TranscribeClipAsync(samples, frames, k_SampleRate);
                if (this == null || string.IsNullOrEmpty(text) || IsBlocked())
                    return;
                if (!WakeWordMatcher.ContainsWakeWord(text))
                    return;
                PlayCue();
                StopMonitoring(releaseMic: m_OwnsMic);
                m_AICommands.BeginWakeCommand();
            }
            finally
            {
                m_Sending = false;
            }
        }

        void PlayCue()
        {
            if (m_CueSource == null)
            {
                m_CueSource = gameObject.AddComponent<AudioSource>();
                m_CueSource.playOnAwake = false;
                m_CueSource.spatialBlend = 0f;
            }
            if (m_CueClip == null)
                m_CueClip = CreateCueClip();
            if (m_CueSource != null && m_CueClip != null)
                m_CueSource.PlayOneShot(m_CueClip, 0.6f);
        }

        static AudioClip CreateCueClip()
        {
            const int rate = 44100;
            const float seconds = 0.16f;
            var count = Mathf.Max(1, Mathf.RoundToInt(rate * seconds));
            var clip = AudioClip.Create("Wake Cue", count, 1, rate, false);
            var data = new float[count];
            for (var i = 0; i < count; i++)
            {
                var t = (float)i / count;
                var frequency = t < 0.5f ? 880f : 1175f;
                var envelope = Mathf.Clamp01(1f - Mathf.Abs(t * 2f - 1f));
                data[i] = Mathf.Sin(2f * Mathf.PI * frequency * i / rate) * envelope * 0.5f;
            }
            clip.SetData(data, 0);
            return clip;
        }
    }
}
