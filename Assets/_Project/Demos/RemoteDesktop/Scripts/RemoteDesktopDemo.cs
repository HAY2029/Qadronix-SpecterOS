using System;
using System.Globalization;
using CardboardXR.Hands;
using CardboardXR.Stereo;
using CardboardXR.UI;
using UnityEngine.EventSystems;
using TMPro;
using UnityEngine;

namespace CardboardXR.Demos.RemoteDesktop
{
    // A remote desktop screen on a floating quad, fed by a local TCP connection. Logs [RemoteDesktop].
    public class RemoteDesktopDemo : Demo, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
    {
        const string k_DefaultHost = "192.168.1.18";
        const int k_DefaultPort = 7890;
        const int k_DefaultControlPort = 7891;
        const float k_ScreenWidth = 1.6f;
        const float k_ScreenHeight = 0.9f;
        const float k_MouseMoveInterval = 1f / 30f;

        readonly RemoteFrameClient m_Client = new();
        readonly RemoteControlClient m_ControlClient = new();
        CoreServices m_Core;
        TMP_Text m_Status;
        TMP_Text m_ControlStatus;
        GameObject m_Screen;
        RectTransform m_ScreenWindow;
        RectTransform m_Panel;
        M3Button m_ControlModeButton;
        M3Button m_DragLockButton;
        M3Button m_InputPanelsButton;
        RectTransform m_Guide;
        TMP_Text m_GuideFound;
        M3Button m_GuideConnect;
        DesktopDiscoveryListener m_Discovery;
        DesktopAnnouncement m_Found;
        bool m_HasFound;
        string m_AutoConnectKey;
        bool m_GuideHidden;
        WindowManipulator m_ScreenManipulator;
        Texture2D m_Texture;
        Material m_Material;
        string m_ShownStatus;
        string m_StatusOverride;
        bool m_ControlEnabled;
        bool m_TrustedLan;
        bool m_MouseHeld;
        bool m_DragLocked;
        bool m_InputPanelsVisible;
        float m_NextMouseMove;
        Vector2 m_LastMousePosition = new(-1f, -1f);

        public override void OnDemoEnter(CoreServices core)
        {
            m_Core = core;
            InputHub.Instance?.SetPanelsVisible(false);
            BuildScreen(core.Head);
            BuildPanel(core.Head);
            BuildGuide(core.Head);
            // LAN discovery: the DesktopStreamer broadcasts its host and ports on UDP 7892.
            m_Discovery = new DesktopDiscoveryListener();
            m_Discovery.Start();
            var host = LaunchOptions.GetString("host", k_DefaultHost);
            var port = LaunchOptions.GetInt("port", k_DefaultPort);
            var controlPort = LaunchOptions.GetInt("controlPort", k_DefaultControlPort);
            var pairingCode = LaunchOptions.GetString("pairingCode", "");
            m_TrustedLan = LaunchOptions.GetInt("trustedLan", string.IsNullOrEmpty(pairingCode) ? 1 : 0) == 1;
            if (port < 1 || port > 65535)
            {
                m_StatusOverride = $"Invalid port {port}";
                SetStatus(m_StatusOverride);
            }
            else
                m_Client.Connect(host, port, pairingCode, m_TrustedLan);
            if (controlPort < 1 || controlPort > 65535 || controlPort == port)
                m_ControlStatus.text = $"Invalid control port {controlPort}";
            else
                m_ControlClient.Connect(host, controlPort, pairingCode, m_TrustedLan);
            InputHub.RegisterRemoteControl(this, SendControl, SetControlEnabled, ToggleDragLock);
            Debug.Log($"[RemoteDesktop] Connecting to {host}:{port}, control {controlPort}, trusted LAN {m_TrustedLan}");
        }

        public override void OnDemoExit(CoreServices core)
        {
            InputHub.UnregisterRemoteControl(this);
            InputHub.Instance?.SetPanelsVisible(false);
            m_Discovery?.Dispose();
            m_Discovery = null;
            m_Client.Dispose();
            m_ControlClient.Dispose();
            if (m_ScreenWindow != null)
                Destroy(m_ScreenWindow.gameObject);
            if (m_Panel != null)
                Destroy(m_Panel.gameObject);
            if (m_Guide != null)
                Destroy(m_Guide.gameObject);
            if (m_Texture != null)
                Destroy(m_Texture);
            if (m_Material != null)
                Destroy(m_Material);
            m_Core = null;
            Debug.Log("[RemoteDesktop] Leaving");
        }

