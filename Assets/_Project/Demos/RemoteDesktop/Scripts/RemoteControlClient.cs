using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace CardboardXR.Demos.RemoteDesktop
{
    /// <summary>Sends mouse commands on a worker thread over the separate control TCP port.</summary>
    public sealed class RemoteControlClient : IDisposable
    {
        public const string TrustedPairLine = "PAIR TRUSTED";
        readonly object m_Lock = new();
        readonly Queue<string> m_Commands = new();
        TcpClient m_Client;
        Thread m_Thread;
        bool m_Running;
        int m_Generation;
        string m_Status = "Stopped";

        public string Status
        {
            get { lock (m_Lock) return m_Status; }
        }

        public bool IsConnected
        {
            get { lock (m_Lock) return m_Running && m_Client != null && m_Client.Connected; }
        }

        // Fail closed: never downgrade an absent or malformed pairing code to trusted mode.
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
            var pairLine = trustedLan ? TrustedPairLine : "PAIR " + pairingCode;
            lock (m_Lock)
            {
                m_Commands.Clear();
                m_Running = true;
                m_Status = $"Connecting to {host}:{port}";
                var generation = ++m_Generation;
                m_Thread = new Thread(() => Run(host, port, pairLine, generation))
                {
                    IsBackground = true,
                    Name = "RemoteDesktopControl",
                };
                m_Thread.Start();
            }
        }

        public bool Send(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
                return false;
            lock (m_Lock)
            {
                if (!m_Running || m_Client == null || !m_Client.Connected || m_Commands.Count >= 128)
                    return false;
                m_Commands.Enqueue(command);
                return true;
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
                m_Commands.Clear();
                thread = m_Thread;
                m_Thread = null;
                m_Status = "Stopped";
            }
            if (thread != null && thread != Thread.CurrentThread)
                thread.Join(500);
        }

        public void Dispose() => Stop();

        void Run(string host, int port, string pairLine, int generation)
        {
            var reconnects = 0;
            while (IsRunning(generation))
            {
                TcpClient client = null;
                DateTime? pairedAt = null;
                try
                {
                    client = new TcpClient { ReceiveTimeout = 3000, SendTimeout = 3000, NoDelay = true };
                    lock (m_Lock)
                    {
                        if (!IsRunning(generation))
                            return;
                        m_Client = client;
                    }
                    client.Connect(host, port);
                    using var stream = client.GetStream();
                    stream.ReadTimeout = 3000;
                    var pairing = Encoding.ASCII.GetBytes(pairLine + "\n");
                    stream.Write(pairing, 0, pairing.Length);
                    stream.Flush();
                    var pairingResponse = ReadLine(stream);
                    if (!string.Equals(pairingResponse, "OK PAIRED", StringComparison.Ordinal))
                        throw new PairingRejectedException(
                            "DesktopStreamer rejected the control connection (check the six-digit pairing code)");

                    SetStatus($"Connected to {host}:{port}", generation);
                    pairedAt = DateTime.UtcNow;
                    while (IsRunning(generation))
                    {
                        var command = TakeCommand();
                        if (command == null)
                        {
                            if (IsDisconnected(client))
                                throw new IOException("Control connection closed");
                            Thread.Sleep(50);
                            continue;
                        }
                        var bytes = Encoding.UTF8.GetBytes(command + "\n");
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush();
                        var response = ReadLine(stream);
                        if (!response.StartsWith("OK ", StringComparison.Ordinal))
                            SetStatus("Control command rejected: " + response, generation);
                    }
                }
                catch (PairingRejectedException e)
                {
                    SetStatus(e.Message, generation);
                    return;
                }
                catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException ||
                                          e is ArgumentException || e is InvalidOperationException)
                {
                    if (!IsRunning(generation))
                        return;
                    if (pairedAt.HasValue && DateTime.UtcNow - pairedAt.Value >= TimeSpan.FromSeconds(30))
                        reconnects = 0;
                    if (reconnects >= 5)
                    {
                        SetStatus("Control reconnect failed after 5 attempts", generation);
                        return;
                    }
                    reconnects++;
                    var delayMs = Math.Min(8000, 500 << (reconnects - 1));
                    SetStatus($"Control disconnected; retry {reconnects}/5 in {delayMs / 1000f:F1}s", generation);
                    if (!WaitForReconnectDelay(delayMs, generation))
                        return;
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
        }

        bool WaitForReconnectDelay(int milliseconds, int generation)
        {
            var elapsed = 0;
            while (elapsed < milliseconds && IsRunning(generation))
            {
                var slice = Math.Min(100, milliseconds - elapsed);
                Thread.Sleep(slice);
                elapsed += slice;
            }
            return IsRunning(generation);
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

        static bool IsDisconnected(TcpClient client)
        {
            try
            {
                return client.Client.Poll(0, SelectMode.SelectRead) && client.Client.Available == 0;
            }
            catch (SocketException)
            {
                return true;
            }
        }

        sealed class PairingRejectedException : Exception
        {
            public PairingRejectedException(string message) : base(message) { }
        }

        string TakeCommand()
        {
            lock (m_Lock)
                return m_Commands.Count > 0 ? m_Commands.Dequeue() : null;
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

        static string ReadLine(Stream stream)
        {
            var line = new StringBuilder(64);
            while (line.Length < 4096)
            {
                var value = stream.ReadByte();
                if (value < 0 || value == '\n')
                    break;
                if (value != '\r')
                    line.Append((char)value);
            }
            return line.ToString();
        }
    }
}
