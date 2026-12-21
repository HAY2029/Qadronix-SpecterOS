using CardboardXR.Hands;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using UnityEngine;
using UnityEngine.XR.ARFoundation;

namespace CardboardXR.Demos
{
    // The Core scene's shared pieces, for demo scenes to reach: a reference saved in one scene can't
    // point into another, so a demo finds them here. Lives in the Core scene, which never unloads.
    public class CoreServices : MonoBehaviour
    {
        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] StereoRig m_Rig;
        [SerializeField] PassthroughController m_Passthrough;
        [SerializeField] RoomBoundary m_Boundary;
        [SerializeField] AnchorPlacer m_Placer;
        [SerializeField] GazePointer m_Gaze;
        [SerializeField] HandTracker m_HandTracker;
        [Tooltip("Runs pinch-to-click in 3DoF (see PinchSensor), and holds the user's switch for it.")]
        [SerializeField] PinchInput m_PinchInput;
        [SerializeField] HandInteractorRig m_HandRig;
        [SerializeField] DemoManager m_Demos;
        [Tooltip("The app's settings panel, summoned by looking at a palm and pinching.")]
        [SerializeField] SettingsSummoner m_Settings;
        AICommandController m_AICommands;
        SpecterWindowHud m_Hud;
        SpatialBrowserWindow m_Browser;
        SpecterDockBar m_Dock;

        public static CoreServices Instance { get; private set; }

        public HeadPoseFusion Fusion => m_Fusion;
        public StereoRig Rig => m_Rig;
        public PassthroughController Passthrough => m_Passthrough;
        public RoomBoundary Boundary => m_Boundary;
        public AnchorPlacer Placer => m_Placer;
        public GazePointer Gaze => m_Gaze;
        public HandTracker HandTracker => m_HandTracker;
        public PinchInput PinchInput => m_PinchInput;
        // Hand grabbing and pinch clicks in 6DoF; a demo takes pinches through PinchRouter.Handler.
        public HandInteractorRig HandRig => m_HandRig;
        public DemoManager Demos => m_Demos;
        public SettingsSummoner Settings => m_Settings;
        // The head: where the user is and which way they look.
        public Transform Head => m_Fusion.transform;

        public CoreState State => new(
            m_Fusion.CurrentMode == HeadPoseFusion.Mode.SixDof, m_Passthrough.IsOn, m_HandTracker.enabled);

        float m_NextWindowScan;

        void Awake()
        {
            Instance = this;
            AICommandController.OpenRemoteDesktop = OpenRemoteDesktop;
            ActivateRuntimeFeatures();
        }

        void Update()
        {
            if (Time.unscaledTime < m_NextWindowScan)
                return;
            m_NextWindowScan = Time.unscaledTime + 0.5f;
            AttachWindowManipulators();
        }

        void ActivateRuntimeFeatures()
        {
            // The app uses a stereo-aware passthrough renderer. BackgroundModeController delegates
            // to it when present, and falls back to ARCameraBackground for other scenes.
            var cameraManager = m_Passthrough != null
                ? m_Passthrough.GetComponentInChildren<ARCameraManager>(true) : null;
            if (cameraManager != null && cameraManager.GetComponent<BackgroundModeController>() == null)
                cameraManager.gameObject.AddComponent<BackgroundModeController>();

            if (m_Fusion == null)
                return;
            var inputRoot = new GameObject("App Air Input");
            inputRoot.transform.SetParent(m_Fusion.transform, false);
            inputRoot.AddComponent<AirTouchpad>();
            var keyboard = inputRoot.AddComponent<AirKeyboard>();
            inputRoot.AddComponent<InputHub>();
            m_AICommands = inputRoot.AddComponent<AICommandController>();
            m_Hud = inputRoot.AddComponent<SpecterWindowHud>();
            m_Hud.Bind(keyboard, m_AICommands);
            m_Browser = inputRoot.AddComponent<SpatialBrowserWindow>();
            var anchorManager = m_Placer != null ? m_Placer.GetComponent<UnityEngine.XR.ARFoundation.ARAnchorManager>() : null;
            m_Browser.Bind(keyboard, m_Fusion, anchorManager);
            m_Hud.AddWindowRequested += ToggleSpatialBrowser;
            m_Browser.InputFocusChanged += OnBrowserInputFocusChanged;
            m_Dock = inputRoot.AddComponent<SpecterDockBar>();
            m_Dock.Bind(m_AICommands, m_Passthrough, m_Rig, m_Hud, m_Browser, keyboard, OpenAppHub);
            Debug.Log("[Input] Air touchpad, keyboard, event hub, Specter HUD, spatial browser and dock activated");
        }

        void ToggleSpatialBrowser()
        {
            if (m_Browser != null)
                m_Browser.ToggleVisible();
        }

        void OnBrowserInputFocusChanged(bool browserFocused)
        {
            if (m_Hud != null)
                m_Hud.SetAcceptKeyboardInput(!browserFocused);
        }

        void OpenAppHub()
        {
            var library = FindAnyObjectByType<AppLibrary>();
            if (library != null)
                library.Open();
            else
                SettingsPanelHub.Open();
        }

        bool OpenRemoteDesktop()
        {
            if (m_Demos == null || m_Demos.Catalog == null)
                return false;
            var index = m_Demos.Catalog.IndexOf("remote-desktop");
            if (index < 0)
                return false;
            if (m_Demos.Current == null || m_Demos.Current.Id != "remote-desktop")
                m_Demos.Enter(index);
            return true;
        }

        void AttachWindowManipulators()
        {
            foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            {
                if (canvas == null || canvas.renderMode != RenderMode.WorldSpace ||
                    canvas.GetComponent<WindowManipulator>() != null ||
                    canvas.GetComponentInParent<AirTouchpad>() != null ||
                    canvas.GetComponentInParent<AirKeyboard>() != null)
                    continue;
                canvas.gameObject.AddComponent<WindowManipulator>();
            }
        }

        void OnDestroy()
        {
            if (m_Hud != null)
                m_Hud.AddWindowRequested -= ToggleSpatialBrowser;
            if (m_Browser != null)
                m_Browser.InputFocusChanged -= OnBrowserInputFocusChanged;
            if (Instance == this)
            {
                Instance = null;
                AICommandController.OpenRemoteDesktop = null;
            }
        }

        // Switches to the state, in an order that holds: hands first, since they need nothing else;
        // then 6DoF, which passthrough needs; then passthrough, as a choice 6DoF won't undo.
        public void Apply(CoreState state)
        {
            m_HandTracker.enabled = state.Hands;
            if (!state.Passthrough)
                m_Passthrough.Choose(false);
            m_Fusion.SetMode(state.SixDof ? HeadPoseFusion.Mode.SixDof : HeadPoseFusion.Mode.ThreeDof);
            if (state.Passthrough)
                m_Passthrough.Choose(true);
        }
    }
}
