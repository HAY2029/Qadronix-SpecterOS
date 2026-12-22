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
        WakeWordListener m_WakeListener;
        WelcomeGreeting m_Welcome;
        ScreenRecorder m_Recorder;
        VisionAssistant m_Vision;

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
        // The floating spatial browser window (WindowRegistry.BrowserId), shown by Web Mode.
        public SpatialBrowserWindow Browser => m_Browser;
        // The head: where the user is and which way they look.
        public Transform Head => m_Fusion.transform;

        public CoreState State => new(
            m_Fusion.CurrentMode == HeadPoseFusion.Mode.SixDof, m_Passthrough.IsOn, m_HandTracker.enabled);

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
            m_Welcome = m_InputRoot.AddComponent<WelcomeGreeting>();
            m_Welcome.Bind(m_Fusion.transform);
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
            m_Hud.VisibilityChanged += OnHudVisibilityChanged;
            m_Browser.InputFocusChanged += OnBrowserInputFocusChanged;
            m_Browser.VisibilityChanged += OnBrowserVisibilityChanged;
            m_KeyPanel = m_InputRoot.AddComponent<GroqKeyPanel>();
            m_KeyPanel.Bind(keyboard, m_AICommands);
            m_KeyPanel.VisibilityChanged += OnKeyPanelVisibilityChanged;
            m_Dock = m_InputRoot.AddComponent<SpecterDockBar>();
            m_Dock.Bind(m_AICommands, m_Passthrough, m_Rig, m_Hud, m_Browser, keyboard, OpenAppHub);
            // Off by default (WakeWordSettings); listens locally for "Qadronix" only while enabled.
            m_WakeListener = m_InputRoot.AddComponent<WakeWordListener>();
            m_WakeListener.Bind(m_AICommands, m_Hud, m_Dock);
            WindowDeck.NotifyVisibility(WindowRegistry.HudId, true);

            // First-run room setup: scans, waits for the user to look where the screen should go and
            // places every window there (RoomSetup in Hands). Skipped or defaulted when 6DoF is off.
            m_InputRoot.AddComponent<RoomSetup>();
            // Android screen recording (visual only, no microphone): the settings card starts,
            // stops and sends it; a running recording stops when the Groq key panel opens.
            m_Recorder = m_InputRoot.AddComponent<ScreenRecorder>();
            // Vision AI: one screenshot to the Groq vision model on request only (a visual keyword
            // after Whisper or the eye button on the HUD); refused while the key panel is open.
            m_Vision = m_InputRoot.AddComponent<VisionAssistant>();
            m_Vision.Bind(m_AICommands, m_KeyPanel, m_Hud);
            Debug.Log("[Input] World-space air touchpad, keyboard, event hub, Specter HUD, spatial browser and dock activated");
        }

        void Start()
        {
            // After a successful Test Connection, greet on this launch and every later launch.
            if (m_Welcome != null && GroqKeyStore.IsVerified)
                m_Welcome.ShowGreeting();
        }

        void ToggleSpatialBrowser()
        {
            if (m_Browser != null)
                m_Browser.ToggleVisible();
        }

        void OnBrowserVisibilityChanged(bool visible)
        {
            // Opening or closing the browser must not move the HUD: each registered window keeps its
            // own pose, and the browser picks a clear spot for itself when it opens.
            RefreshKeyboardOwnership();
        }

        void OnHudVisibilityChanged(bool visible)
        {
            // A hidden HUD must not keep the keyboard owned, or remote typing stops working.
            RefreshKeyboardOwnership();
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
            if (visible && m_Recorder != null &&
                (m_Recorder.IsRecording || m_Recorder.RecorderState == ScreenRecorder.State.Requesting))
                m_Recorder.StopRecording();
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

        void OnDestroy()
        {
            if (m_Hud != null)
            {
                m_Hud.AddWindowRequested -= ToggleSpatialBrowser;
                m_Hud.InputFocusRequested -= OnHudInputFocusRequested;
                m_Hud.VisibilityChanged -= OnHudVisibilityChanged;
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
            WindowDeck.Clear();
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
