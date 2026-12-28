using System.Threading.Tasks;
using CardboardXR.Stereo;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Pins a floating world-space window using AR Foundation Spatial Anchors when ARCore/ARKit is
    /// available, and safely falls back to unpinned floating/HUD mode when tracking is unavailable.
    /// </summary>
    public class SpatialAnchorWindow : MonoBehaviour
    {
        public const string StatusFloating = "Floating";
        public const string StatusAnchoring = "Anchoring...";
        public const string StatusAnchored = "Anchored in AR";
        public const string StatusLimited = "Tracking Limited";
        public const string StatusFallback = "HUD Fallback";
        public const string StatusFallback3Dof = "HUD Fallback (3DoF)";
        public const string StatusFallbackNoAr = "HUD Fallback (No AR)";

        const float k_LostTrackingGraceSeconds = 2f;
        const float k_RecoverSmoothTime = 0.25f;
        const float k_RecoverRate = 10f;
        const float k_RecoverSettle = 0.001f;

        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] ARAnchorManager m_AnchorManager;
        [SerializeField] Transform m_Window;

        ARAnchor m_Anchor;
        Transform m_OriginalParent;
        bool m_OriginalParentCaptured;
        bool m_PendingAnchor;
        float m_LostTrackingSince = -1f;
        string m_AnchorStatus = StatusFloating;
        // Local pose on the anchor, kept so a recovered anchor can ease the window back without a jump.
        Vector3 m_PinLocalPosition;
        Quaternion m_PinLocalRotation = Quaternion.identity;
        bool m_Recovering;
        Vector3 m_RecoverVelocity;

        public bool IsAnchored => m_Anchor != null && GetTrackingState(m_Anchor) != TrackingState.None;
        public bool HasActiveAnchor => m_Anchor != null || m_PendingAnchor;
        public bool IsTrackingLimited => m_Anchor != null && GetTrackingState(m_Anchor) == TrackingState.Limited;
        public bool IsPending => m_PendingAnchor;
        public string AnchorStatus => m_AnchorStatus;

        public event System.Action<bool, string> AnchorStateChanged;

        public void Configure(Transform window, HeadPoseFusion fusion, ARAnchorManager anchorManager)
        {
            var windowChanged = m_Window != window;
            m_Window = window;
            m_Fusion = fusion;
            m_AnchorManager = anchorManager;
            if (windowChanged)
                m_OriginalParentCaptured = false;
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
            if (m_Anchor == null)
            {
                m_LostTrackingSince = -1f;
                if (m_AnchorStatus == StatusAnchored || m_AnchorStatus == StatusLimited)
                {
                    RestoreParent();
                    SetStatus(false, StatusFallback);
                }
                return;
            }

            if (m_Fusion != null && m_Fusion.CurrentMode != HeadPoseFusion.Mode.SixDof)
            {
                Unpin(StatusFallback3Dof);
                return;
            }

#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
            var trackingState = m_Anchor.trackingState;
            var arHealthy = m_Fusion == null || m_Fusion.IsArTracking;
            if (trackingState == TrackingState.Tracking && arHealthy)
            {
                m_LostTrackingSince = -1f;
                if (m_AnchorStatus != StatusAnchored)
                {
                    // The anchor may have jumped while it was limited: ease the window to its pose.
                    if (m_AnchorStatus == StatusLimited)
                    {
                        m_Recovering = true;
                        m_RecoverVelocity = Vector3.zero;
                    }
                    SetStatus(true, StatusAnchored);
                }
                return;
            }

            if (trackingState == TrackingState.Limited && arHealthy)
            {
                m_LostTrackingSince = -1f;
                if (m_AnchorStatus != StatusLimited)
                    SetStatus(true, StatusLimited);
                return;
            }

            if (m_LostTrackingSince < 0f)
            {
                m_LostTrackingSince = Time.unscaledTime;
                if (m_AnchorStatus != StatusLimited)
                    SetStatus(true, StatusLimited);
            }
            else if (Time.unscaledTime - m_LostTrackingSince >= k_LostTrackingGraceSeconds)
            {
                Unpin(arHealthy ? StatusFallback : StatusFallbackNoAr);
            }
#else
            Unpin(StatusFallback);
#endif
        }

        void LateUpdate()
        {
            if (!m_Recovering || m_Window == null || m_Anchor == null || m_Window.parent != m_Anchor.transform)
            {
                m_Recovering = false;
                return;
            }
            var dt = Time.unscaledDeltaTime;
            var anchor = m_Anchor.transform;
            var targetPosition = anchor.TransformPoint(m_PinLocalPosition);
            var targetRotation = anchor.rotation * m_PinLocalRotation;
            m_Window.position = Vector3.SmoothDamp(m_Window.position, targetPosition, ref m_RecoverVelocity,
                k_RecoverSmoothTime, Mathf.Infinity, dt);
            m_Window.rotation = Quaternion.Slerp(m_Window.rotation, targetRotation, SpatialStability.SmoothAlpha(k_RecoverRate, dt));
            if ((m_Window.position - targetPosition).sqrMagnitude <= k_RecoverSettle * k_RecoverSettle)
            {
                m_Window.SetPositionAndRotation(targetPosition, targetRotation);
                m_Recovering = false;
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
                Unpin(StatusFloating);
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
            m_LostTrackingSince = -1f;
            SetStatus(false, StatusAnchoring);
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
                    SetStatus(false, StatusFallback);
                    Debug.LogWarning($"[Spatial] Spatial anchor failed ({result.status}); keeping window floating");
                    return false;
                }

                ReleaseAnchorOnly();
                m_Anchor = result.value;
                m_Window.SetParent(m_Anchor.transform, worldPositionStays: true);
                m_PinLocalPosition = m_Window.localPosition;
                m_PinLocalRotation = m_Window.localRotation;
                m_Recovering = false;
                m_PendingAnchor = false;
                var initialState = m_Anchor.trackingState == TrackingState.Limited ? StatusLimited : StatusAnchored;
                SetStatus(true, initialState);
                Debug.Log("[Spatial] Window anchored in world space");
                return true;
#else
                await Task.CompletedTask;
                m_PendingAnchor = false;
                SetStatus(false, StatusFallback);
                return false;
#endif
            }
            catch (System.Exception e)
            {
                if (this == null)
                    return false;
                m_PendingAnchor = false;
                SetStatus(false, StatusFallback);
                Debug.LogWarning($"[Spatial] Spatial anchor error: {e.Message}");
                return false;
            }
        }

        public void Unpin(string reason = StatusFloating)
        {
            m_PendingAnchor = false;
            m_LostTrackingSince = -1f;
            m_Recovering = false;
            m_RecoverVelocity = Vector3.zero;
            RestoreParent();
            ReleaseAnchorOnly();
            SetStatus(false, reason);
        }

        bool CanUseSpatialAnchors(out string reason)
        {
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
            if (m_Fusion == null || m_Fusion.CurrentMode != HeadPoseFusion.Mode.SixDof)
            {
                reason = StatusFallback3Dof;
                return false;
            }
            if (!m_Fusion.IsArTracking)
            {
                reason = StatusFallbackNoAr;
                return false;
            }
            if (m_AnchorManager == null || !m_AnchorManager.enabled || m_AnchorManager.subsystem == null)
            {
                reason = StatusFallback;
                return false;
            }
            reason = string.Empty;
            return true;
#else
            reason = StatusFallback;
            return false;
#endif
        }

        static TrackingState GetTrackingState(ARAnchor anchor)
        {
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
            return anchor != null ? anchor.trackingState : TrackingState.None;
#else
            return TrackingState.None;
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
#if UNITY_ANDROID || UNITY_IOS || UNITY_EDITOR
            // Only ARAnchorManager destroys an anchor GameObject (see AnchorPlacer).
            if (m_AnchorManager != null && m_AnchorManager.enabled && m_AnchorManager.subsystem != null)
                m_AnchorManager.TryRemoveAnchor(anchor);
#endif
        }

        void SetStatus(bool anchored, string status)
        {
            m_AnchorStatus = string.IsNullOrWhiteSpace(status) ? StatusFloating : status;
            AnchorStateChanged?.Invoke(anchored, m_AnchorStatus);
        }
    }
}
