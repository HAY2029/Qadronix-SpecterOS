using System.Collections;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace CardboardXR.Stereo
{
    public enum BackgroundMode
    {
        Passthrough,
        Virtual
    }

    /// <summary>Switches between the AR camera feed and a virtual camera background.</summary>
    public class BackgroundModeController : MonoBehaviour
    {
        const string k_PreferencesKey = "BackgroundMode";

        [SerializeField] Camera m_Camera;
        [SerializeField] ARCameraManager m_CameraManager;
        [SerializeField] ARCameraBackground m_CameraBackground;
        // The project renders passthrough with its own stereo-aware controller. When present, it
        // owns camera frames and virtual-environment visibility instead of ARCameraBackground.
        [SerializeField] PassthroughController m_PassthroughController;
        [Tooltip("Optional skybox used in Virtual mode. If empty, the camera uses a solid color.")]
        [SerializeField] Material m_VirtualSkybox;
        [SerializeField] Color m_VirtualBackgroundColor = new Color(0.08f, 0.1f, 0.16f, 1f);

        CameraClearFlags m_OriginalClearFlags;
        Color m_OriginalBackgroundColor;
        Material m_OriginalSkybox;
        bool m_OriginalSkyboxCaptured;

        public BackgroundMode CurrentMode { get; private set; } = BackgroundMode.Virtual;

        void Awake()
        {
            if (m_Camera == null)
                m_Camera = GetComponent<Camera>();
            if (m_CameraManager == null && m_Camera != null)
                m_CameraManager = m_Camera.GetComponent<ARCameraManager>();
            if (m_CameraBackground == null && m_Camera != null)
                m_CameraBackground = m_Camera.GetComponent<ARCameraBackground>();
            if (m_PassthroughController == null)
                m_PassthroughController = FindAnyObjectByType<PassthroughController>();

            if (m_Camera != null)
            {
                m_OriginalClearFlags = m_Camera.clearFlags;
                m_OriginalBackgroundColor = m_Camera.backgroundColor;
            }
            m_OriginalSkybox = RenderSettings.skybox;
            m_OriginalSkyboxCaptured = true;
        }

        IEnumerator Start()
        {
            // Let the app's own passthrough startup and demo requirements settle first. If the user
            // has never chosen this mode, preserve that established startup state.
            yield return null;
            if (!PlayerPrefs.HasKey(k_PreferencesKey) && m_PassthroughController != null)
            {
                CurrentMode = m_PassthroughController.IsOn ? BackgroundMode.Passthrough : BackgroundMode.Virtual;
                PlayerPrefs.SetInt(k_PreferencesKey, (int)CurrentMode);
                PlayerPrefs.Save();
                yield break;
            }
            var saved = PlayerPrefs.GetInt(k_PreferencesKey, (int)BackgroundMode.Virtual);
            if (!System.Enum.IsDefined(typeof(BackgroundMode), saved))
                saved = (int)BackgroundMode.Passthrough;
            SetMode((BackgroundMode)saved);
        }

        public void SetMode(BackgroundMode mode)
        {
            if (!System.Enum.IsDefined(typeof(BackgroundMode), mode))
            {
                Debug.LogWarning($"[Stereo] Ignored unknown background mode value {(int)mode}");
                return;
            }

            var passthrough = mode == BackgroundMode.Passthrough;
            CurrentMode = mode;
            if (m_PassthroughController != null)
            {
                m_PassthroughController.Choose(passthrough);
                PlayerPrefs.SetInt(k_PreferencesKey, (int)mode);
                PlayerPrefs.Save();
                Debug.Log($"[Stereo] Background mode: {mode}");
                return;
            }
            if (m_CameraManager != null)
                m_CameraManager.enabled = passthrough;
            if (m_CameraBackground != null)
                m_CameraBackground.enabled = passthrough;

            if (m_Camera != null)
            {
                if (passthrough)
                {
                    m_Camera.clearFlags = m_OriginalClearFlags;
                    m_Camera.backgroundColor = m_OriginalBackgroundColor;
                }
                else if (m_VirtualSkybox != null)
                {
                    RenderSettings.skybox = m_VirtualSkybox;
                    m_Camera.clearFlags = CameraClearFlags.Skybox;
                }
                else
                {
                    m_Camera.clearFlags = CameraClearFlags.SolidColor;
                    m_Camera.backgroundColor = m_VirtualBackgroundColor;
                }
            }

            if (passthrough && m_OriginalSkyboxCaptured)
                RenderSettings.skybox = m_OriginalSkybox;

            PlayerPrefs.SetInt(k_PreferencesKey, (int)mode);
            PlayerPrefs.Save();
            Debug.Log($"[Stereo] Background mode: {mode}");
        }
    }
}
