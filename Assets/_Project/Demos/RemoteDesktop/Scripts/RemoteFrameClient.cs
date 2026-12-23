using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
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

        public void Connect(string host, int port, string pairingCode, bool trustedLan)
        {
            Stop();
            if (string.IsNullOrWhiteSpace(host) || port < 1 || port > 65535)
            {
                lock (m_Lock) m_Status = "Invalid PC address";
                return;
            }
            if (!trustedLan && !IsValidPairingCode(pairingCode))
            {
                lock (m_Lock) m_Status = "Pairing code required — copy the launch arguments from DesktopStreamer";
                return;
            }
            lock (m_Lock)
            {
                m_LatestFrame = null;
                m_Status = $"Connecting to {host}:{port}";
                m_Running = true;
                var generation = ++m_Generation;
                m_Thread = new Thread(() => ReadFrames(host, port, pairingCode, trustedLan, generation))
                { IsBackground = true, Name = "RemoteDesktop" };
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

        void ReadFrames(string host, int port, string pairingCode, bool trustedLan, int generation)
        {
            TcpClient client = null;
            try
            {
                client = new TcpClient { ReceiveTimeout = 5000, SendTimeout = 5000 };
                lock (m_Lock)
                {
                    if (!IsRunning(generation))
                        return;
                    m_Client = client;
                }
                client.Connect(host, port);
                using var stream = client.GetStream();
                stream.ReadTimeout = 5000;
                stream.WriteTimeout = 5000;
                if (!trustedLan)
                {
                    var request = Encoding.ASCII.GetBytes("PAIR " + pairingCode + "\\n");
                    stream.Write(request, 0, request.Length);
                    stream.Flush();
                    var response = ReadLine(stream);
                    if (!string.Equals(response, "OK PAIRED", StringComparison.Ordinal))
                        throw new InvalidDataException("Video pairing rejected — check the six-digit code");
                }
                SetStatus($"Connected to {host}:{port}", generation);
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

        static bool IsValidPairingCode(string code)
        {
            if (code == null || code.Length != 6)
                return false;
            foreach (var character in code)
                if (character < '0' || character > '9')
                    return false;
            return true;
        }

        static string ReadLine(Stream stream)
        {
            var line = new StringBuilder(64);
            while (line.Length < 128)
            {
                var value = stream.ReadByte();
                if (value < 0)
                    throw new EndOfStreamException("Pairing response ended unexpectedly");
                if (value == '\\n')
                    return line.ToString().TrimEnd('\\r');
                line.Append((char)value);
            }
            throw new InvalidDataException("Pairing response is too long");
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
