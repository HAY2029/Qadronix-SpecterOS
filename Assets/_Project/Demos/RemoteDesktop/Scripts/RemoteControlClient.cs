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

        public void Connect(string host, int port)
        {
            Stop();
            lock (m_Lock)
            {
                m_Commands.Clear();
                m_Running = true;
                m_Status = $"Connecting to {host}:{port}";
                var generation = ++m_Generation;
                m_Thread = new Thread(() => Run(host, port, generation))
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

        void Run(string host, int port, int generation)
        {
            TcpClient client = null;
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
                SetStatus($"Connected to {host}:{port}", generation);
                using var stream = client.GetStream();
                stream.ReadTimeout = 3000;
                while (IsRunning(generation))
                {
                    var command = TakeCommand();
                    if (command == null)
                    {
                        Thread.Sleep(8);
                        continue;
                    }
                    var bytes = Encoding.ASCII.GetBytes(command + "\n");
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();
                    var response = ReadLine(stream);
                    if (!response.StartsWith("OK ", StringComparison.Ordinal))
                        SetStatus("Control command rejected: " + response, generation);
                }
            }
            catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException ||
                                      e is ArgumentException || e is InvalidOperationException)
            {
                if (IsRunning(generation))
                    SetStatus("Control disconnected: " + e.Message, generation);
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
