using System;
using System.Globalization;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Floating M3 touch surface driven by a held hand pinch. Moves a relative cursor (sensitivity,
    /// simple acceleration, smoothing): tap = left click, fast double tap = double click, movement past
    /// the tap slop = real press-and-hold drag (MOUSE_DOWN once, cursor moves, MOUSE_UP on every exit
    /// path). It also has a side
    /// scroll strip and a visible Right Click button, because one-hand pinch tracking cannot tell two
    /// fingers apart. When remote control is off, the cursor moves the in-AR gaze ray instead.
    /// </summary>
    public class AirTouchpad : MonoBehaviour, IPinchHandler
    {
        public const float DoubleTapSeconds = 0.28f;
        public const float LongPressSeconds = 0.30f;
        public const float ScrollStepSize = 0.085f;
        public const int ScrollNotch = 120;
        const float k_CursorAreaHalfWidth = 142f;
        const float k_CursorAreaCenterY = 10f;
        const float k_CursorAreaHalfHeight = 86f;
        const float k_ScrollAreaMinX = 0.78f;
        const float k_ScrollVisualRange = 60f;
        const float k_RippleSeconds = 0.3f;
        const float k_RecenterRate = 12f;

        static readonly Vector2 k_CanvasSize = new(340f, 240f);
        static readonly Color k_BorderColor = M3Theme.GlassBorder;
        static readonly Color k_FillColor = M3Theme.PanelFillSoft;
        static readonly Color k_StripColor = M3Theme.ChipFill;
        static readonly Color k_ThumbColor = M3Theme.FocusBorder;
        static readonly Color k_CursorColor = M3Theme.FocusBorder;
        static readonly Color k_TouchColor = M3Theme.TouchHighlight;
        static readonly Color k_RippleColor = M3Theme.PrimaryRipple;

        [SerializeField] HandTracker m_Tracker;
        [SerializeField] Transform m_Head;
        [SerializeField] GazePointer m_Gaze;
        [Tooltip("Below the main window, in the keyboard's place, relative to the head: x right, y up (meters).")]
        [SerializeField] Vector2 m_HeadOffset = new(0f, WindowLayout.TouchpadOffsetY);
        [SerializeField, Min(0.25f)] float m_Distance = WindowLayout.TouchpadDistance;
        [SerializeField, Min(0.1f)] float m_Sensitivity = 1.4f;
        [SerializeField, Min(0f)] float m_Acceleration = 0.35f;
        [SerializeField, Min(0.5f)] float m_CursorSmoothing = 24f;
        [SerializeField, Min(0f)] float m_TapSlop = 8f;

        RectTransform m_Surface;
        SpatialWindow m_Spatial;
        Image m_CursorDot;
        Image m_TouchDot;
        Image m_Ripple;
        RectTransform m_ScrollThumb;
        Vector2 m_Cursor = new(0.5f, 0.5f);
        Vector2 m_CursorVisual = new(0.5f, 0.5f);
        Vector2 m_StartPosition;
        Vector2 m_LastPoint;
        bool m_Pinching;
        bool m_Dragged;
        bool m_MouseDownSent;
        bool m_ScrollDrag;
        bool m_IsVisible;
        float m_PinchStartedAt;
        float m_PendingTapAt = -1f;
        float m_ScrollAccumulator;
        float m_ScrollVisual;
        float m_RippleStartedAt = -1f;
        bool m_RayOverridden;
        bool m_Moving;
        Vector3 m_TargetPosition;
        Quaternion m_TargetRotation;

        /// <summary>Raised on a tap (kept for existing listeners; the touchpad itself sends the click).</summary>
        public event Action OnTap;
        /// <summary>Raised with the new normalized cursor position while dragging.</summary>
        public event Action<Vector2> OnDrag;

        public bool IsVisible => m_IsVisible;
        public bool IsDragging => m_Pinching && m_Dragged;
        public Vector2 Cursor => m_Cursor;

        // --- Pure helpers, checked by EditMode tests ---

        /// <summary>Maps a local point on the surface to 0..1 inside its rect. Pure.</summary>
        public static Vector2 ToRelative(Vector2 local, Rect rect)
        {
            if (rect.width <= 0f || rect.height <= 0f)
                return Vector2.zero;
            return new Vector2(Mathf.Clamp01((local.x - rect.xMin) / rect.width),
                Mathf.Clamp01((local.y - rect.yMin) / rect.height));
        }

        /// <summary>
        /// Moves the normalized cursor by a relative delta: sensitivity scales the movement and a small
        /// speed-based acceleration curve speeds up fast swipes. The result stays inside 0..1. Pure.
        /// </summary>
        public static Vector2 ApplyRelative(Vector2 cursor, Vector2 deltaNormalized, float sensitivity,
            float acceleration, float deltaTime)
        {
            if (deltaTime <= 0f)
                deltaTime = 1f / 72f;
            var speed = deltaNormalized.magnitude / deltaTime;
            var gain = 1f + Mathf.Max(0f, acceleration) * Mathf.Min(speed, 20f);
            var next = cursor + deltaNormalized * Mathf.Max(0f, sensitivity) * gain;
            return new Vector2(Mathf.Clamp01(next.x), Mathf.Clamp01(next.y));
        }

        /// <summary>Turns an accumulated scroll delta into whole notches and keeps the remainder. Pure.</summary>
        public static int ConsumeScrollSteps(ref float accumulator, float delta, float stepSize)
        {
            if (stepSize <= 1e-5f)
                return 0;
            accumulator += delta;
            var steps = (int)(accumulator / stepSize);
            accumulator -= steps * stepSize;
            return steps;
        }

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
            if (m_Gaze == null)
                m_Gaze = FindAnyObjectByType<GazePointer>();
            Build();
            PositionSurface(instant: true);
            m_Spatial = m_Surface.gameObject.AddComponent<SpatialWindow>();
            m_Spatial.Configure(WindowRegistry.TouchpadId, m_Surface, m_Head);
            // The touchpad sits fixed beside the keyboard, so it has no saved pose; it only recenters.
            m_Spatial.PersistPose = false;
            m_Spatial.RecenterRequested += RecenterInFrontOfUser;
            WindowDeck.Register(WindowRegistry.TouchpadId, "Touchpad", "touch_app", WindowDeck.InputGroup,
                () => m_IsVisible, () => SetVisible(true), () => SetVisible(false));
            // Starts minimized to its Dock icon: the keyboard takes the space under the main window.
            SetVisible(false);
            SessionLog.KeepTag("[Touchpad]");
        }

        void OnDestroy()
        {
            WindowDeck.Unregister(WindowRegistry.TouchpadId);
        }

        void Build()
        {
            // No filled canvas: only a hollow light border ring, so the glass body has nothing behind
            // it and the real world shows through at high transparency.
            m_Surface = M3.Canvas("Air Touchpad", transform, k_CanvasSize, m_Distance);
            m_Surface.gameObject.AddComponent<GazeCanvas>();
            var frame = M3.Surface("Touch Border", m_Surface, Vector2.zero, k_CanvasSize, k_BorderColor,
                M3Theme.k_ShapePanel);
            GlassTheme.ApplyRing(frame, M3Theme.k_ShapePanel);
            var bodyImage = M3.Surface("Touch Surface", m_Surface, Vector2.zero,
                new Vector2(k_CanvasSize.x - 4f, k_CanvasSize.y - 4f), k_FillColor, M3Theme.k_ShapePanel - 1f,
                raycastTarget: true);
            GlassTheme.Register(bodyImage, k_FillColor);
            GlassTheme.AddSoftShadow(bodyImage.rectTransform, M3Theme.k_ShapePanel, spread: 4f);
            var body = bodyImage.rectTransform;

            M3.Surface("Scroll Track", body, new Vector2(150f, 10f), new Vector2(14f, 180f), k_StripColor,
                M3Theme.k_ShapeFull);
            m_ScrollThumb = M3.Surface("Scroll Thumb", body, new Vector2(150f, 10f), new Vector2(14f, 44f), k_ThumbColor,
                M3Theme.k_ShapeFull).rectTransform;

            m_Ripple = M3.Surface("Tap Ripple", body, Vector2.zero, new Vector2(36f, 36f), k_RippleColor,
                M3Theme.k_ShapeFull);
            m_Ripple.gameObject.SetActive(false);
            m_TouchDot = M3.Surface("Finger Dot", body, Vector2.zero, new Vector2(26f, 26f), k_TouchColor,
                M3Theme.k_ShapeFull);
            m_TouchDot.gameObject.SetActive(false);
            m_CursorDot = M3.Surface("Cursor", body, Vector2.zero, new Vector2(14f, 14f), k_CursorColor,
                M3Theme.k_ShapeFull);

            M3.Button("Right Click", m_Surface, "R-Click", M3Button.Variant.Tonal, new Vector2(96f, -100f),
                RightClick, width: 104f);
            M3.IconButton("Touchpad Minimize", m_Surface, "minimize", M3Button.Variant.Tonal,
                new Vector2(-132f, 98f), Minimize, 36f);
            M3.IconButton("Touchpad Close", m_Surface, "close", M3Button.Variant.Tonal,
                new Vector2(-90f, 98f), Close, 36f);
            UpdateCursorVisual(0f);
        }

        void Update()
        {
            var dt = Time.unscaledDeltaTime;
            UpdatePendingTap();
            UpdateRipple();
            UpdateScrollVisual(dt);
            if (!InputHub.RemoteControlEnabled)
                ReleaseMouseButton();
            if (m_Pinching && (m_Tracker == null || !m_Tracker.IsTracking || m_Surface == null))
                CancelPinch();
            if (m_Pinching && m_Tracker != null && m_Tracker.IsTracking && m_Surface != null)
            {
                var local = LocalPoint();
                var area = new Vector2(2f * k_CursorAreaHalfWidth, 2f * k_CursorAreaHalfHeight);
                var delta = local - m_LastPoint;
                m_LastPoint = local;
                if (m_TouchDot != null)
                    m_TouchDot.rectTransform.anchoredPosition = local;
                if (!m_Dragged && Vector2.Distance(local, m_StartPosition) >= m_TapSlop)
                    m_Dragged = true;
                if (m_ScrollDrag)
                {
                    var steps = ConsumeScrollSteps(ref m_ScrollAccumulator, delta.y / area.y, ScrollStepSize);
                    if (steps != 0)
                    {
                        SendRemote(string.Format(CultureInfo.InvariantCulture, "SCROLL {0}", steps * ScrollNotch));
                        m_ScrollVisual = Mathf.Clamp(m_ScrollVisual + steps * 0.35f, -1f, 1f);
                    }
                }
                else if (m_Dragged)
                {
                    PressMouseButton();
                    // Movement is relative (the delta of the hand), never the finger's absolute place.
                    var normalized = new Vector2(delta.x / area.x, delta.y / area.y);
                    var previous = m_Cursor;
                    m_Cursor = ApplyRelative(m_Cursor, normalized, m_Sensitivity, m_Acceleration, dt);
                    if ((m_Cursor - previous).sqrMagnitude > 1e-10f)
                    {
                        OnDrag?.Invoke(m_Cursor);
                        SendCursor();
                    }
                }
            }
            UpdateCursorVisual(dt);
            UpdateInArPointer();
        }

        void LateUpdate()
        {
            if (!m_Moving || m_Surface == null)
                return;
            var dt = Time.unscaledDeltaTime;
            var alpha = SpatialStability.SmoothAlpha(k_RecenterRate, dt);
            var pos = Vector3.Lerp(m_Surface.position, m_TargetPosition, alpha);
            var rot = Quaternion.Slerp(m_Surface.rotation, m_TargetRotation, alpha);
            m_Surface.SetPositionAndRotation(pos, rot);
            if ((pos - m_TargetPosition).sqrMagnitude <= 1e-6f)
            {
                m_Surface.SetPositionAndRotation(m_TargetPosition, m_TargetRotation);
                m_Moving = false;
            }
        }

        public bool TryBeginPinch(GameObject gazeTarget, PinchSource source)
        {
            if (!m_IsVisible || source != PinchSource.Hand || m_Surface == null || m_Tracker == null || !m_Tracker.IsTracking ||
                gazeTarget == null || (gazeTarget.transform != m_Surface && !gazeTarget.transform.IsChildOf(m_Surface)))
                return false;
            var local = LocalPoint();
            m_StartPosition = local;
            m_LastPoint = local;
            m_Pinching = true;
            m_Dragged = false;
            m_PinchStartedAt = Time.unscaledTime;
            m_ScrollAccumulator = 0f;
            m_ScrollDrag = IsOverScroll(local);
            if (m_TouchDot != null)
            {
                m_TouchDot.gameObject.SetActive(true);
                m_TouchDot.rectTransform.anchoredPosition = local;
            }
            return true;
        }

        public void EndPinch()
        {
            if (!m_Pinching)
                return;
            m_Pinching = false;
            ReleaseMouseButton();
            if (m_TouchDot != null)
                m_TouchDot.gameObject.SetActive(false);
            var held = Time.unscaledTime - m_PinchStartedAt;
            if (!m_ScrollDrag && !m_Dragged && held < LongPressSeconds)
                RegisterTap();
        }

        /// <summary>The visible Right Click button: the one-hand pinch pipeline cannot detect a second finger.</summary>
        public void RightClick()
        {
            TriggerRipple(CursorLocal());
            SendRemote("CLICK_RIGHT");
        }

        void RegisterTap()
        {
            OnTap?.Invoke();
            var point = CursorLocal();
            TriggerRipple(point);
            if (!InputHub.RemoteControlEnabled)
            {
                // In AR the cursor drives the gaze ray, so a tap clicks what the cursor points at.
                if (m_Gaze != null)
                {
                    m_Gaze.TriggerDown();
                    m_Gaze.TriggerUp();
                }
                return;
            }
            var now = Time.unscaledTime;
            if (m_PendingTapAt >= 0f && now - m_PendingTapAt <= DoubleTapSeconds)
            {
                m_PendingTapAt = -1f;
                SendRemote("DOUBLE_CLICK");
                return;
            }
            m_PendingTapAt = now;
        }

        void UpdatePendingTap()
        {
            if (m_PendingTapAt < 0f)
                return;
            if (Time.unscaledTime - m_PendingTapAt < DoubleTapSeconds)
                return;
            m_PendingTapAt = -1f;
            SendRemote("CLICK_LEFT");
        }

        bool SendRemote(string command) => InputHub.RemoteControlEnabled && InputHub.SendRemoteCommand(command);

        // Sends MOUSE_DOWN once per drag: later frames only move the cursor.
        void PressMouseButton()
        {
            if (m_MouseDownSent || m_ScrollDrag || !InputHub.RemoteControlEnabled)
                return;
            m_MouseDownSent = SendRemote("MOUSE_DOWN");
        }

        // Always send MOUSE_UP if a press was sent, even after remote control turned off, so Windows
        // never keeps the left button held. SendRemoteCommand is used directly to bypass the enabled check.
        void ReleaseMouseButton()
        {
            if (!m_MouseDownSent)
                return;
            m_MouseDownSent = false;
            InputHub.SendRemoteCommand("MOUSE_UP");
        }

        // Tracking loss or a hidden panel ends the gesture without a tap.
        void CancelPinch()
        {
            ReleaseMouseButton();
            m_Pinching = false;
            m_Dragged = false;
            m_ScrollDrag = false;
            m_PendingTapAt = -1f;
            if (m_TouchDot != null)
                m_TouchDot.gameObject.SetActive(false);
        }

        void SendCursor()
        {
            if (!InputHub.RemoteControlEnabled)
                return;
            InputHub.SendRemoteCommand(string.Format(CultureInfo.InvariantCulture, "MOUSE_MOVE {0:F4} {1:F4}",
                m_Cursor.x, 1f - m_Cursor.y));
        }

        Vector2 LocalPoint()
        {
            var local = m_Surface.InverseTransformPoint(m_Tracker.PinchPoint);
            return new Vector2(local.x, local.y);
        }

        Vector2 CursorLocal() => new(
            Mathf.Lerp(-k_CursorAreaHalfWidth, k_CursorAreaHalfWidth, m_CursorVisual.x),
            k_CursorAreaCenterY + Mathf.Lerp(-k_CursorAreaHalfHeight, k_CursorAreaHalfHeight, m_CursorVisual.y));

        bool IsOverScroll(Vector2 local)
        {
            if (m_Surface == null)
                return false;
            var rect = m_Surface.rect;
            if (rect.width <= 0f)
                return false;
            return (local.x - rect.xMin) / rect.width >= k_ScrollAreaMinX;
        }

        void UpdateCursorVisual(float dt)
        {
            if (dt > 0f)
                m_CursorVisual = Vector2.Lerp(m_CursorVisual, m_Cursor, SpatialStability.SmoothAlpha(m_CursorSmoothing, dt));
            if (m_CursorDot != null)
                m_CursorDot.rectTransform.anchoredPosition = CursorLocal();
        }

        void UpdateScrollVisual(float dt)
        {
            if (m_ScrollVisual != 0f)
                m_ScrollVisual = Mathf.Lerp(m_ScrollVisual, 0f, SpatialStability.SmoothAlpha(2f, dt));
            if (m_ScrollThumb != null)
                m_ScrollThumb.anchoredPosition = new Vector2(150f, 10f + m_ScrollVisual * k_ScrollVisualRange);
        }

        void TriggerRipple(Vector2 local)
        {
            if (m_Ripple == null)
                return;
            m_Ripple.rectTransform.anchoredPosition = local;
            m_Ripple.rectTransform.localScale = Vector3.one * 0.5f;
            m_Ripple.color = k_RippleColor;
            m_Ripple.gameObject.SetActive(true);
            m_RippleStartedAt = Time.unscaledTime;
        }

        void UpdateRipple()
        {
            if (m_RippleStartedAt < 0f || m_Ripple == null)
                return;
            var t = (Time.unscaledTime - m_RippleStartedAt) / k_RippleSeconds;
            if (t >= 1f)
            {
                m_RippleStartedAt = -1f;
                m_Ripple.gameObject.SetActive(false);
                return;
            }
            m_Ripple.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.5f, 2.4f, t);
            m_Ripple.color = M3Theme.WithAlpha(k_RippleColor, Mathf.Lerp(k_RippleColor.a, 0f, t));
        }

        // Without remote control the relative cursor points the gaze ray at AR windows.
        void UpdateInArPointer()
        {
            var drive = m_IsVisible && !InputHub.RemoteControlEnabled && m_Gaze != null && m_Head != null && m_Surface != null;
            if (!drive)
            {
                if (m_RayOverridden && m_Gaze != null)
                    m_Gaze.RayOverride = null;
                m_RayOverridden = false;
                return;
            }
            var local = CursorLocal();
            var worldPoint = m_Surface.TransformPoint(new Vector3(local.x, local.y, 0f));
            var origin = m_Head.position;
            var direction = worldPoint - origin;
            if (direction.sqrMagnitude < 1e-6f)
                return;
            m_Gaze.RayOverride = new Ray(origin, direction.normalized);
            m_RayOverridden = true;
        }

        void OnEnable()
        {
            PinchRouter.Register(this);
        }

        void OnDisable()
        {
            if (m_Pinching)
                CancelPinch();
            PinchRouter.Unregister(this);
            ReleaseMouseButton();
        }

        public void SetVisible(bool visible)
        {
            var changed = m_IsVisible != visible;
            m_IsVisible = visible;
            if (m_Surface != null)
            {
                if (visible)
                    PositionSurface(instant: true);
                m_Surface.gameObject.SetActive(visible);
            }
            if (!visible)
            {
                ReleaseMouseButton();
                m_Pinching = false;
                m_Dragged = false;
                m_ScrollDrag = false;
                m_PendingTapAt = -1f;
                if (m_TouchDot != null)
                    m_TouchDot.gameObject.SetActive(false);
                if (m_RayOverridden && m_Gaze != null)
                    m_Gaze.RayOverride = null;
                m_RayOverridden = false;
            }
            if (changed)
                WindowDeck.NotifyVisibility(WindowRegistry.TouchpadId, visible);
        }

        public void Minimize() => SetVisible(false);

        public void Close() => SetVisible(false);

        public void RecenterInFrontOfUser()
        {
            if (m_Head == null)
            {
                var head = FindAnyObjectByType<HeadPoseFusion>();
                if (head != null)
                    m_Head = head.transform;
            }
            PositionSurface(instant: false);
            Debug.Log("[Touchpad] Recentered beside the keyboard");
        }

        void PositionSurface(bool instant)
        {
            if (m_Head == null || m_Surface == null)
                return;
            var flatForward = Vector3.ProjectOnPlane(m_Head.forward, Vector3.up);
            if (flatForward.sqrMagnitude < 1e-4f)
                flatForward = Vector3.forward;
            var yawRotation = Quaternion.LookRotation(flatForward.normalized, Vector3.up);
            var offset = SpatialStability.ClampHeadOffset(new Vector3(m_HeadOffset.x, m_HeadOffset.y, m_Distance));
            m_TargetPosition = m_Head.position + yawRotation * offset;
            m_TargetRotation = yawRotation;
            if (instant || !IsFinite(m_TargetPosition))
            {
                m_Surface.SetPositionAndRotation(m_TargetPosition, m_TargetRotation);
                m_Moving = false;
            }
            else
            {
                m_Moving = true;
            }
        }

        static bool IsFinite(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);
    }
}
