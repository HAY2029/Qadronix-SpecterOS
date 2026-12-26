using System;
using System.IO;
using System.Threading.Tasks;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// The settings recording card, built by StereoBuilder: start/stop an Android screen recording
    /// (ScreenRecorder; the status line turns red and counts 0:00 / 2:00 while recording, no
    /// microphone) and send the saved MP4 plus session.log to the Desktop Streamer over the
    /// control port (RecordingUploadClient). The log is attached only when its strict secret check
    /// passes. The PC is found on UDP 7892 when no host launch option is set; the current six-digit
    /// LAN Trusted Mode is the default and needs no pairing code; trustedLan 0 opts into pairing.
    /// Optional launch options: host, controlPort,
    /// pairingCode. Logs [Record].
    /// </summary>
    public class RecordingCard : MonoBehaviour
    {
        const string k_IdleStatus = "سجّل الشاشة (بدون ميكروفون، حتى دقيقتين)";
        const string k_SendingStatus = "جارٍ الإرسال إلى الحاسوب…";

        [SerializeField] TMP_Text m_StatusText;
        [SerializeField] M3Button m_RecordButton;
        [SerializeField] M3Button m_SendButton;

        ScreenRecorder m_Recorder;
        bool m_Subscribed;
        bool m_Uploading;
        RecordingUploadResult m_UploadResult;
        bool m_HasMessage;
        string m_Message = string.Empty;
        string m_LastStatus;
        string m_LastRecordLabel;
        string m_LastRecordIcon;
        int m_LastSecond = -1;

        void OnEnable()
        {
            EnsureRecorder();
            Refresh();
        }

        void Start()
        {
            EnsureRecorder();
            Refresh();
        }

        void OnDisable()
        {
            if (m_Recorder != null && m_Subscribed)
                m_Recorder.Changed -= Refresh;
            m_Subscribed = false;
        }

        void Update()
        {
            EnsureRecorder();
            if (m_Recorder == null)
                return;
            if (m_Uploading && m_UploadResult != null)
            {
                var result = m_UploadResult;
                m_UploadResult = null;
                m_Uploading = false;
                m_HasMessage = true;
                m_Message = result.Message;
                Debug.Log(result.Success ? "[Record] Recording sent to the PC" : "[Record] Sending the recording failed");
                Refresh();
                return;
            }
            if (m_Recorder.IsRecording)
            {
                // The timer ticks; nothing else changes while recording.
                var second = m_Recorder.ElapsedSeconds;
                if (second != m_LastSecond)
                {
                    m_LastSecond = second;
                    Refresh();
                }
            }
        }

        void EnsureRecorder()
        {
            if (m_Recorder == null)
                m_Recorder = FindAnyObjectByType<ScreenRecorder>();
            if (m_Recorder != null && !m_Subscribed)
            {
                m_Recorder.Changed += Refresh;
                m_Subscribed = true;
            }
        }

        /// <summary>The card's Record button: asks for consent and starts, or stops a running recording.</summary>
        public void OnRecordPressed()
        {
            EnsureRecorder();
            if (m_Recorder == null)
                return;
            m_HasMessage = false;
            if (m_Recorder.IsRecording || m_Recorder.RecorderState == ScreenRecorder.State.Requesting)
                m_Recorder.StopRecording();
            else
                m_Recorder.StartRecording();
            Refresh();
        }

        /// <summary>The card's Send button: sends the latest MP4 (and a safe session.log) to the PC.</summary>
        public void OnSendPressed()
        {
            EnsureRecorder();
            if (m_Recorder == null || m_Uploading)
                return;
            m_HasMessage = false;
            if (m_Recorder.IsRecording)
            {
                ShowMessage("أوقف التسجيل أولاً ثم أرسله");
                return;
            }
            if (!m_Recorder.HasRecording)
            {
                ShowMessage("لا يوجد تسجيل بعد");
                return;
            }
            var host = LaunchOptions.GetString("host", string.Empty);
            var port = LaunchOptions.GetInt("controlPort", RecordingUploadClient.DefaultControlPort);
            var pairingCode = LaunchOptions.GetString("pairingCode", string.Empty);
            var trustedLan = LaunchOptions.GetInt("trustedLan", string.IsNullOrEmpty(pairingCode) ? 1 : 0) == 1;
            if (!trustedLan && !RecordingUpload.IsValidPairingCode(pairingCode))
            {
                ShowMessage("أدخل رمز الاقتران المكوّن من 6 أرقام في خيارات تشغيل التطبيق أولاً");
                return;
            }
            var path = m_Recorder.LastPath;
            var fileName = m_Recorder.LastFileName;
            var logPath = Path.Combine(Application.persistentDataPath, "session.log");
            m_Uploading = true;
            m_UploadResult = null;
            Refresh();
            Debug.Log("[Record] Sending the recording to the PC: " + fileName);
            Task.Run(() =>
            {
                RecordingUploadResult result;
                try
                {
                    var targetHost = host;
                    var targetPort = port;
                    if (string.IsNullOrWhiteSpace(targetHost) &&
                        RecordingUploadClient.TryDiscover(3000, out var foundHost, out var foundPort))
                    {
                        targetHost = foundHost;
                        targetPort = foundPort;
                        Debug.Log("[Record] Found PC on the LAN: " + targetHost);
                    }
                    result = RecordingUploadClient.SendRecording(targetHost, targetPort, pairingCode, trustedLan,
                        path, fileName, logPath);
                }
                catch (Exception e)
                {
                    result = new RecordingUploadResult { Success = false, Message = "تعذر الإرسال: " + e.Message };
                }
                m_UploadResult = result;
            });
        }

        void ShowMessage(string message)
        {
            m_HasMessage = true;
            m_Message = message;
            Refresh();
        }

        void Refresh()
        {
            EnsureRecorder();
            var recorder = m_Recorder;
            var status = k_IdleStatus;
            var label = "بدء التسجيل";
            var icon = "videocam";
            var recordInteractable = recorder != null;
            var sendInteractable = false;
            var recording = false;

            if (recorder == null)
            {
                status = k_IdleStatus;
            }
            else if (recorder.RecorderState == ScreenRecorder.State.Recording)
            {
                recording = true;
                var elapsed = recorder.ElapsedSeconds;
                status = $"REC — جارٍ التسجيل {elapsed / 60}:{elapsed % 60:00} / {ScreenRecorder.MaxSeconds / 60}:00 — بدون ميكروفون";
                label = "إيقاف التسجيل";
                icon = "stop";
            }
            else if (recorder.RecorderState == ScreenRecorder.State.Requesting)
            {
                status = string.IsNullOrEmpty(recorder.Status) ? "في انتظار إذن التسجيل…" : recorder.Status;
                label = "إلغاء";
                recordInteractable = true;
            }
            else
            {
                if (m_Uploading)
                    status = k_SendingStatus;
                else if (m_HasMessage)
                    status = m_Message;
                else if (!recorder.IsSupported)
                    status = "تسجيل الشاشة متاح على أندرويد فقط";
                else if (recorder.RecorderState == ScreenRecorder.State.Error)
                    status = recorder.Status;
                else if (recorder.RecorderState == ScreenRecorder.State.Saved)
                    status = "تم حفظ التسجيل على الهاتف: " + recorder.LastFileName;
                sendInteractable = recorder.HasRecording && recorder.IsSupported && !m_Uploading;
                recordInteractable = recorder.IsSupported;
            }

            if (m_StatusText != null)
            {
                if (status != m_LastStatus)
                {
                    m_LastStatus = status;
                    SetText(m_StatusText, status);
                }
                m_StatusText.color = recording ? M3Theme.Error : M3Theme.OnSurfaceVariant;
            }
            if (m_RecordButton != null)
            {
                m_RecordButton.Interactable = recordInteractable;
                if (label != m_LastRecordLabel || icon != m_LastRecordIcon)
                {
                    m_LastRecordLabel = label;
                    m_LastRecordIcon = icon;
                    SetButtonText(m_RecordButton, label);
                    m_RecordButton.Icon = icon;
                }
            }
            if (m_SendButton != null)
                m_SendButton.Interactable = sendInteractable;
        }

        static void SetText(TMP_Text text, string value)
        {
            if (text == null)
                return;
            var shown = value ?? string.Empty;
            var rtl = ArabicText.ContainsArabic(shown);
            text.isRightToLeftText = rtl;
            text.alignment = rtl ? TextAlignmentOptions.Right : TextAlignmentOptions.Center;
            text.text = rtl ? ArabicText.Shape(shown) : shown;
        }

        static void SetButtonText(M3Button button, string value)
        {
            if (button == null || button.Label == null)
                return;
            var shown = value ?? string.Empty;
            button.Text = shown;
        }
    }
}
