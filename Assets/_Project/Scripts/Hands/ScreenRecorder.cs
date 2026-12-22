using System;
using System.IO;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Android screen recording (visual only, no microphone), through the QadronixRecorder Android
    /// Library plug-in (Assets/Plugins/Android/QadronixRecorder.androidlib): MediaProjection with
    /// the system's consent dialog and MediaRecorder H.264/MP4, at most MaxSeconds (two minutes),
    /// saved on the phone first as Android/data/&lt;app&gt;/files/Movies/QadronixRecordings/
    /// qadronix-YYYYMMDD-HHmmss.mp4. Other platforms report that recording is Android-only.
    /// CoreServices stops a running recording when the Groq key panel opens. Logs [Record].
    /// </summary>
    public class ScreenRecorder : MonoBehaviour
    {
        /// <summary>The recording stops by itself after this many seconds (two minutes).</summary>
        public const int MaxSeconds = 120;
        public const string PrefsKey = "CardboardXR.Record.LastPath";

        public enum State
        {
            Idle,
            Requesting,
            Recording,
            Saved,
            Error,
        }

        public State RecorderState => m_State;
        public bool IsRecording => m_State == State.Recording;
        public bool IsSupported => Application.platform == RuntimePlatform.Android;
        public string Status => m_Status;
        public string LastPath => m_LastPath;
        public string LastFileName => string.IsNullOrEmpty(m_LastPath) ? string.Empty : Path.GetFileName(m_LastPath);
        public bool HasRecording => !string.IsNullOrEmpty(m_LastPath) && File.Exists(m_LastPath);

        /// <summary>Seconds since the recording started (clamped to MaxSeconds), 0 when not recording.</summary>
        public int ElapsedSeconds => m_State == State.Recording
            ? Mathf.Clamp(Mathf.FloorToInt(Time.unscaledTime - m_StartedAt), 0, MaxSeconds)
            : 0;

        public event Action Changed;

        State m_State;
        string m_Status = string.Empty;
        string m_LastPath = string.Empty;
        float m_StartedAt;

#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJavaClass m_Class;
        string m_JavaState = "idle";
#endif

        void Awake()
        {
            m_LastPath = PlayerPrefs.GetString(PrefsKey, string.Empty);
        }

        void OnDestroy() => StopRecording();

        void Update()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (m_Class == null)
                return;
            if (m_State == State.Recording && Time.unscaledTime - m_StartedAt >= MaxSeconds + 1f)
            {
                // The plug-in's own two-minute timer normally stops it; this is the safety net.
                StopRecording();
                return;
            }
            string javaState;
            try
            {
                javaState = m_Class.CallStatic<string>("state") ?? "idle";
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Record] Could not read the recorder state: " + e.Message);
                return;
            }
            if (javaState == m_JavaState)
                return;
            m_JavaState = javaState;
            switch (javaState)
            {
                case "requesting":
                    m_State = State.Requesting;
                    SetStatus("اختر «بدء الآن» في نافذة إذن النظام");
                    break;
                case "recording":
                    if (m_State != State.Recording)
                    {
                        m_State = State.Recording;
                        m_StartedAt = Time.unscaledTime;
                        SetStatus("جارٍ تسجيل الشاشة (بدون ميكروفون)");
                        Debug.Log("[Record] Recording started (max " + MaxSeconds + " s)");
                    }
                    break;
                case "saved":
                    m_LastPath = SafeCallString("lastPath");
                    if (!string.IsNullOrEmpty(m_LastPath))
                    {
                        PlayerPrefs.SetString(PrefsKey, m_LastPath);
                        PlayerPrefs.Save();
                    }
                    m_State = State.Saved;
                    SetStatus("تم حفظ التسجيل على الهاتف");
                    Debug.Log("[Record] Recording saved on the phone: " + LastFileName);
                    break;
                case "error":
                    var error = SafeCallString("lastError");
                    m_State = State.Error;
                    SetStatus("تعذر التسجيل: " + error);
                    Debug.LogWarning("[Record] Recording failed: " + error);
                    break;
                default:
                    if (m_State == State.Recording || m_State == State.Requesting)
                    {
                        m_State = State.Idle;
                        SetStatus("توقف التسجيل");
                        Debug.Log("[Record] Recording ended");
                    }
                    break;
            }
#endif
        }

        /// <summary>Asks for the system's screen-capture consent, then starts recording.</summary>
        public void StartRecording()
        {
            if (!IsSupported)
            {
                SetStatus("تسجيل الشاشة متاح على أندرويد فقط");
                return;
            }
            if (m_State == State.Requesting || m_State == State.Recording)
                return;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (m_Class == null)
                    m_Class = new AndroidJavaClass("com.qadronix.recorder.QadronixRecorder");
                using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                m_Class.CallStatic("start", activity, MaxSeconds);
                m_JavaState = "requesting";
                m_State = State.Requesting;
                SetStatus("في انتظار إذن التسجيل…");
                Debug.Log("[Record] Recording requested (max " + MaxSeconds + " s)");
            }
            catch (Exception e)
            {
                m_State = State.Error;
                SetStatus("تعذر بدء التسجيل: " + e.Message);
                Debug.LogWarning("[Record] Start failed: " + e.Message);
            }
#endif
        }

        /// <summary>Stops the recording; the plug-in saves the MP4 and reports State.Saved.</summary>
        public void StopRecording()
        {
            if (m_State != State.Recording && m_State != State.Requesting)
                return;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                m_Class?.CallStatic("stop");
                Debug.Log("[Record] Stop requested");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Record] Stop failed: " + e.Message);
            }
            if (m_State == State.Requesting)
            {
                m_State = State.Idle;
                SetStatus("أُلغي التسجيل");
            }
#endif
        }

        void SetStatus(string status)
        {
            m_Status = status ?? string.Empty;
            Changed?.Invoke();
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        string SafeCallString(string method)
        {
            try
            {
                return m_Class != null ? m_Class.CallStatic<string>(method) ?? string.Empty : string.Empty;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Record] " + method + " failed: " + e.Message);
                return string.Empty;
            }
        }
#endif
    }
}
