using UnityEngine;
using CardboardXR.Stereo;

namespace CardboardXR.Hands
{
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

        Vector3 m_StartPinchPoint;
        Vector3 m_StartPosition;
        Vector3 m_StartScale;
        Vector3 m_ReferenceScale;
        Quaternion m_StartRotation;
        float m_StartScaleFactor = 1f;
        float m_LastLoggedScale = 1f;
        bool m_Dragging;

        void Awake()
        {
            if (m_Window == null)
                m_Window = transform as RectTransform;
            if (m_Tracker == null)
                m_Tracker = FindAnyObjectByType<HandTracker>();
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

            m_StartPinchPoint = m_Tracker.PinchPoint;
            m_StartPosition = m_Window.position;
            m_StartScale = m_Window.localScale;
            m_StartScaleFactor = m_ReferenceScale.x != 0f ? m_StartScale.x / m_ReferenceScale.x : 1f;
            m_StartRotation = m_Window.rotation;
            m_LastLoggedScale = 1f;
            m_Dragging = true;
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

        /// <summary>Sets the window scale relative to its scale when this component initialized.</summary>
        public void Resize(float factor)
        {
            if (m_Window == null || float.IsNaN(factor) || float.IsInfinity(factor))
                return;
            var scale = Mathf.Clamp(factor, m_MinScale, Mathf.Max(m_MinScale, m_MaxScale));
            m_Window.localScale = m_ReferenceScale * scale;
            Debug.Log($"[Window] Scale set to {scale:F2}x");
        }

        /// <summary>Moves the window by a world-space offset in meters.</summary>
        public void MoveBy(Vector3 worldOffsetMeters)
        {
            if (m_Window == null || !IsFinite(worldOffsetMeters))
                return;
            m_Window.position += worldOffsetMeters;
            Debug.Log($"[Window] Moved to {m_Window.position}");
        }

        static bool IsFinite(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);
    }
}
