using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace CardboardXR.Demos
{
    // One DesktopStreamer found on the local network: the PC's name, address and both ports.
    public struct DesktopAnnouncement
    {
        public string Name;
        public string Host;
        public int Port;
        public int ControlPort;

        public override string ToString() => $"{Name} ({Host}:{Port})";
    }

    // Reads the DesktopStreamer's UDP discovery announcement (port 7892, sent every 2 seconds, never
    // containing the pairing code). Pure parsing, so EditMode tests can check it.
    public static class DesktopDiscovery
    {
        public const int Port = 7892;
        public const string Service = "qadronix-specter";
        public const int DefaultPort = 7890;
        public const int DefaultControlPort = 7891;

        [Serializable]
        class Packet
        {
            public string service;
            public int version;
            public string name;
            public string host;
            public int port;
            public int controlPort;
        }

        public static bool TryParse(string json, out DesktopAnnouncement announcement)
        {
            announcement = default;
            if (string.IsNullOrWhiteSpace(json))
                return false;
            Packet packet;
            try
            {
                packet = JsonUtility.FromJson<Packet>(json);
            }
            catch (Exception)
            {
                return false;
            }
            if (packet == null || packet.service != Service)
                return false;
            if (string.IsNullOrWhiteSpace(packet.host))
                return false;
            if (packet.port < 1 || packet.port > 65535)
                return false;
            if (packet.controlPort < 1 || packet.controlPort > 65535 || packet.controlPort == packet.port)
                return false;
            announcement = new DesktopAnnouncement
            {
                Name = string.IsNullOrWhiteSpace(packet.name) ? "Windows PC" : packet.name.Trim(),
                Host = packet.host.Trim(),
                Port = packet.port,
                ControlPort = packet.controlPort,
            };
            return true;
        }
    }

    // Listens for those announcements on a background thread and keeps the newest PC found. Stops
    // cleanly when the PC app leaves; nothing is logged except that a PC was found (no pairing code).
    public sealed class DesktopDiscoveryListener : IDisposable
    {
        readonly object m_Lock = new();
        UdpClient m_Socket;
        Thread m_Thread;
        volatile bool m_Running;
        DesktopAnnouncement m_Found;
        bool m_HasFound;

        // The newest PC found since the last call, once.
        public bool TryTake(out DesktopAnnouncement found)
        {
            lock (m_Lock)
            {
                found = m_Found;
                if (!m_HasFound)
                    return false;
                m_HasFound = false;
                return true;
            }
        }

        public void Start()
        {
            if (m_Running)
                return;
            try
            {
                m_Socket = new UdpClient();
                m_Socket.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                m_Socket.Client.Bind(new IPEndPoint(IPAddress.Any, DesktopDiscovery.Port));
                m_Socket.Client.ReceiveTimeout = 400;
                m_Running = true;
                m_Thread = new Thread(Run) { IsBackground = true, Name = "DesktopDiscovery" };
                m_Thread.Start();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[RemoteDesktop] Discovery unavailable: {e.Message}");
                Stop();
            }
        }

        void Run()
        {
            var remote = new IPEndPoint(IPAddress.Any, 0);
            while (m_Running)
            {
                try
                {
                    var data = m_Socket.Receive(ref remote);
                    var json = Encoding.UTF8.GetString(data);
                    if (!DesktopDiscovery.TryParse(json, out var announcement))
                        continue;
                    // A wildcard or loopback host in the packet is replaced by where it came from.
                    if (announcement.Host == "0.0.0.0" || announcement.Host == "127.0.0.1")
                        announcement.Host = remote.Address.ToString();
                    lock (m_Lock)
                    {
                        m_Found = announcement;
                        m_HasFound = true;
                    }
                }
                catch (SocketException)
                {
                    // Timeout: no packet yet, keep listening.
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (Exception)
                {
                    // A malformed packet is ignored.
                }
            }
        }

        public void Stop()
        {
            m_Running = false;
            try
            {
                m_Socket?.Close();
            }
            catch (Exception)
            {
                // Already closed.
            }
            m_Socket = null;
            var thread = m_Thread;
            m_Thread = null;
            if (thread != null && thread != Thread.CurrentThread)
                thread.Join(300);
        }

        public void Dispose() => Stop();
    }
}
