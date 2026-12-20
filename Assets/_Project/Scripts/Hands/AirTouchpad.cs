using System;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>A small world-space touch surface driven by a held hand pinch.</summary>
    public class AirTouchpad : MonoBehaviour, IPinchHandler
    {
        [SerializeField] HandTracker m_Tracker;
        [SerializeField] Transform m_Head;
        [SerializeField] Vector2 m_HeadOffset = new(-0.18f, -0.2f);
        [SerializeField, Min(0.25f)] float m_Distance = 0.7f;
        [SerializeField] Vector2 m_Size = new(240f, 176f);
        [SerializeField, Min(0f)] float m_TapSlop = 8f;

        RectTransform m_Surface;
        Vector2 m_StartPosition;
        bool m_Pinching;
        bool m_Dragged;

        public event Action OnTap;
        public event Action<Vector2> OnDrag;

        void Awake()
        {
            if (m_Tracker == null)
                m_Tracker = FindAnyObjectByType<HandTracker>();
            if (m_Head == null)
            {
                var head = FindAnyObjectByType<HeadPoseFusion>();
                if (head != null)
                    m_Head = head.transform;
            }
            m_Size = Vector2.Max(Vector2.one, m_Size);
            m_Surface = M3.Canvas("Air Touchpad", transform, m_Size, m_Distance, M3Theme.SurfaceContainerHigh);
            m_Surface.gameObject.AddComponent<GazeCanvas>();
            PositionSurface();
        }

        void OnEnable() => PinchRouter.Register(this);
        void OnDisable() => PinchRouter.Unregister(this);

        void Update()
        {
            if (!m_Pinching || m_Tracker == null || !m_Tracker.IsTracking || m_Surface == null)
                return;
            var local = m_Surface.InverseTransformPoint(m_Tracker.PinchPoint);
            var point = new Vector2(local.x, local.y);
            if (!m_Dragged && Vector2.Distance(point, m_StartPosition) >= m_TapSlop)
                m_Dragged = true;
            if (m_Dragged)
                OnDrag?.Invoke(ToRelative(point));
        }

        public bool TryBeginPinch(GameObject gazeTarget, PinchSource source)
        {
            if (source != PinchSource.Hand || m_Surface == null || m_Tracker == null || !m_Tracker.IsTracking ||
                gazeTarget == null || (gazeTarget.transform != m_Surface && !gazeTarget.transform.IsChildOf(m_Surface)))
                return false;
            var local = m_Surface.InverseTransformPoint(m_Tracker.PinchPoint);
            m_StartPosition = new Vector2(local.x, local.y);
            m_Pinching = true;
            m_Dragged = false;
            return true;
        }

        public void EndPinch()
        {
            if (!m_Pinching)
                return;
            m_Pinching = false;
            if (!m_Dragged)
                OnTap?.Invoke();
        }

        void PositionSurface()
        {
            if (m_Head == null || m_Surface == null)
                return;
            var position = m_Head.TransformPoint(new Vector3(m_HeadOffset.x, m_HeadOffset.y, m_Distance));
            m_Surface.SetPositionAndRotation(position, m_Head.rotation);
        }

        public void SetVisible(bool visible)
        {
            if (m_Surface != null)
                m_Surface.gameObject.SetActive(visible);
        }

        Vector2 ToRelative(Vector2 point)
        {
            var rect = m_Surface.rect;
            return new Vector2(Mathf.Clamp01((point.x - rect.xMin) / rect.width),
                Mathf.Clamp01((point.y - rect.yMin) / rect.height));
        }
    }
}
