using System.Threading.Tasks;
using CardboardXR.Stereo;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Pins a floating world-space window using AR Foundation Spatial Anchors when ARCore/ARKit is
    /// available, and safely falls back to HUD-locked / unpinned mode when tracking is unavailable.
    /// </summary>
    public class SpatialAnchorWindow : MonoBehaviour
    {
        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] ARAnchorManager m_AnchorManager;
        [SerializeField] Transform m_Window;

        ARAnchor m_Anchor;
        Transform m_OriginalParent;
        bool m_OriginalParentCaptured;
        bool m_PendingAnchor;
        string m_AnchorStatus = "Floating";

        public bool IsAnchored => m_Anchor != null && m_Anchor.trackingState != TrackingState.None;
        public bool IsPending => m_PendingAnchor;
        public string AnchorStatus => m_AnchorStatus;

        public event System.Action<bool, string> AnchorStateChanged;

        public void Configure(Transform window, HeadPoseFusion fusion, ARAnchorManager anchorManager)
        {
            m_Window = window;
            m_Fusion = fusion;
            m_AnchorManager = anchorManager;
            CaptureOriginalParent();
        }

        void Awake()
        {
            if (m_Window == null)
                m_Window = transform;
            CaptureOriginalParent();
            ResolveDependencies();
            SessionLog.KeepTag("[Spatial]");
        }

        void Update()
        {
            // ARCore/ARKit may drop an anchor silently; revert cleanly to unpinned HUD mode.
            if (m_Anchor == null && m_AnchorStatus == "Anchored in AR")
            {
                RestoreParent();
                SetStatus(false, "HUD Fallback");
            }
            else if (m_Anchor != null && m_Fusion != null && m_Fusion.CurrentMode != HeadPoseFusion.Mode.SixDof)
            {
                Unpin("HUD Fallback");
            }
        }

        void OnDestroy()
        {
            ReleaseAnchorOnly();
        }

        public async Task<bool> TogglePinAsync()
        {
            if (m_Anchor != null || m_PendingAnchor)
            {
                Unpin("Floating");
                return false;
            }
            return await PinCurrentPoseAsync();
        }

        public async Task<bool> PinCurrentPoseAsync()
        {
            if (m_Window == null)
            {
                SetStatus(false, "No window target");
                return false;
            }
            ResolveDependencies();
            CaptureOriginalParent();

            if (!CanUseSpatialAnchors(out var fallbackReason))
            {
                SetStatus(false, fallbackReason);
                Debug.Log($"[Spatial] Anchor unavailable ({fallbackReason}); staying in HUD fallback");
                return false;
            }

            m_PendingAnchor = true;
            SetStatus(false, "Anchoring...");
            var pose = new Pose(m_Window.position, m_Window.rotation);
            try
            {
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
                var result = await m_AnchorManager.TryAddAnchorAsync(pose);
                if (this == null || !m_PendingAnchor)
                {
                    if (result.status.IsSuccess() && result.value != null && m_AnchorManager != null)
                        m_AnchorManager.TryRemoveAnchor(result.value);
                    return false;
                }
                if (!result.status.IsSuccess() || result.value == null)
                {
                    m_PendingAnchor = false;
                    SetStatus(false, "HUD Fallback");
                    Debug.LogWarning($"[Spatial] Spatial anchor failed ({result.status}); keeping window floating");
                    return false;
                }

                ReleaseAnchorOnly();
                m_Anchor = result.value;
                m_Window.SetParent(m_Anchor.transform, worldPositionStays: true);
                m_PendingAnchor = false;
                SetStatus(true, "Anchored in AR");
                Debug.Log("[Spatial] Window anchored in world space");
                return true;
#else
                await Task.CompletedTask;
                m_PendingAnchor = false;
                SetStatus(false, "HUD Fallback");
                return false;
#endif
            }
            catch (System.Exception e)
            {
                m_PendingAnchor = false;
                SetStatus(false, "HUD Fallback");
                Debug.LogWarning($"[Spatial] Spatial anchor error: {e.Message}");
                return false;
            }
        }

        public void Unpin(string reason = "Floating")
        {
            m_PendingAnchor = false;
            RestoreParent();
            ReleaseAnchorOnly();
            SetStatus(false, reason);
        }

        bool CanUseSpatialAnchors(out string reason)
        {
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
            if (m_Fusion == null || m_Fusion.CurrentMode != HeadPoseFusion.Mode.SixDof)
            {
                reason = "HUD Fallback (3DoF)";
                return false;
            }
            if (!m_Fusion.IsArTracking)
            {
                reason = "HUD Fallback (No AR)";
                return false;
            }
            if (m_AnchorManager == null || !m_AnchorManager.enabled || m_AnchorManager.subsystem == null)
            {
                reason = "HUD Fallback";
                return false;
            }
            reason = string.Empty;
            return true;
#else
            reason = "HUD Fallback";
            return false;
#endif
        }

        void ResolveDependencies()
        {
            if (m_Fusion == null)
                m_Fusion = FindAnyObjectByType<HeadPoseFusion>();
            if (m_AnchorManager == null)
                m_AnchorManager = FindAnyObjectByType<ARAnchorManager>();
        }

        void CaptureOriginalParent()
        {
            if (m_OriginalParentCaptured || m_Window == null)
                return;
            m_OriginalParent = m_Window.parent;
            m_OriginalParentCaptured = true;
        }

        void RestoreParent()
        {
            if (m_Window == null || !m_OriginalParentCaptured)
                return;
            if (m_Window.parent != m_OriginalParent)
                m_Window.SetParent(m_OriginalParent, worldPositionStays: true);
        }

        void ReleaseAnchorOnly()
        {
            if (m_Anchor == null)
                return;
            var anchor = m_Anchor;
            m_Anchor = null;
            // Only ARAnchorManager destroys an anchor GameObject (see AnchorPlacer).
            if (m_AnchorManager != null && m_AnchorManager.enabled && m_AnchorManager.subsystem != null)
                m_AnchorManager.TryRemoveAnchor(anchor);
        }

        void SetStatus(bool anchored, string status)
        {
            m_AnchorStatus = string.IsNullOrWhiteSpace(status) ? "Floating" : status;
            AnchorStateChanged?.Invoke(anchored, m_AnchorStatus);
        }
    }
}