        void Update()
        {
            if (m_Client.TryTakeLatest(out var frame) && m_Texture.LoadImage(frame, false))
            {
                var aspect = (float)m_Texture.width / m_Texture.height;
                var height = Mathf.Min(k_ScreenHeight, k_ScreenWidth / aspect);
                var width = height * aspect;
                m_Screen.transform.localScale = new Vector3(width, height, 1f);
            }
            SetStatus(m_StatusOverride ?? m_Client.Status);
            UpdateGuide();
            if (m_ControlStatus != null)
                m_ControlStatus.text = m_ControlEnabled ? $"Full control: {m_ControlClient.Status}" : "View only";
            if (m_ControlEnabled && Time.unscaledTime >= m_NextMouseMove && IsGazingAtScreen())
            {
                var uv = GazeUv();
                if (Vector2.Distance(uv, m_LastMousePosition) >= 0.001f)
                {
                    m_LastMousePosition = uv;
                    m_ControlClient.Send("MOUSE_MOVE " + uv.x.ToString("F4", CultureInfo.InvariantCulture) + " " +
                                         uv.y.ToString("F4", CultureInfo.InvariantCulture));
                }
                m_NextMouseMove = Time.unscaledTime + k_MouseMoveInterval;
            }
        }

        void BuildScreen(Transform head)
        {
            var window = new GameObject("Remote Desktop Window", typeof(RectTransform));
            m_ScreenWindow = (RectTransform)window.transform;
            m_ScreenWindow.sizeDelta = new Vector2(k_ScreenWidth, k_ScreenHeight);
            m_ScreenWindow.SetParent(transform, false);
            m_ScreenWindow.SetPositionAndRotation(head.position + head.forward * 1.6f, head.rotation);
            m_ScreenManipulator = m_ScreenWindow.gameObject.AddComponent<WindowManipulator>();

            m_Screen = GameObject.CreatePrimitive(PrimitiveType.Quad);
            m_Screen.name = "Remote Screen";
            Destroy(m_Screen.GetComponent<Collider>());
            var collider = m_Screen.AddComponent<BoxCollider>();
            collider.size = new Vector3(1f, 1f, 0.02f);
            m_Screen.transform.SetParent(m_ScreenWindow, false);
            m_Screen.transform.localScale = new Vector3(k_ScreenWidth, k_ScreenHeight, 1f);
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
                shader = Shader.Find("Unlit/Texture");
            m_Material = new Material(shader);
            m_Texture = new Texture2D(2, 2, TextureFormat.RGB24, false) { name = "Remote JPEG" };
            m_Material.mainTexture = m_Texture;
            m_Screen.GetComponent<Renderer>().sharedMaterial = m_Material;
        }

