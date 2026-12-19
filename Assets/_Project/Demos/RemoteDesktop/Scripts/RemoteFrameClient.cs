using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;

namespace CardboardXR.Demos.RemoteDesktop
{
    // Reads frames off the main thread and retains only the newest JPEG for display.
    public sealed class RemoteFrameClient : IDisposable
    {
        readonly object m_Lock = new();
        TcpClient m_Client;
        Thread m_Thread;
        byte[] m_LatestFrame;
        string m_Status = "Stopped";
        bool m_Running;
        int m_Generation;

        public string Status
        {
            get
            {
                lock (m_Lock)
                    return m_Status;
            }
        }

        public void Connect(string host, int port)
        {
            Stop();
            lock (m_Lock)
            {
                m_LatestFrame = null;
                m_Status = $"Connecting to {host}:{port}";
                m_Running = true;
                var generation = ++m_Generation;
                m_Thread = new Thread(() => ReadFrames(host, port, generation)) { IsBackground = true, Name = "RemoteDesktop" };
                m_Thread.Start();
            }
        }

        public bool TryTakeLatest(out byte[] frame)
        {
            lock (m_Lock)
            {
                frame = m_LatestFrame;
                m_LatestFrame = null;
                return frame != null;
            }
        }

        public void Stop()
        {
            Thread thread;
            lock (m_Lock)
            {
                m_Running = false;
                m_Generation++;
                m_Client?.Close();
                m_Client = null;
                thread = m_Thread;
                m_Thread = null;
                m_Status = "Stopped";
            }
            if (thread != null && thread != Thread.CurrentThread)
                thread.Join(500);
        }

        public void Dispose() => Stop();

        void ReadFrames(string host, int port, int generation)
        {
            TcpClient client = null;
            try
            {
                client = new TcpClient();
                lock (m_Lock)
                {
                    if (!IsRunning(generation))
                        return;
                    m_Client = client;
                }
                client.Connect(host, port);
                SetStatus($"Connected to {host}:{port}", generation);
                using var stream = client.GetStream();
                while (IsRunning(generation))
                {
                    var frame = RemoteFrameProtocol.ReadFrame(stream);
                    lock (m_Lock)
                    {
                        if (!IsRunning(generation))
                            break;
                        m_LatestFrame = frame;
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is SocketException ||
                                      e is ArgumentException || e is InvalidOperationException)
            {
                if (IsRunning(generation))
                    SetStatus($"Disconnected: {e.Message}", generation);
            }
            finally
            {
                client?.Close();
                lock (m_Lock)
                {
                    if (m_Client == client)
                        m_Client = null;
                }
            }
        }

        bool IsRunning(int generation)
        {
            lock (m_Lock)
                return m_Running && generation == m_Generation;
        }

        void SetStatus(string status, int generation)
        {
            lock (m_Lock)
            {
                if (generation == m_Generation)
                    m_Status = status;
            }
        }
    }
}
