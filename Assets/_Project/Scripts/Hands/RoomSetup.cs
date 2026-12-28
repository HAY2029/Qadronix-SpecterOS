using System.Collections;
using System.Collections.Generic;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace CardboardXR.Hands
{
    /// <summary>
    /// First-run room setup: three simple steps on a small panel in front of the user.
    ///   1. "حرّك الهاتف لمسح المكان": a room scan (RoomBoundary.ScanRoom) with wall detection on.
    ///   2. "انظر إلى حيث تريد الشاشة": the user looks where the main screen should go and confirms.
    ///   3. Confirm: every window (main HUD, Dock, keyboard, touchpad, browser, key panel) goes to
    ///      its default pose in front of that direction, clear of each other (WindowRegistry), and
    ///      the confirm is refused when a detected vertical surface is closer than the HUD needs, so
    ///      no window ends up inside a wall.
    /// Skip is always available. If 6DoF or AR tracking does not start in time the setup gives up
    /// and places the default layout in front of the user without hanging. The result is saved in
    /// PlayerPrefs (RoomSetup.PrefsKey); the settings panel's "إعادة إعداد الغرفة" restarts it.
    /// Logs [Room].
    /// </summary>
    public class RoomSetup : MonoBehaviour
    {
        /// <summary>1 once the room setup finished (placed, skipped or fell back to defaults).</summary>
        public const string PrefsKey = "CardboardXR.RoomSetup.Done";
        // Wait this long for 6DoF after launch before falling back to the default layout.
        public const float StartTimeoutSeconds = 8f;
        // A scan that has not finished by then (with enough surfaces found) moves on to the look step;
        // without tracking it falls back to the default layout.
        public const float ScanTimeoutSeconds = 15f;
        const float k_Distance = 1.15f;
        const float k_Pitch = -6f;
        const float k_FollowDeadZone = 25f;
        static readonly Vector2 k_CanvasSize = new(520f, 200f);

        enum SetupState
        {
            Idle,
            Scan,
            Look,
        }

        static RoomSetup s_Instance;

        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] RoomBoundary m_Boundary;
        [SerializeField] ARPlaneManager m_Planes;

        readonly List<RoomSetupGeometry.WallSpan> m_Walls = new();
        RectTransform m_Panel;
        TMP_Text m_TitleText;
        TMP_Text m_BodyText;
        TMP_Text m_StatusText;
        M3Button m_PrimaryButton;
        M3Button m_SkipButton;
        SetupState m_State;
        float m_StepStartedAt;
        bool m_ScanWasRunning;
        bool m_Built;
        float m_PanelYaw;
        bool m_Following;
        float m_YawSpeed;
        PlaneDetectionMode m_OriginalDetectionMode;
        bool m_DetectionCaptured;
        string m_LastStatus;

        /// <summary>1 once the room setup finished (placed, skipped or fell back to defaults).</summary>
        public static bool HasCompleted => PlayerPrefs.GetInt(PrefsKey, 0) == 1;

        /// <summary>True while the setup panel is running (scan or look step).</summary>
        public bool IsRunning => m_State != SetupState.Idle;

        public static RoomSetup Instance => s_Instance;

        /// <summary>The settings panel's "إعادة إعداد الغرفة": runs the setup again, even after it finished.</summary>
        public static bool RequestBegin(bool force = true)
        {
            if (s_Instance == null)
                return false;
            s_Instance.Begin(force);
            return true;
        }

        void Awake()
        {
            s_Instance = this;
            SessionLog.KeepTag("[Room]");
            ResolveReferences();
            BuildPanel();
            if (m_Panel != null)
                m_Panel.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            RestorePlaneDetection();
            if (s_Instance == this)
                s_Instance = null;
        }

        void OnDisable() => RestorePlaneDetection();

        void Start()
        {
            if (!HasCompleted)
                StartCoroutine(RunFirstTime());
        }

        void ResolveReferences()
        {
            if (m_Fusion == null)
                m_Fusion = FindAnyObjectByType<HeadPoseFusion>();
            if (m_Boundary == null)
                m_Boundary = FindAnyObjectByType<RoomBoundary>();
            if (m_Planes == null)
                m_Planes = FindAnyObjectByType<ARPlaneManager>();
        }

        // The lobby is the first scene loaded, and DemoManager switches it to 6DoF a frame after
        // launch. Wait for that; in 3DoF (or no 6DoF at all) use the default layout right away.
        IEnumerator RunFirstTime()
        {
            var deadline = Time.unscaledTime + StartTimeoutSeconds;
            while (Time.unscaledTime < deadline)
            {
                ResolveReferences();
                if (m_Fusion == null)
                    break;
                if (m_Fusion.CurrentMode == HeadPoseFusion.Mode.SixDof)
                {
                    Begin(force: false);
                    yield break;
                }
                yield return null;
            }
            if (!HasCompleted)
                ApplyDefaults("6DoF did not start at launch");
        }

        /// <summary>Starts the setup: scan step, then the look step, then confirm.</summary>
        public void Begin(bool force)
        {
            if (!force && m_State != SetupState.Idle)
                return;
            if (force && IsRunning)
                FinishPanel();
            ResolveReferences();
            if (m_Fusion == null || m_Boundary == null)
            {
                ApplyDefaults("room scan is not available");
                return;
            }
            if (m_Fusion.CurrentMode != HeadPoseFusion.Mode.SixDof)
            {
                ApplyDefaults("room setup needs 6DoF");
                return;
            }
            if (m_Panel == null)
                BuildPanel();
            m_State = SetupState.Scan;
            m_StepStartedAt = Time.unscaledTime;
            m_ScanWasRunning = false;
            m_LastStatus = null;
            m_PanelYaw = HeadYaw();
            m_Following = false;
            m_YawSpeed = 0f;
            EnableVerticalDetection();
            m_Boundary.ScanRoom();
            SetText(m_TitleText, "حرّك الهاتف لمسح المكان");
            SetText(m_BodyText, "حرّك الهاتف ببطء حولك وأنزل عدسته قليلًا نحو الأرض والأثاث. تُستخدم الأسطح المكتشفة لاختيار مكان آمن للنوافذ.");
            SetButtonText(m_PrimaryButton, "التالي");
            SetButtonText(m_SkipButton, "تخطي");
            M3Fade.Show(m_Panel.gameObject);
            UpdatePanelPlacement();
            Debug.Log("[Room] Setup step 1: scan the room");
        }

        void Update()
        {
            if (m_State == SetupState.Idle)
                return;
            ResolveReferences();
            if (m_Fusion == null)
            {
                ApplyDefaults("head tracking was lost");
                return;
            }
            UpdatePanelPlacement();
            if (m_State == SetupState.Scan)
                UpdateScanStep();
            else if (m_State == SetupState.Look)
                UpdateLookStep();
        }

        void UpdateScanStep()
        {
            if (m_Fusion.CurrentMode != HeadPoseFusion.Mode.SixDof)
            {
                ApplyDefaults("6DoF ended during the scan");
                return;
            }
            var boundary = m_Boundary;
            if (boundary != null && boundary.IsScanning)
                m_ScanWasRunning = true;
            var tracking = m_Fusion.IsArTracking;
            string status;
            if (!tracking)
                status = "في انتظار بدء التتبع… حرّك الهاتف قليلًا.";
            else if (boundary != null)
                status = boundary.SurfaceCount == 0
                    ? "لم تُكتشف أسطح بعد. استمر في تحريك الهاتف."
                    : $"الأسطح المكتشفة: {boundary.SurfaceCount}" + (boundary.HasFloor ? " — تم العثور على الأرض" : " — استمر في التحريك");
            else
                status = string.Empty;
            SetStatus(status);

            var elapsed = Time.unscaledTime - m_StepStartedAt;
            if (tracking && m_ScanWasRunning && boundary != null && !boundary.IsScanning)
            {
                GoToLookStep();
                return;
            }
            if (elapsed >= ScanTimeoutSeconds)
            {
                if (tracking && boundary != null && boundary.SurfaceCount > 0)
                {
                    GoToLookStep();
                    return;
                }
                ApplyDefaults("the room scan found no surfaces");
            }
        }

        void UpdateLookStep()
        {
            if (m_Fusion.CurrentMode != HeadPoseFusion.Mode.SixDof)
                ApplyDefaults("6DoF ended before placing the screen");
        }

        void GoToLookStep()
        {
            m_State = SetupState.Look;
            m_StepStartedAt = Time.unscaledTime;
            SetText(m_TitleText, "انظر إلى حيث تريد الشاشة");
            SetText(m_BodyText, "وجّه نظرك إلى الجهة التي تريد أن تظهر فيها الشاشة الرئيسية (أمامك بمسافة مناسبة)، ثم اضغط «تأكيد».");
            SetButtonText(m_PrimaryButton, "تأكيد");
            SetButtonText(m_SkipButton, "تخطي");
            var count = m_Boundary != null ? m_Boundary.SurfaceCount : 0;
            SetStatus(count > 0 ? $"الأسطح المكتشفة: {count}" : "لم تُكتشف أسطح؛ ستُستخدم المواضع الافتراضية");
            Debug.Log("[Room] Setup step 2: look at where the screen should go");
        }

        void OnPrimary()
        {
            if (m_State == SetupState.Scan)
                GoToLookStep();
            else if (m_State == SetupState.Look)
                ConfirmLook();
        }

        void OnSkip() => ApplyDefaults("skipped by the user");

        // Places the default layout in front of the direction the user looks at right now, unless a
        // detected wall is closer than the HUD needs: then it says so and waits for a wider direction.
        void ConfirmLook()
        {
            if (m_Fusion == null || m_Panel == null)
            {
                ApplyDefaults("head tracking was lost");
                return;
            }
            var head = m_Fusion.transform;
            CollectWalls(m_Walls);
            var forward = FlatForward(head.forward);
            if (!RoomSetupGeometry.CanPlaceLayout(head.position, forward, m_Walls, out var clearance))
            {
                SetStatus($"الحائط قريب جداً ({clearance:F1} م). استدر إلى مساحة أوسع ثم اضغط «تأكيد».");
                Debug.Log($"[Room] Placement refused: nearest wall {clearance:F2} m ahead, need " +
                          $"{RoomSetupGeometry.RequiredClearance:F2} m");
                return;
            }
            PlaceDefaultLayout("confirmed by the user");
        }

        void ApplyDefaults(string reason) => PlaceDefaultLayout(reason);

        // Shared by confirm, skip and the fallbacks: the windows go to their own default poses in
        // front of the user (clear of each other, see LayoutDefaultsTests), the result is saved and
        // the panel closes. Never throws, so the flow cannot hang.
        void PlaceDefaultLayout(string reason)
        {
            RestorePlaneDetection();
            if (m_Boundary != null && m_Boundary.IsScanning)
                m_Boundary.FinishScan();
            WindowRegistry.RecenterAll();
            PlayerPrefs.SetInt(PrefsKey, 1);
            PlayerPrefs.Save();
            SetStateIdle(reason);
        }

        void FinishPanel()
        {
            if (m_Panel != null && m_Panel.gameObject.activeSelf)
                M3Fade.Hide(m_Panel.gameObject);
        }

        void SetStateIdle(string reason)
        {
            var wasRunning = IsRunning;
            m_State = SetupState.Idle;
            FinishPanel();
            Debug.Log($"[Room] Setup finished ({reason}): default layout in front of the user" +
                      (wasRunning ? string.Empty : " (no prompt)"));
        }

        void EnableVerticalDetection()
        {
            if (m_Planes == null)
                return;
            if (!m_DetectionCaptured)
            {
                m_OriginalDetectionMode = m_Planes.requestedDetectionMode;
                m_DetectionCaptured = true;
            }
            m_Planes.requestedDetectionMode = PlaneDetectionMode.Horizontal | PlaneDetectionMode.Vertical;
        }

        void RestorePlaneDetection()
        {
            if (!m_DetectionCaptured || m_Planes == null)
                return;
            m_Planes.requestedDetectionMode = m_OriginalDetectionMode;
            m_DetectionCaptured = false;
        }

        // Detected vertical planes as simple wall spans in world space, for the pure geometry check.
        void CollectWalls(List<RoomSetupGeometry.WallSpan> walls)
        {
            walls.Clear();
            if (m_Planes == null)
                return;
            foreach (var plane in m_Planes.trackables)
            {
                if (plane == null || plane.subsumedBy != null || plane.trackingState != TrackingState.Tracking)
                    continue;
                var t = plane.transform;
                var normal = t.up;
                if (!RoomSetupGeometry.IsVerticalNormal(normal))
                    continue;
                var centerLocal = plane.centerInPlaneSpace;
                var size = plane.size;
                var center = t.TransformPoint(new Vector3(centerLocal.x, 0f, centerLocal.y));
                var low = t.TransformPoint(new Vector3(centerLocal.x, 0f, centerLocal.y - size.y * 0.5f));
                var high = t.TransformPoint(new Vector3(centerLocal.x, 0f, centerLocal.y + size.y * 0.5f));
                walls.Add(new RoomSetupGeometry.WallSpan
                {
                    Center = center,
                    Normal = normal,
                    Across = t.right,
                    HalfWidth = Mathf.Max(0.1f, size.x * 0.5f),
                    MinY = Mathf.Min(low.y, high.y),
                    MaxY = Mathf.Max(low.y, high.y),
                });
            }
        }

        float HeadYaw()
        {
            if (m_Fusion == null)
                return m_PanelYaw;
            var flat = Vector3.ProjectOnPlane(m_Fusion.transform.forward, Vector3.up);
            return flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat.normalized).eulerAngles.y : m_PanelYaw;
        }

        static Vector3 FlatForward(Vector3 forward)
        {
            var flat = new Vector3(forward.x, 0f, forward.z);
            return flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.forward;
        }

        void UpdatePanelPlacement()
        {
            if (m_Panel == null || m_Fusion == null)
                return;
            m_PanelYaw = SettingsSummoner.FollowYaw(m_PanelYaw, HeadYaw(), k_FollowDeadZone, ref m_Following,
                ref m_YawSpeed, Time.unscaledDeltaTime);
            var head = m_Fusion.transform.position;
            var direction = Quaternion.Euler(-k_Pitch, m_PanelYaw, 0f) * Vector3.forward;
            m_Panel.SetPositionAndRotation(head + direction * k_Distance, Quaternion.LookRotation(direction, Vector3.up));
        }

        void BuildPanel()
        {
            if (m_Built)
                return;
            m_Built = true;
            m_Panel = M3.Canvas("Room Setup", transform, k_CanvasSize, k_Distance, M3Theme.SurfaceContainer,
                M3Theme.k_ShapeDialog);
            m_Panel.gameObject.AddComponent<GazeCanvas>();
            var border = M3.Surface("Setup Border", m_Panel, Vector2.zero, k_CanvasSize, M3Theme.GlassBorder,
                M3Theme.k_ShapeDialog);
            GlassTheme.ApplyRing(border, M3Theme.k_ShapeDialog);
            GlassTheme.AddSoftShadow(border.rectTransform, M3Theme.k_ShapeDialog);
            var bodyFill = M3.Surface("Setup Body", border.rectTransform, Vector2.zero,
                new Vector2(k_CanvasSize.x - 4f, k_CanvasSize.y - 4f), M3Theme.SurfaceContainer,
                M3Theme.k_ShapeDialog - 1f);
            GlassTheme.Register(bodyFill, M3Theme.SurfaceContainer);
            var body = bodyFill.rectTransform;

            m_TitleText = M3.Text("Title", body, string.Empty, M3Theme.Type.TitleLarge,
                new Vector2(0f, 62f), new Vector2(470f, 32f), M3Theme.OnSurface, TextAlignmentOptions.Center);
            m_TitleText.textWrappingMode = TextWrappingModes.NoWrap;
            m_BodyText = M3.Text("Body", body, string.Empty, M3Theme.Type.BodyMedium,
                new Vector2(0f, 22f), new Vector2(460f, 46f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);
            m_StatusText = M3.Text("Status", body, string.Empty, M3Theme.Type.BodyMedium,
                new Vector2(0f, -20f), new Vector2(460f, 28f), M3Theme.Primary, TextAlignmentOptions.Center);
            m_StatusText.textWrappingMode = TextWrappingModes.NoWrap;
            m_PrimaryButton = M3.Button("Primary", body, "التالي", M3Button.Variant.Filled,
                new Vector2(-92f, -64f), OnPrimary, null, 164f);
            m_SkipButton = M3.Button("Skip", body, "تخطي", M3Button.Variant.Tonal,
                new Vector2(92f, -64f), OnSkip, null, 164f);
        }

        void SetStatus(string text)
        {
            if (text == m_LastStatus)
                return;
            m_LastStatus = text;
            SetText(m_StatusText, text);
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

    /// <summary>
    /// Pure geometry used by RoomSetup, so EditMode tests can check the wall clearance without AR.
    /// A wall span is a vertical surface patch in world space: Center on the surface, Normal and
    /// Across horizontal unit vectors, HalfWidth along Across, and a world-height range MinY..MaxY.
    /// </summary>
    public static class RoomSetupGeometry
    {
        /// <summary>Gap kept between the main screen and a detected wall, in meters.</summary>
        public const float WallMargin = 0.30f;
        // The layout's vertical extent around the eyes, in meters: from the Dock below to the top of
        // the largest HUD preset above.
        public const float LayoutBelowEyes = 1.0f;
        public const float LayoutAboveEyes = 0.9f;

        public struct WallSpan
        {
            public Vector3 Center;
            public Vector3 Normal;
            public Vector3 Across;
            public float HalfWidth;
            public float MinY;
            public float MaxY;
        }

        /// <summary>The forward distance the HUD needs so its largest preset stays clear of a wall.</summary>
        public static float RequiredClearance => WindowLayout.HudDistance + WallMargin;

        /// <summary>True for a surface that stands upright (a wall), false for floors and tables. Pure.</summary>
        public static bool IsVerticalNormal(Vector3 normal) => Mathf.Abs(normal.normalized.y) < 0.5f;

        /// <summary>
        /// How far along the horizontal look direction the first detected wall span lies, up to
        /// maxDistance, or +Infinity when no wall is in the way. Pure.
        /// </summary>
        public static float NearestWallAhead(Vector3 origin, Vector3 forward, IReadOnlyList<WallSpan> walls,
            float maxDistance)
        {
            var best = float.PositiveInfinity;
            if (walls == null || walls.Count == 0)
                return best;
            var flatForward = new Vector3(forward.x, 0f, forward.z);
            if (flatForward.sqrMagnitude < 1e-4f)
                flatForward = Vector3.forward;
            flatForward.Normalize();
            var originFlat = new Vector3(origin.x, 0f, origin.z);
            var limit = Mathf.Min(maxDistance, float.PositiveInfinity);
            for (var i = 0; i < walls.Count; i++)
            {
                var wall = walls[i];
                var normal = new Vector3(wall.Normal.x, 0f, wall.Normal.z);
                if (normal.sqrMagnitude < 1e-4f)
                    continue;
                normal.Normalize();
                var across = new Vector3(wall.Across.x, 0f, wall.Across.z);
                if (across.sqrMagnitude < 1e-4f)
                    across = new Vector3(-normal.z, 0f, normal.x);
                across.Normalize();
                var denominator = Vector3.Dot(flatForward, normal);
                if (Mathf.Abs(denominator) < 0.05f)
                    continue;
                var toCenter = new Vector3(wall.Center.x, 0f, wall.Center.z) - originFlat;
                var distance = Vector3.Dot(toCenter, normal) / denominator;
                if (distance <= 0.05f || distance > limit || distance >= best)
                    continue;
                // The wall only matters if the layout's vertical extent (Dock to the largest HUD) overlaps it.
                if (wall.MaxY < origin.y - LayoutBelowEyes || wall.MinY > origin.y + LayoutAboveEyes)
                    continue;
                var hit = originFlat + flatForward * distance;
                var lateral = Mathf.Abs(Vector3.Dot(hit - new Vector3(wall.Center.x, 0f, wall.Center.z), across));
                if (lateral > wall.HalfWidth)
                    continue;
                best = distance;
            }
            return best;
        }

        /// <summary>
        /// True when the default layout placed along the look direction stays clear of every wall
        /// (clearance is the distance to the nearest wall ahead, or +Infinity). Pure.
        /// </summary>
        public static bool CanPlaceLayout(Vector3 origin, Vector3 forward, IReadOnlyList<WallSpan> walls,
            out float clearance)
        {
            clearance = NearestWallAhead(origin, forward, walls, RequiredClearance);
            return clearance >= RequiredClearance;
        }
    }
}
