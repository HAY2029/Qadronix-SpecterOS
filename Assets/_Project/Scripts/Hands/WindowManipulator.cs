using UnityEngine;
using CardboardXR.Stereo;
using System.Collections;

namespace CardboardXR.Hands
{
    public enum WindowSnapPosition { Center, Left, Right, Near, Far }

    /// <summary>Lets the tracked hand move and scale a world space AR window with a held pinch.</summary>
    public class WindowManipulator : MonoBehaviour, IPinchHandler
    {
        [SerializeField] RectTransform m_Window;
        [SerializeField] HandTracker m_Tracker;
        [Tooltip("Minimum and maximum scale relative to the window's scale when this pinch begins.")]
        [SerializeField, Min(0.1f)] float m_MinScale = 0.5f;
        [SerializeField, Min(0.1f)] float m_MaxScale = 2.5f;
        [Tooltip("How quickly moving the pinched hand through the window's depth changes its scale.")]
        [SerializeField, Min(0.01f)] float m_DepthScaleSensitivity = 1.5f;
        [SerializeField] Transform m_Head;
        [SerializeField, Min(0.5f)] float m_CenterDistance = 1.6f;
        [SerializeField, Min(0.1f)] float m_SideOffset = 0.55f;
        [SerializeField, Min(0.5f)] float m_NearDistance = 1f;
        [SerializeField, Min(0.5f)] float m_FarDistance = 2.4f;
        [SerializeField, Min(0.05f)] float m_SnapDuration = 0.2f;

        Vector3 m_StartPinchPoint;
        Vector3 m_StartPosition;
        Vector3 m_StartScale;
        Vector3 m_ReferenceScale;
        Quaternion m_StartRotation;
        float m_StartScaleFactor = 1f;
        float m_LastLoggedScale = 1f;
        bool m_Dragging;
        Coroutine m_SnapTransition;

        public bool IsDragging => m_Dragging;
        public event System.Action DragStarted;

        void Awake()
        {
            if (m_Window == null)
                m_Window = transform as RectTransform;
            if (m_Tracker == null)
                m_Tracker = FindAnyObjectByType<HandTracker>();
            if (m_Head == null)
            {
                var head = FindAnyObjectByType<HeadPoseFusion>();
                if (head != null)
                    m_Head = head.transform;
            }
            if (m_Window != null)
                m_ReferenceScale = m_Window.localScale;
            SessionLog.KeepTag("[Window]");
        }

        void OnEnable() => PinchRouter.Register(this);

        void OnDisable() => PinchRouter.Unregister(this);

        void Update()
        {
            if (!m_Dragging || m_Window == null || m_Tracker == null || !m_Tracker.IsTracking)
                return;

            var delta = m_Tracker.PinchPoint - m_StartPinchPoint;
            var right = m_StartRotation * Vector3.right;
            var up = m_StartRotation * Vector3.up;
            var normal = m_StartRotation * Vector3.forward;
            m_Window.position = m_StartPosition + right * Vector3.Dot(delta, right) + up * Vector3.Dot(delta, up);

            var depth = Vector3.Dot(delta, normal);
            var scale = Mathf.Clamp(m_StartScaleFactor * Mathf.Exp(depth * m_DepthScaleSensitivity), m_MinScale,
                Mathf.Max(m_MinScale, m_MaxScale));
            m_Window.localScale = m_ReferenceScale * scale;
            if (Mathf.Abs(scale - m_LastLoggedScale) >= 0.1f)
            {
                m_LastLoggedScale = scale;
                Debug.Log($"[Window] Scale changed to {scale:F2}x");
            }
        }

        public bool TryBeginPinch(GameObject gazeTarget, PinchSource source)
        {
            if (source != PinchSource.Hand || m_Window == null || m_Tracker == null || !m_Tracker.IsTracking ||
                gazeTarget == null || (gazeTarget.transform != m_Window && !gazeTarget.transform.IsChildOf(m_Window)))
                return false;

            StopSnapTransition();
            m_StartPinchPoint = m_Tracker.PinchPoint;
            m_StartPosition = m_Window.position;
            m_StartScale = m_Window.localScale;
            m_StartScaleFactor = m_ReferenceScale.x != 0f ? m_StartScale.x / m_ReferenceScale.x : 1f;
            m_StartRotation = m_Window.rotation;
            m_LastLoggedScale = 1f;
            m_Dragging = true;
            DragStarted?.Invoke();
            Debug.Log("[Window] Pinch drag started");
            return true;
        }

