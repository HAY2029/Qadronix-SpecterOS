using System;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;

namespace CardboardXR.Demos.RemoteDesktop
{
    // A remote desktop screen on a floating quad, fed by a local TCP connection. Logs [RemoteDesktop].
    public class RemoteDesktopDemo : Demo
    {
        const string k_DefaultHost = "192.168.1.18";
        const int k_DefaultPort = 7890;
        const float k_ScreenWidth = 1.6f;
        const float k_ScreenHeight = 0.9f;

        readonly RemoteFrameClient m_Client = new();
        TMP_Text m_Status;
        GameObject m_Screen;
        RectTransform m_Panel;
        Texture2D m_Texture;
        Material m_Material;
        string m_ShownStatus;
        string m_StatusOverride;

        public override void OnDemoEnter(CoreServices core)
        {
            BuildScreen(core.Head);
            BuildPanel(core.Head);
            var host = LaunchOptions.GetString("host", k_DefaultHost);
            var port = LaunchOptions.GetInt("port", k_DefaultPort);
            if (port < 1 || port > 65535)
            {
                m_StatusOverride = $"Invalid port {port}";
                SetStatus(m_StatusOverride);
            }
            else
                m_Client.Connect(host, port);
            Debug.Log($"[RemoteDesktop] Connecting to {host}:{port}");
        }

        public override void OnDemoExit(CoreServices core)
        {
            m_Client.Dispose();
            if (m_Screen != null)
                Destroy(m_Screen);
            if (m_Panel != null)
                Destroy(m_Panel.gameObject);
            if (m_Texture != null)
                Destroy(m_Texture);
            if (m_Material != null)
                Destroy(m_Material);
            Debug.Log("[RemoteDesktop] Leaving");
        }

        void Update()
        {
            if (m_Client.TryTakeLatest(out var frame) && m_Texture.LoadImage(frame, false))
            {
                var aspect = (float)m_Texture.width / m_Texture.height;
                var height = Mathf.Min(k_ScreenHeight, k_ScreenWidth / aspect);
                var width = height * aspect;
                transform.Find("Remote Screen").localScale = new Vector3(width, height, 1f);
            }
            SetStatus(m_StatusOverride ?? m_Client.Status);
        }

        void BuildScreen(Transform head)
        {
            m_Screen = GameObject.CreatePrimitive(PrimitiveType.Quad);
            m_Screen.name = "Remote Screen";
            Destroy(m_Screen.GetComponent<Collider>());
            m_Screen.transform.SetParent(transform, false);
            m_Screen.transform.SetPositionAndRotation(head.position + head.forward * 1.6f, head.rotation);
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
            m_Panel = WorldUi.Panel("RemoteDesktop Panel", transform, new Vector2(360f, 104f), distance);
            m_Status = M3.Text("Status", m_Panel, "Connecting", M3Theme.Type.BodyMedium, new Vector2(0f, 20f), new Vector2(328f, 24f));
            M3.Button("Reconnect", m_Panel, "Reconnect", M3Button.Variant.Tonal, new Vector2(0f, -24f), Reconnect, "refresh", 160f);
            WorldUi.PlaceInFront(m_Panel, head, distance, -42f);
        }

        void Reconnect()
        {
            var host = LaunchOptions.GetString("host", k_DefaultHost);
            var port = LaunchOptions.GetInt("port", k_DefaultPort);
            if (port < 1 || port > 65535)
            {
                m_StatusOverride = $"Invalid port {port}";
                SetStatus(m_StatusOverride);
                return;
            }
            m_StatusOverride = null;
            m_Client.Connect(host, port);
            SetStatus(m_Client.Status);
            Debug.Log($"[RemoteDesktop] Reconnecting to {host}:{port}");
        }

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