        void BuildPanel(Transform head)
        {
            const float distance = 1.5f;
            m_Panel = WorldUi.Panel("RemoteDesktop Panel", transform, new Vector2(480f, 360f), distance);
            m_Status = M3.Text("Video Status", m_Panel, "Connecting", M3Theme.Type.BodyMedium, new Vector2(0f, 136f), new Vector2(440f, 24f));
            m_ControlStatus = M3.Text("Control Status", m_Panel, "View only", M3Theme.Type.BodyMedium, new Vector2(0f, 112f), new Vector2(440f, 20f),
                M3Theme.OnSurfaceVariant);
            M3.Button("Reconnect", m_Panel, "Reconnect", M3Button.Variant.Tonal, new Vector2(-140f, 72f), Reconnect, "refresh", 120f);
            m_ControlModeButton = M3.Button("Control Mode", m_Panel, "Enable control", M3Button.Variant.Filled,
                new Vector2(0f, 72f), ToggleControlMode, "desktop_windows", 160f);
            m_DragLockButton = M3.Button("Drag Lock", m_Panel, "Drag lock: Off", M3Button.Variant.Tonal,
                new Vector2(140f, 72f), () => ToggleDragLock(), width: 120f);
            M3.Button("Left Click", m_Panel, "Left", M3Button.Variant.Tonal, new Vector2(-158f, 20f),
                () => SendControl("CLICK_LEFT"), width: 96f);
            M3.Button("Right Click", m_Panel, "Right", M3Button.Variant.Tonal, new Vector2(-52f, 20f),
                () => SendControl("CLICK_RIGHT"), width: 96f);
            M3.Button("Double Click", m_Panel, "Double", M3Button.Variant.Tonal, new Vector2(54f, 20f),
                () => SendControl("DOUBLE_CLICK"), width: 104f);
            M3.Button("Scroll Up", m_Panel, "Scroll +", M3Button.Variant.Text, new Vector2(-70f, -28f),
                () => SendControl("SCROLL 120"), width: 112f);
            M3.Button("Scroll Down", m_Panel, "Scroll -", M3Button.Variant.Text, new Vector2(70f, -28f),
                () => SendControl("SCROLL -120"), width: 112f);
            M3.Button("Alt Tab", m_Panel, "Alt + Tab", M3Button.Variant.Tonal, new Vector2(-153f, -80f),
                () => SendControl("KEY_COMBO alt+tab"), width: 102f);
            M3.Button("Win D", m_Panel, "Win + D", M3Button.Variant.Tonal, new Vector2(-51f, -80f),
                () => SendControl("KEY_COMBO win+d"), width: 102f);
            M3.Button("Ctrl C", m_Panel, "Ctrl + C", M3Button.Variant.Tonal, new Vector2(51f, -80f),
                () => SendControl("KEY_COMBO ctrl+c"), width: 102f);
            M3.Button("Ctrl V", m_Panel, "Ctrl + V", M3Button.Variant.Tonal, new Vector2(153f, -80f),
                () => SendControl("KEY_COMBO ctrl+v"), width: 102f);
            M3.Button("Alt F4", m_Panel, "Alt + F4", M3Button.Variant.Tonal, new Vector2(-70f, -128f),
                () => SendControl("KEY_COMBO alt+f4"), width: 96f);
            M3.Button("Escape", m_Panel, "Esc", M3Button.Variant.Text, new Vector2(70f, -128f),
                () => SendControl("KEY esc"), width: 96f);
            M3.Button("Recenter Window", m_Panel, "Recenter Window", M3Button.Variant.Tonal,
                new Vector2(-125f, -168f), RecenterWindow, "my_location", 205f);
            m_InputPanelsButton = M3.Button("Keyboard Pad", m_Panel, "Keyboard / Pad: Off", M3Button.Variant.Filled,
                new Vector2(125f, -168f), ToggleInputPanels, "keyboard", 205f);
            WorldUi.PlaceInFront(m_Panel, head, distance, -32f);
            // Hidden until the video stream connects; the pairing guide shows first.
            m_Panel.gameObject.SetActive(false);
        }