        public void EndPinch()
        {
            if (!m_Dragging)
                return;
            m_Dragging = false;
            if (m_Window == null)
                return;
            var scale = m_StartScale.x != 0f ? m_Window.localScale.x / m_StartScale.x : 1f;
            Debug.Log($"[Window] Pinch drag ended at {m_Window.position}, scale {scale:F2}x");
        }

        /// <summary>Overrides the baseline scale used by resize and pinch-zoom calculations (e.g., before M3Fade animates).</summary>
        public void SetReferenceScale(Vector3 referenceScale)
        {
            if (!IsFinite(referenceScale) || referenceScale.x <= 0f || referenceScale.y <= 0f || referenceScale.z <= 0f)
                return;
            m_ReferenceScale = referenceScale;
        }

        /// <summary>Stops any active smooth snap animation and clears dragging state.</summary>
        public void StopActiveTransition()
        {
            StopSnapTransition();
            m_Dragging = false;
        }

        /// <summary>Sets the window scale relative to its scale when this component initialized.</summary>
        public void Resize(float factor)
        {
            if (m_Window == null || float.IsNaN(factor) || float.IsInfinity(factor))
                return;
            StopSnapTransition();
            var scale = Mathf.Clamp(factor, m_MinScale, Mathf.Max(m_MinScale, m_MaxScale));
            m_Window.localScale = m_ReferenceScale * scale;
            Debug.Log($"[Window] Scale set to {scale:F2}x");
        }

        /// <summary>Moves the window by a world-space offset in meters.</summary>
        public void MoveBy(Vector3 worldOffsetMeters)
        {
            if (m_Window == null || !IsFinite(worldOffsetMeters))
                return;
            StopSnapTransition();
            m_Window.position += worldOffsetMeters;
            Debug.Log($"[Window] Moved to {m_Window.position}");
        }

        /// <summary>Places the window immediately in the center of the user's current view.</summary>
        public void RecenterInFrontOfUser()
        {
            if (!TryGetSnapTarget(WindowSnapPosition.Center, out var position, out var rotation))
                return;
            StopSnapTransition();
            m_Dragging = false;
            m_Window.SetPositionAndRotation(position, rotation);
            Debug.Log("[Window] Recentered in front of the user");
        }

        /// <summary>Smoothly moves the window to a near, far, centered, left, or right pose.</summary>
        public void SnapTo(WindowSnapPosition snapPosition)
        {
            if (!TryGetSnapTarget(snapPosition, out var position, out var rotation))
                return;
            StopSnapTransition();
            m_Dragging = false;
            m_SnapTransition = StartCoroutine(SmoothSnap(position, rotation));
            Debug.Log($"[Window] Snapping to {snapPosition}");
        }

        bool TryGetSnapTarget(WindowSnapPosition snapPosition, out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = default;
            if (m_Window == null)
                return false;
            if (m_Head == null && FindAnyObjectByType<HeadPoseFusion>() is { } head)
                m_Head = head.transform;
            if (m_Head == null)
                return false;

            var distance = snapPosition switch
            {
                WindowSnapPosition.Near => m_NearDistance,
                WindowSnapPosition.Far => m_FarDistance,
                _ => m_CenterDistance,
            };
            var sideOffset = Mathf.Max(m_SideOffset, m_Window.rect.width * m_Window.lossyScale.x * 0.5f + 0.15f);
            var side = snapPosition switch
            {
                WindowSnapPosition.Left => -sideOffset,
                WindowSnapPosition.Right => sideOffset,
                _ => 0f,
            };
            position = m_Head.TransformPoint(new Vector3(side, 0f, distance));
            rotation = m_Head.rotation;
            return true;
        }

        IEnumerator SmoothSnap(Vector3 targetPosition, Quaternion targetRotation)
        {
            var startPosition = m_Window.position;
            var startRotation = m_Window.rotation;
            var elapsed = 0f;
            var duration = Mathf.Max(0.05f, m_SnapDuration);
            while (elapsed < duration && m_Window != null)
            {
                elapsed += Time.unscaledDeltaTime;
                var t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / duration));
                m_Window.SetPositionAndRotation(Vector3.LerpUnclamped(startPosition, targetPosition, t),
                    Quaternion.Slerp(startRotation, targetRotation, t));
                yield return null;
            }
            if (m_Window != null)
                m_Window.SetPositionAndRotation(targetPosition, targetRotation);
            m_SnapTransition = null;
        }

        void StopSnapTransition()
        {
            if (m_SnapTransition == null)
                return;
            StopCoroutine(m_SnapTransition);
            m_SnapTransition = null;
        }

        static bool IsFinite(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);
    }
}
