using CardboardXR.Stereo;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Marks one spatial window as managed by WindowRegistry. Each window keeps its own pose (position,
    /// rotation and scale relative to the head) under its own PlayerPrefs keys, so changing or moving
    /// one window never resets another. Only windows with this component are registered, recentered,
    /// placed clear of each other or restyled; demo canvases are left alone.
    /// </summary>
    public class SpatialWindow : MonoBehaviour
    {
        public const string PrefsPrefix = "CardboardXR.Window.";
        public const string SavedSuffix = ".set";
        const string k_X = ".x";
        const string k_Y = ".y";
        const string k_Z = ".z";
        const string k_Rx = ".rx";
        const string k_Ry = ".ry";
        const string k_Rz = ".rz";
        const string k_Rw = ".rw";
        const string k_Scale = ".scale";
        const float k_SaveIntervalSeconds = 0.25f;
        const float k_PositionEpsilon = 0.0005f;
        const float k_RotationEpsilon = 0.05f;
        const float k_ScaleEpsilon = 0.005f;

        [SerializeField] string m_WindowId;
        [SerializeField] RectTransform m_Surface;

        WindowManipulator m_Manipulator;
        Transform m_Head;
        bool m_Registered;
        bool m_HasBaseline;
        Vector3 m_LastOffset;
        Quaternion m_LastRotation = Quaternion.identity;
        float m_LastScale = 1f;
        float m_NextCheck;
        bool m_Dirty;

        public string Id => m_WindowId;
        public RectTransform Surface => m_Surface != null ? m_Surface : transform as RectTransform;
        public WindowManipulator Manipulator => m_Manipulator;
        public Transform Head => m_Head;

        /// <summary>False for windows that move with the head by design (dock, touchpad): they never
        /// read or write a saved pose.</summary>
        public bool PersistPose { get; set; } = true;

        /// <summary>Raised by WindowRegistry.RecenterAll: the owner moves only this window to its default.</summary>
        public event System.Action RecenterRequested;

        public void Configure(string id, RectTransform surface, Transform head = null)
        {
            m_WindowId = id;
            m_Surface = surface != null ? surface : transform as RectTransform;
            m_Head = head;
            if (m_Manipulator == null)
                m_Manipulator = GetComponent<WindowManipulator>();
            if (m_Manipulator != null)
                m_Manipulator.WindowId = id;
            if (m_Registered)
                WindowRegistry.Register(this);
        }

        void Awake()
        {
            if (m_Surface == null)
                m_Surface = transform as RectTransform;
            if (m_Manipulator == null)
                m_Manipulator = GetComponent<WindowManipulator>();
            if (m_Head == null && FindAnyObjectByType<HeadPoseFusion>() is { } head)
                m_Head = head.transform;
        }

        void OnEnable()
        {
            if (m_Surface == null)
                m_Surface = transform as RectTransform;
            if (m_Manipulator == null)
                m_Manipulator = GetComponent<WindowManipulator>();
            WindowRegistry.Register(this);
            m_Registered = true;
            m_HasBaseline = false;
            m_NextCheck = 0f;
        }

        void OnDisable()
        {
            Flush();
            WindowRegistry.Unregister(this);
            m_Registered = false;
        }

        void OnApplicationPause(bool paused)
        {
            if (paused)
                Flush();
        }

        void OnApplicationQuit() => Flush();

        void Update()
        {
            if (!PersistPose || m_Head == null || m_Surface == null || string.IsNullOrEmpty(m_WindowId))
                return;
            if (Time.unscaledTime < m_NextCheck)
                return;
            m_NextCheck = Time.unscaledTime + k_SaveIntervalSeconds;
            SaveIfChanged();
        }

        public bool HasSavedPose =>
            !string.IsNullOrEmpty(m_WindowId) && PlayerPrefs.GetInt(PrefsPrefix + m_WindowId + SavedSuffix, 0) == 1;

        /// <summary>Puts the window at its saved pose, relative to where the head is now. False if this
        /// window has no saved pose (or has no head yet), so the owner places it at its default.</summary>
        public bool TryApplySavedPose()
        {
            if (!HasSavedPose || m_Head == null || m_Surface == null)
                return false;
            var prefix = PrefsPrefix + m_WindowId;
            var offset = new Vector3(PlayerPrefs.GetFloat(prefix + k_X, 0f), PlayerPrefs.GetFloat(prefix + k_Y, 0f),
                PlayerPrefs.GetFloat(prefix + k_Z, 1.2f));
            var rotation = new Quaternion(PlayerPrefs.GetFloat(prefix + k_Rx, 0f), PlayerPrefs.GetFloat(prefix + k_Ry, 0f),
                PlayerPrefs.GetFloat(prefix + k_Rz, 0f), PlayerPrefs.GetFloat(prefix + k_Rw, 1f));
            if (!IsFinite(offset) || !IsFinite(rotation))
                return false;
            var scale = WindowLayout.ClampScale(PlayerPrefs.GetFloat(prefix + k_Scale, 1f));
            var position = WindowLayout.WorldPosition(m_Head.position, m_Head.rotation, offset);
            var worldRotation = WindowLayout.WorldRotation(m_Head.rotation, rotation);
            m_Surface.SetPositionAndRotation(position, worldRotation);
            if (m_Manipulator != null)
                m_Manipulator.SetScaleFactor(scale);
            CaptureBaseline();
            return true;
        }

        /// <summary>Writes this window's current pose under its own keys. PlayerPrefs.Save is deferred to
        /// Flush (pause, quit, hide) so small drags do not write to disk every frame.</summary>
        public void SaveCurrentPose()
        {
            if (m_Head == null || m_Surface == null || string.IsNullOrEmpty(m_WindowId))
                return;
            var pose = CurrentPose();
            if (!IsFinite(pose.Offset) || !IsFinite(pose.LocalRotation))
                return;
            var prefix = PrefsPrefix + m_WindowId;
            PlayerPrefs.SetFloat(prefix + k_X, pose.Offset.x);
            PlayerPrefs.SetFloat(prefix + k_Y, pose.Offset.y);
            PlayerPrefs.SetFloat(prefix + k_Z, pose.Offset.z);
            PlayerPrefs.SetFloat(prefix + k_Rx, pose.LocalRotation.x);
            PlayerPrefs.SetFloat(prefix + k_Ry, pose.LocalRotation.y);
            PlayerPrefs.SetFloat(prefix + k_Rz, pose.LocalRotation.z);
            PlayerPrefs.SetFloat(prefix + k_Rw, pose.LocalRotation.w);
            PlayerPrefs.SetFloat(prefix + k_Scale, pose.Scale);
            PlayerPrefs.SetInt(prefix + SavedSuffix, 1);
            m_Dirty = true;
            CaptureBaseline();
        }

        public static void ClearSavedPose(string id)
        {
            if (string.IsNullOrEmpty(id))
                return;
            var prefix = PrefsPrefix + id;
            PlayerPrefs.DeleteKey(prefix + SavedSuffix);
            PlayerPrefs.DeleteKey(prefix + k_X);
            PlayerPrefs.DeleteKey(prefix + k_Y);
            PlayerPrefs.DeleteKey(prefix + k_Z);
            PlayerPrefs.DeleteKey(prefix + k_Rx);
            PlayerPrefs.DeleteKey(prefix + k_Ry);
            PlayerPrefs.DeleteKey(prefix + k_Rz);
            PlayerPrefs.DeleteKey(prefix + k_Rw);
            PlayerPrefs.DeleteKey(prefix + k_Scale);
        }

        public void RequestRecenter() => RecenterRequested?.Invoke();

        WindowPose CurrentPose()
        {
            var scale = m_Manipulator != null ? m_Manipulator.ScaleFactor : 1f;
            return WindowLayout.ToPose(m_Head.position, m_Head.rotation, m_Surface.position, m_Surface.rotation, scale);
        }

        void SaveIfChanged()
        {
            if (string.IsNullOrEmpty(m_WindowId))
                return;
            var pose = CurrentPose();
            if (!IsFinite(pose.Offset) || !IsFinite(pose.LocalRotation))
                return;
            if (m_HasBaseline &&
                (pose.Offset - m_LastOffset).sqrMagnitude < k_PositionEpsilon * k_PositionEpsilon &&
                Quaternion.Angle(pose.LocalRotation, m_LastRotation) < k_RotationEpsilon &&
                Mathf.Abs(pose.Scale - m_LastScale) < k_ScaleEpsilon)
                return;
            SaveCurrentPose();
        }

        void CaptureBaseline()
        {
            if (m_Head == null || m_Surface == null)
                return;
            var pose = CurrentPose();
            m_LastOffset = pose.Offset;
            m_LastRotation = pose.LocalRotation;
            m_LastScale = pose.Scale;
            m_HasBaseline = true;
        }

        void Flush()
        {
            if (!m_Dirty)
                return;
            m_Dirty = false;
            PlayerPrefs.Save();
        }

        static bool IsFinite(Vector3 value) =>
            !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
            !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
            !float.IsNaN(value.z) && !float.IsInfinity(value.z);

        static bool IsFinite(Quaternion value) =>
            IsFinite(new Vector3(value.x, value.y, value.z)) &&
            !float.IsNaN(value.w) && !float.IsInfinity(value.w);
    }
}