        // The pairing guide: shown until the PC's video stream connects. It lists the PC found on
        // the local network (DesktopStreamer's UDP broadcast), has a retry button, and says where
        // the pairing code comes from. The pairing code is never shown, logged or stored here.
        void BuildGuide(Transform head)
        {
            const float distance = 1.5f;
            m_Guide = WorldUi.Panel("RemoteDesktop Pairing Guide", transform, new Vector2(540f, 340f), distance);
            M3.Text("Guide Title", m_Guide, "الحاسوب / ويندوز", M3Theme.Type.HeadlineSmall, new Vector2(0f, 136f), new Vector2(480f, 32f));
            M3.Text("Guide Steps", m_Guide,
                "شغّل DesktopStreamer على الحاسوب على نفس شبكة الواي فاي.\n" +
                "الفيديو على المنفذ 7890 والتحكم بالماوس على 7891، ويُكتشف الحاسوب تلقائيًا على المنفذ 7892.\n" +
                "وضع الشبكة المحلية الموثوقة مفعّل افتراضياً: يتصل عرض الشاشة والتحكم مباشرة دون رمز اقتران.\n" +
                "انسخ خيارات الاتصال من DesktopStreamer إذا أردت تحديد الحاسوب يدوياً.",
                M3Theme.Type.BodyMedium, new Vector2(0f, 66f), new Vector2(480f, 100f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Top);
            m_GuideFound = M3.Text("Guide Found", m_Guide, "جارٍ البحث عن حاسوب على الشبكة...", M3Theme.Type.BodyMedium,
                new Vector2(0f, -22f), new Vector2(480f, 40f), M3Theme.OnSurface, TextAlignmentOptions.Center);
            m_GuideConnect = M3.Button("Guide Connect", m_Guide, "اتصال بالحاسوب المكتشف", M3Button.Variant.Filled,
                new Vector2(0f, -74f), ConnectToFound, "desktop_windows", 320f);
            m_GuideConnect.Interactable = false;
            M3.Button("Guide Retry", m_Guide, "إعادة المحاولة", M3Button.Variant.Tonal, new Vector2(0f, -126f), RetryFromGuide, "refresh", 240f);
            WorldUi.PlaceInFront(m_Guide, head, distance, -32f);
        }

        static void SetArabic(TMP_Text text, string value)
        {
            if (text == null)
                return;
            var rtl = ArabicText.ContainsArabic(value);
            text.isRightToLeftText = rtl;
            text.alignment = rtl ? TextAlignmentOptions.Right : TextAlignmentOptions.Center;
            text.text = rtl ? ArabicText.Shape(value) : value;
        }

        void UpdateGuide()
        {
            if (m_Guide == null)
                return;
            if (m_Discovery != null && m_Discovery.TryTake(out var found))
            {
                m_Found = found;
                m_HasFound = true;
                m_GuideConnect.Interactable = true;
                SetArabic(m_GuideFound, "تم العثور على: " + found.Name + " (" + found.Host + ")");
                Debug.Log($"[RemoteDesktop] Found PC {found.Host}:{found.Port}, control {found.ControlPort}");
                // Video discovery is independent; control stays locked until a valid pairing code is supplied.
                var key = found.Host + ":" + found.ControlPort;
                if (key != m_AutoConnectKey)
                {
                    m_AutoConnectKey = key;
                    ConnectToFound();
                }
            }
            var connected = m_Client.Status.StartsWith("Connected to ", StringComparison.Ordinal);
            if (connected && !m_GuideHidden)
            {
                m_GuideHidden = true;
                M3Fade.Hide(m_Guide.gameObject);
                M3Fade.Show(m_Panel.gameObject);
                Debug.Log("[RemoteDesktop] Video connected; showing the control panel");
            }
            else if (!connected && m_GuideHidden && m_Client.Status.StartsWith("Disconnected", StringComparison.Ordinal))
            {
                m_GuideHidden = false;
                M3Fade.Show(m_Guide.gameObject);
                M3Fade.Hide(m_Panel.gameObject);
            }
        }

        void ConnectToFound()
        {
            if (!m_HasFound)
                return;
            m_StatusOverride = null;
            var pairingCode = LaunchOptions.GetString("pairingCode", "");
            m_TrustedLan = LaunchOptions.GetInt("trustedLan", string.IsNullOrEmpty(pairingCode) ? 1 : 0) == 1;
            m_Client.Connect(m_Found.Host, m_Found.Port, pairingCode, m_TrustedLan);
            m_ControlClient.Connect(m_Found.Host, m_Found.ControlPort, pairingCode, m_TrustedLan);
            SetStatus(m_Client.Status);
            Debug.Log($"[RemoteDesktop] Connecting to found PC {m_Found.Host}:{m_Found.Port}, control {m_Found.ControlPort}");
        }

        void RetryFromGuide()
        {
            Reconnect();
            m_HasFound = false;
            m_AutoConnectKey = null;
            if (m_GuideConnect != null)
                m_GuideConnect.Interactable = false;
            SetArabic(m_GuideFound, "جارٍ البحث عن حاسوب على الشبكة...");
        }

        void Reconnect()
        {
            var host = LaunchOptions.GetString("host", k_DefaultHost);
            var port = LaunchOptions.GetInt("port", k_DefaultPort);
            var controlPort = LaunchOptions.GetInt("controlPort", k_DefaultControlPort);
            var pairingCode = LaunchOptions.GetString("pairingCode", "");
            if (port < 1 || port > 65535)
            {
                m_StatusOverride = $"Invalid port {port}";
                SetStatus(m_StatusOverride);
                return;
            }
            m_StatusOverride = null;
            m_TrustedLan = LaunchOptions.GetInt("trustedLan", string.IsNullOrEmpty(pairingCode) ? 1 : 0) == 1;
            m_Client.Connect(host, port, pairingCode, m_TrustedLan);
            if (controlPort >= 1 && controlPort <= 65535 && controlPort != port)
                m_ControlClient.Connect(host, controlPort, pairingCode, m_TrustedLan);
            SetStatus(m_Client.Status);
            Debug.Log($"[RemoteDesktop] Reconnecting to {host}:{port}, control {controlPort}");
        }

        void ToggleControlMode()
        {
            if (m_ControlEnabled && m_DragLocked)
                ToggleDragLock();
            m_ControlEnabled = !m_ControlEnabled;
            if (!m_ControlEnabled && m_MouseHeld)
            {
                SendControl("MOUSE_UP");
                m_MouseHeld = false;
            }
            m_ControlModeButton.Text = m_ControlEnabled ? "Full control: On" : "Enable control";
            if (m_ScreenManipulator != null)
                m_ScreenManipulator.enabled = !m_ControlEnabled;
            // Keep the shared AirKeyboard/AirTouchpad routing in sync with this panel.
            InputHub.RequestRemoteControl(m_ControlEnabled);
            if (m_InputPanelsVisible)
                InputHub.Instance?.SetPanelsVisible(true);
            Debug.Log($"[RemoteDesktop] {(m_ControlEnabled ? "Full control" : "View only")} mode");
        }

        void SetControlEnabled(bool enabled)
        {
            if (m_ControlEnabled != enabled)
                ToggleControlMode();
        }

        void ToggleInputPanels()
        {
            m_InputPanelsVisible = !m_InputPanelsVisible;
            InputHub.Instance?.SetPanelsVisible(m_InputPanelsVisible);
            m_InputPanelsButton.Text = m_InputPanelsVisible ? "Keyboard / Pad: On" : "Keyboard / Pad: Off";
            Debug.Log($"[RemoteDesktop] Air keyboard and touchpad {(m_InputPanelsVisible ? "shown" : "hidden")}");
        }

        void RecenterWindow()
        {
            m_ScreenManipulator?.RecenterInFrontOfUser();
        }

        bool ToggleDragLock()
        {
            if (!m_ControlEnabled)
            {
                Debug.LogWarning("[RemoteDesktop] Enable control before using Drag Lock");
                return false;
            }
            m_DragLocked = !m_DragLocked;
            m_DragLockButton.Text = m_DragLocked ? "Drag lock: On" : "Drag lock: Off";
            m_ControlClient.Send(m_DragLocked ? "MOUSE_DOWN" : "MOUSE_UP");
            Debug.Log($"[RemoteDesktop] Drag lock {(m_DragLocked ? "on" : "off")}");
            return true;
        }

        bool SendControl(string command)
        {
            if (!m_ControlEnabled)
                return false;
            if (!m_ControlClient.Send(command))
            {
                Debug.LogWarning($"[RemoteDesktop] Could not queue control command: {command}");
                return false;
            }
            return true;
        }

        bool IsGazingAtScreen()
        {
            var target = m_Core != null ? m_Core.Gaze.Target : null;
            return target != null && (target == m_Screen || target.transform.IsChildOf(m_Screen.transform));
        }

        Vector2 GazeUv()
        {
            var gaze = m_Core.Gaze;
            var ray = gaze.RayOverride ?? new Ray(gaze.transform.position, gaze.transform.forward);
            var local = m_Screen.transform.InverseTransformPoint(ray.GetPoint(gaze.TargetDistance));
            return new Vector2(Mathf.Clamp01(local.x + 0.5f), Mathf.Clamp01(0.5f - local.y));
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (m_DragLocked || !m_ControlEnabled || !IsScreenTarget(eventData.pointerPressRaycast.gameObject))
                return;
            m_MouseHeld = m_ControlClient.Send("MOUSE_DOWN");
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (m_DragLocked || !m_MouseHeld)
                return;
            m_ControlClient.Send("MOUSE_UP");
            m_MouseHeld = false;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            // Makes the screen an interactive gaze target; down/up carry the actual click protocol.
        }

        bool IsScreenTarget(GameObject target) =>
            target != null && m_Screen != null && (target == m_Screen || target.transform.IsChildOf(m_Screen.transform));

        void SetStatus(string status)
        {
            if (m_Status == null || m_ShownStatus == status)
                return;
            m_ShownStatus = status;
            m_Status.text = status;
            if (status.StartsWith("Connected", StringComparison.Ordinal) || status.StartsWith("Disconnected", StringComparison.Ordinal))
                Debug.Log($"[RemoteDesktop] {status}");
        }
    }
}
