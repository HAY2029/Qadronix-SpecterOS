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
        GameObject m_InputRoot;
        AICommandController m_AICommands;
        SpecterWindowHud m_Hud;
        SpatialBrowserWindow m_Browser;
        SpecterDockBar m_Dock;
        GroqKeyPanel m_KeyPanel;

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
        readonly FocusHysteresis m_FocusHysteresis = new(FocusHysteresis.None);
        bool m_RemoteSeen;

        void Awake()
        {
            Instance = this;
            AICommandController.OpenRemoteDesktop = OpenRemoteDesktop;
            ActivateRuntimeFeatures();
        }

        void Update()
        {
            UpdateGazeFocus();
            if (InputHub.RemoteControlEnabled != m_RemoteSeen)
            {
                m_RemoteSeen = InputHub.RemoteControlEnabled;
                RefreshKeyboardOwnership();
            }
            if (Time.unscaledTime < m_NextWindowScan)
                return;
            m_NextWindowScan = Time.unscaledTime + 0.5f;
            AttachWindowManipulators();
        }

        // Hysteresis keeps the typing owner from flapping while the gaze crosses between HUD and browser.
        void UpdateGazeFocus()
        {
            if (m_Gaze == null || m_Browser == null || m_Hud == null)
                return;
            var target = m_Gaze.Target != null ? m_Gaze.Target.transform : null;
            var observed = FocusHysteresis.None;
            if (target != null)
            {
                if (m_Hud.Surface != null && target.IsChildOf(m_Hud.Surface))
                    observed = FocusHysteresis.Hud;
                else if (m_Browser.Surface != null && target.IsChildOf(m_Browser.Surface))
                    observed = FocusHysteresis.Browser;
            }
            var active = m_FocusHysteresis.Update(observed, Time.unscaledTime);
            if (active == FocusHysteresis.Browser)
            {
                if (!m_Browser.IsInputFocused)
                    m_Browser.SetInputFocus(true);
            }
            else if (active == FocusHysteresis.Hud && m_Browser.IsInputFocused)
            {
                m_Browser.SetInputFocus(false);
            }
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
            // Keep shell panels in world space (not parented to the head) so head-gaze pointing can
            // reach outer buttons and keyboard keys; the dock lazily follows yaw with a deadzone.
            m_InputRoot = new GameObject("App Air Input");
            m_InputRoot.AddComponent<AirTouchpad>();
            var keyboard = m_InputRoot.AddComponent<AirKeyboard>();
            m_InputRoot.AddComponent<InputHub>();
            m_AICommands = m_InputRoot.AddComponent<AICommandController>();
            m_Hud = m_InputRoot.AddComponent<SpecterWindowHud>();
            m_Hud.Bind(keyboard, m_AICommands);
            m_Browser = m_InputRoot.AddComponent<SpatialBrowserWindow>();
            var anchorManager = m_Placer != null ? m_Placer.GetComponent<ARAnchorManager>() : null;
            m_Browser.Bind(keyboard, m_Fusion, anchorManager);
            m_Hud.BindBrowserState(() => m_Browser != null && m_Browser.IsVisible);
            m_Hud.AddWindowRequested += ToggleSpatialBrowser;
            m_Hud.InputFocusRequested += OnHudInputFocusRequested;
            m_Browser.InputFocusChanged += OnBrowserInputFocusChanged;
            m_Browser.VisibilityChanged += OnBrowserVisibilityChanged;
            m_KeyPanel = m_InputRoot.AddComponent<GroqKeyPanel>();
            m_KeyPanel.Bind(keyboard, m_AICommands);
            m_KeyPanel.VisibilityChanged += OnKeyPanelVisibilityChanged;
            m_Dock = m_InputRoot.AddComponent<SpecterDockBar>();
            m_Dock.Bind(m_AICommands, m_Passthrough, m_Rig, m_Hud, m_Browser, keyboard, OpenAppHub);
            Debug.Log("[Input] World-space air touchpad, keyboard, event hub, Specter HUD, spatial browser and dock activated");
        }

        void ToggleSpatialBrowser()
        {
            if (m_Browser != null)
                m_Browser.ToggleVisible();
        }

        void OnBrowserVisibilityChanged(bool visible)
        {
            if (m_Hud == null)
                return;
            if (visible && m_Hud.IsVisible)
            {
                // Frame HUD and Browser side-by-side around the user's horizon instead of stacking them.
                m_Hud.RecenterWindow(yawOffsetDegrees: -30f);
                if (m_Browser != null && (m_Browser.Anchor == null || !m_Browser.Anchor.IsAnchored))
                    m_Browser.RecenterWindow(yawOffsetDegrees: 31f);
            }
            else if (!visible && m_Hud.IsVisible)
            {
                m_Hud.RecenterWindow(yawOffsetDegrees: 0f);
            }
        }

        void OnBrowserInputFocusChanged(bool browserFocused)
        {
            if (browserFocused && m_KeyPanel != null)
                m_KeyPanel.SetVisible(false);
            if (browserFocused)
                m_FocusHysteresis.Reset(FocusHysteresis.Browser, Time.unscaledTime);
            RefreshKeyboardOwnership();
        }

        void OnHudInputFocusRequested()
        {
            if (m_KeyPanel != null)
                m_KeyPanel.SetVisible(false);
            if (m_Browser != null)
                m_Browser.SetInputFocus(false);
            m_FocusHysteresis.Reset(FocusHysteresis.Hud, Time.unscaledTime);
            RefreshKeyboardOwnership();
        }

        // The key panel owns AirKeyboard while it is open; the HUD and the browser give up typing.
        void OnKeyPanelVisibilityChanged(bool visible)
        {
            if (visible && m_Browser != null)
                m_Browser.SetInputFocus(false);
            RefreshKeyboardOwnership();
        }

        // One owner for the keyboard at a time: an open key panel or a focused browser URL bar wins;
        // an enabled remote desktop takes typing from the HUD; otherwise the HUD accepts text.
        void RefreshKeyboardOwnership()
        {
            var browserFocused = m_Browser != null && m_Browser.IsInputFocused;
            var keyPanelOpen = m_KeyPanel != null && m_KeyPanel.IsVisible;
            var remote = InputHub.RemoteControlEnabled;
            var localTextTarget = browserFocused || keyPanelOpen;
            var hudAccepts = !localTextTarget && !remote;
            if (m_Hud != null && m_Hud.AcceptsKeyboardInput != hudAccepts)
                m_Hud.SetAcceptKeyboardInput(hudAccepts);
            InputHub.LocalKeyboardOwned = localTextTarget || (m_Hud != null && m_Hud.IsVisible && m_Hud.AcceptsKeyboardInput);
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
            {
                m_Hud.AddWindowRequested -= ToggleSpatialBrowser;
                m_Hud.InputFocusRequested -= OnHudInputFocusRequested;
            }
            if (m_Browser != null)
            {
                m_Browser.InputFocusChanged -= OnBrowserInputFocusChanged;
                m_Browser.VisibilityChanged -= OnBrowserVisibilityChanged;
            }
            if (m_KeyPanel != null)
                m_KeyPanel.VisibilityChanged -= OnKeyPanelVisibilityChanged;
            if (m_InputRoot != null)
            {
                Destroy(m_InputRoot);
                m_InputRoot = null;
            }
            InputHub.LocalKeyboardOwned = false;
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
