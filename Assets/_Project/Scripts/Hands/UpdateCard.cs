using CardboardXR.UI;
using TMPro;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// The AI section's Update card on the settings panel: shows this build's version, branch and
    /// commit, checks the public version.json ("تحقق من التحديث") and opens the APK link in the
    /// browser on Android ("تحميل"), or the download page on iOS ("صفحة التنزيل"). Messages:
    /// "محدّث", "يوجد إصدار جديد", "تعذر الاتصال".
    /// </summary>
    public class UpdateCard : MonoBehaviour
    {
        [SerializeField] TMP_Text m_VersionText;
        [SerializeField] TMP_Text m_BranchText;
        [SerializeField] TMP_Text m_CommitText;
        [SerializeField] TMP_Text m_StatusText;
        [SerializeField] M3Button m_CheckButton;
        [SerializeField] M3Button m_DownloadButton;

        bool m_Checking;
        string m_ApkUrl;
        string m_PageUrl;

        void OnEnable()
        {
            RefreshInfo();
            RefreshDownloadLabel();
            SetStatus(UpdateChecker.MessageIdle);
        }

        void RefreshInfo()
        {
            if (m_VersionText != null)
                m_VersionText.text = UpdateChecker.CurrentVersion;
            if (m_BranchText != null)
                m_BranchText.text = QadronixBuildInfo.Branch;
            if (m_CommitText != null)
                m_CommitText.text = QadronixBuildInfo.Commit;
        }

        bool IsIos => Application.platform == RuntimePlatform.IPhonePlayer;

        void RefreshDownloadLabel()
        {
            var label = IsIos ? "صفحة التنزيل" : "تحميل";
            if (m_DownloadButton != null && m_DownloadButton.Label != null)
            {
                m_DownloadButton.Text = label;
            }
        }

        /// <summary>The Check button: reads version.json and shows one of the three messages.</summary>
        public async void CheckForUpdate()
        {
            if (m_Checking)
                return;
            m_Checking = true;
            if (m_CheckButton != null)
                m_CheckButton.Interactable = false;
            SetStatus(UpdateChecker.MessageChecking);
            var result = await UpdateChecker.CheckAsync();
            if (this == null)
                return;
            m_Checking = false;
            if (m_CheckButton != null)
                m_CheckButton.Interactable = true;
            if (result.Manifest != null)
            {
                if (!string.IsNullOrWhiteSpace(result.Manifest.apkUrl))
                    m_ApkUrl = result.Manifest.apkUrl;
                if (!string.IsNullOrWhiteSpace(result.Manifest.pageUrl))
                    m_PageUrl = result.Manifest.pageUrl;
            }
            SetStatus(result.Message);
        }

        /// <summary>The Download button: APK link in the browser on Android, download page on iOS.</summary>
        public void Download()
        {
            var apk = string.IsNullOrWhiteSpace(m_ApkUrl) ? UpdateChecker.DefaultApkUrl : m_ApkUrl;
            var page = string.IsNullOrWhiteSpace(m_PageUrl) ? UpdateChecker.DefaultPageUrl : m_PageUrl;
            var url = UpdateChecker.ResolveDownloadUrl(IsIos, apk, page);
            if (string.IsNullOrWhiteSpace(url))
            {
                SetStatus(UpdateChecker.MessageFailed);
                return;
            }
            Application.OpenURL(url);
        }

        void SetStatus(string text)
        {
            if (m_StatusText == null)
                return;
            var shown = text ?? string.Empty;
            var rtl = ArabicText.ContainsArabic(shown);
            m_StatusText.isRightToLeftText = rtl;
            m_StatusText.alignment = rtl ? TextAlignmentOptions.Right : TextAlignmentOptions.Center;
            m_StatusText.text = rtl ? ArabicText.Shape(shown) : shown;
        }
    }
}
