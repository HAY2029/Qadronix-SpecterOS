using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Phone -> PC upload of a screen recording plus session.log over the Desktop Streamer's
    /// control port (the same port that takes mouse commands: PAIR first, then one command per line).
    /// The upload client must pair with the current six-digit code before sending any file.
    ///   UPLOAD_RECORDING name.mp4 size  -> READY, size bytes -> OK UPLOAD_RECORDING saved size
    ///   UPLOAD_LOG size                  -> READY, size bytes -> OK UPLOAD_LOG saved size
    /// The checks in LogUnsafeReason mirror DesktopStreamer/uploads.py: a log with an API key,
    /// token, password, private key, PAIR line or the pairing code is never sent. Pure (no Unity
    /// dependency), so the EditMode tests run it directly.
    /// </summary>
    public static class RecordingUpload
    {
        public const int MaxRecordingBytes = 512 * 1024 * 1024;
        public const int MaxLogBytes = 512 * 1024;
        public const int MaxFileNameLength = 80;
        const RegexOptions Options = RegexOptions.CultureInvariant;

        static readonly Regex SafeFileName = new Regex("^[A-Za-z0-9][A-Za-z0-9._-]*$", Options);
        static readonly Regex SecretWord = new Regex(
            @"\b(?:groq_api_key|api[_-]?key|apikey|access[_-]?token|password|secret)\b",
            Options | RegexOptions.IgnoreCase);
        static readonly Regex Authorization = new Regex(
            @"\bauthorization\s*:|\bbearer\s+\S+", Options | RegexOptions.IgnoreCase);
        static readonly Regex Token = new Regex(
            @"\b(?:ghp_|gho_|ghs_|github_pat_|xox[baprs]-)[A-Za-z0-9_\-]{8,}", Options | RegexOptions.IgnoreCase);
        static readonly Regex PrivateKey = new Regex("-----BEGIN [A-Z ]*PRIVATE KEY-----", Options);
        static readonly Regex PairLine = new Regex(@"\bPAIR\s+\d{6}\b", Options | RegexOptions.IgnoreCase);

        /// <summary>True for a plain ASCII MP4 file name without folders (qadronix-20261222-101500.mp4).</summary>
        public static bool IsValidFileName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > MaxFileNameLength || name.Contains(".."))
                return false;
            if (!SafeFileName.IsMatch(name))
                return false;
            return name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True for exactly six ASCII digits, the Desktop Streamer's pairing code.</summary>
        public static bool IsValidPairingCode(string code)
        {
            if (code == null || code.Length != 6)
                return false;
            foreach (var character in code)
                if (character < '0' || character > '9')
                    return false;
            return true;
        }

        /// <summary>The wire command that announces a recording upload. Throws on bad input.</summary>
        public static string BuildRecordingCommand(string fileName, long size)
        {
            if (!IsValidFileName(fileName))
                throw new ArgumentException("unsafe recording file name", nameof(fileName));
            if (size <= 0 || size > MaxRecordingBytes)
                throw new ArgumentOutOfRangeException(nameof(size));
            return "UPLOAD_RECORDING " + fileName + " " + size.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The wire command that announces a session.log upload. Throws on bad input.</summary>
        public static string BuildLogCommand(long size)
        {
            if (size <= 0 || size > MaxLogBytes)
                throw new ArgumentOutOfRangeException(nameof(size));
            return "UPLOAD_LOG " + size.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Why the session log must not leave the phone, or null when it is safe to send: it may not
        /// hold an API key (gsk_...), a private key, a secret word (api_key, password, ...), an
        /// authorization/bearer header, a token (ghp_..., github_pat_..., xoxb-...), a PAIR line, the
        /// pairing code, control characters, or more than MaxLogBytes of UTF-8.
        /// </summary>
        public static string LogUnsafeReason(string text, string pairingCode)
        {
            if (text == null)
                return "السجل فارغ";
            if (Encoding.UTF8.GetByteCount(text) > MaxLogBytes)
                return "السجل كبير جداً";
            foreach (var character in text)
            {
                if (character == '\n' || character == '\r' || character == '\t')
                    continue;
                if (character < 32 || character == 127)
                    return "السجل يحوي رموزاً غير صالحة";
            }
            if (text.IndexOf("gsk_", StringComparison.OrdinalIgnoreCase) >= 0)
                return "السجل يحوي مفتاح API";
            if (PrivateKey.IsMatch(text))
                return "السجل يحوي مفتاحاً خاصاً";
            if (SecretWord.IsMatch(text))
                return "السجل يحوي كلمة سر";
            if (Authorization.IsMatch(text))
                return "السجل يحوي ترويسة ترخيص";
            if (Token.IsMatch(text))
                return "السجل يحوي رمزاً";
            if (PairLine.IsMatch(text))
                return "السجل يحوي أمر اقتران";
            if (!string.IsNullOrEmpty(pairingCode) &&
                Regex.IsMatch(text, "(?<!\\d)" + Regex.Escape(pairingCode) + "(?!\\d)", Options))
                return "السجل يحوي رمز الاقتران";
            return null;
        }

        public static bool IsLogSafe(string text, string pairingCode) => LogUnsafeReason(text, pairingCode) == null;
    }

    /// <summary>Outcome of one "أرسل إلى الحاسوب" press.</summary>
    public sealed class RecordingUploadResult
    {
        public bool Success;
        public string Message = string.Empty;
        public string SavedName = string.Empty;
        public bool LogSent;
    }

    /// <summary>
    /// Blocking upload client for RecordingCard (runs on a worker thread). Requires the current
    /// six-digit pairing code, sends the recording, then session.log only when LogUnsafeReason accepts it.
    /// Holds no Unity dependency; the message tells the user
    /// what happened in Arabic.
    /// </summary>
    public static class RecordingUploadClient
    {
        public const int DefaultControlPort = 7891;
        public const int DiscoveryPort = 7892;
        public const string TrustedPairLine = "PAIR TRUSTED";
        const int ConnectTimeoutMs = 5000;
        const int IoTimeoutMs = 15000;

        /// <summary>First control line. Throws rather than silently disabling authentication.</summary>
        public static string BuildPairLine(string pairingCode, bool trustedLan = false)
        {
            if (trustedLan)
                return TrustedPairLine;
            if (!RecordingUpload.IsValidPairingCode(pairingCode))
                throw new ArgumentException("A six-digit pairing code is required", nameof(pairingCode));
            return "PAIR " + pairingCode;
        }

        /// <summary>
        /// Listens for the DesktopStreamer's UDP discovery packet on port 7892 and returns the PC's
        /// host and control port, so an upload needs no host launch option; secure mode still needs pairingCode.
        /// </summary>
        public static bool TryDiscover(int timeoutMs, out string host, out int controlPort)
        {
            host = string.Empty;
            controlPort = DefaultControlPort;
            var deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(200, timeoutMs));
            UdpClient listener = null;
            try
            {
                listener = new UdpClient();
                listener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                listener.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
                while (DateTime.UtcNow < deadline)
                {
                    var remaining = (int)Math.Max(1, (deadline - DateTime.UtcNow).TotalMilliseconds);
                    listener.Client.ReceiveTimeout = Math.Min(remaining, 400);
                    var remote = new IPEndPoint(IPAddress.Any, 0);
                    var json = Encoding.UTF8.GetString(listener.Receive(ref remote));
                    if (!json.Contains("\"qadronix-specter\""))
                        continue;
                    var foundHost = ReadJsonString(json, "host");
                    var videoPort = ReadJsonInt(json, "port");
                    var foundControlPort = ReadJsonInt(json, "controlPort");
                    if (string.IsNullOrWhiteSpace(foundHost) || videoPort < 1 || videoPort > 65535 ||
                        foundControlPort < 1 || foundControlPort > 65535 || foundControlPort == videoPort)
                        continue;
                    // A wildcard or loopback host in the packet is replaced by where it came from.
                    if (foundHost == "0.0.0.0" || foundHost == "127.0.0.1")
                        foundHost = remote.Address.ToString();
                    host = foundHost;
                    controlPort = foundControlPort;
                    return true;
                }
            }
            catch (SocketException)
            {
                // Timeout or socket error: no PC found yet.
            }
            catch (Exception e) when (e is ObjectDisposedException || e is ArgumentException || e is IOException)
            {
                // Socket closed or unusable: report no PC found.
            }
            finally
            {
                listener?.Close();
            }
            return false;
        }

        static string ReadJsonString(string json, string key)
        {
            var marker = "\"" + key + "\":\"";
            var start = json.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
                return null;
            start += marker.Length;
            var end = json.IndexOf('"', start);
            return end > start ? json.Substring(start, end - start) : null;
        }

        static int ReadJsonInt(string json, string key)
        {
            var marker = "\"" + key + "\":";
            var start = json.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
                return 0;
            start += marker.Length;
            var end = start;
            while (end < json.Length && json[end] >= '0' && json[end] <= '9')
                end++;
            return end > start && int.TryParse(json.Substring(start, end - start), NumberStyles.None,
                CultureInfo.InvariantCulture, out var value) ? value : 0;
        }

        public static RecordingUploadResult SendRecording(string host, int port, string pairingCode, bool trustedLan,
            string filePath, string fileName, string logPath)
        {
            if (!trustedLan && !RecordingUpload.IsValidPairingCode(pairingCode))
                return Fail("أدخل رمز الاقتران المكوّن من 6 أرقام من DesktopStreamer أولاً.");
            if (string.IsNullOrWhiteSpace(host) || port < 1 || port > 65535)
                return Fail("لم يُعثر على حاسوب على الشبكة. شغّل DesktopStreamer على نفس شبكة الواي فاي.");
            if (!RecordingUpload.IsValidFileName(fileName))
                return Fail("اسم ملف التسجيل غير صالح");
            byte[] data;
            try
            {
                var info = new FileInfo(filePath ?? string.Empty);
                if (!info.Exists)
                    return Fail("ملف التسجيل غير موجود");
                if (info.Length <= 0 || info.Length > RecordingUpload.MaxRecordingBytes)
                    return Fail("حجم التسجيل غير مسموح");
                data = File.ReadAllBytes(filePath);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException ||
                                      e is NotSupportedException)
            {
                return Fail("تعذر قراءة التسجيل: " + e.Message);
            }

            TcpClient client = null;
            try
            {
                client = new TcpClient { NoDelay = true };
                var connect = client.BeginConnect(host, port, null, null);
                if (!connect.AsyncWaitHandle.WaitOne(ConnectTimeoutMs))
                    return Fail("تعذر الاتصال بالحاسوب. تأكد من تشغيل DesktopStreamer على نفس الشبكة.");
                client.EndConnect(connect);
                using var stream = client.GetStream();
                stream.ReadTimeout = IoTimeoutMs;
                stream.WriteTimeout = IoTimeoutMs;

                WriteLine(stream, BuildPairLine(pairingCode, trustedLan));
                var pairing = ReadLine(stream);
                if (pairing.StartsWith("ERR", StringComparison.Ordinal))
                {
                    if (pairing.IndexOf("locked", StringComparison.OrdinalIgnoreCase) >= 0)
                        return Fail("تم قفل الاقتران مؤقتاً بعد محاولات خاطئة. انتظر دقيقة ثم أعد المحاولة.");

                    return Fail("رمز الاقتران غير صحيح");
                }
                if (pairing != "OK PAIRED")
                    return Fail("رد غير متوقع من الحاسوب");

                WriteLine(stream, RecordingUpload.BuildRecordingCommand(fileName, data.LongLength));
                var ready = ReadLine(stream);
                if (ready != "READY")
                    return Fail("رفض الحاسوب التسجيل: " + ready);
                stream.Write(data, 0, data.Length);
                stream.Flush();
                var saved = ReadLine(stream);
                if (!saved.StartsWith("OK UPLOAD_RECORDING ", StringComparison.Ordinal))
                    return Fail("رفض الحاسوب التسجيل: " + saved);
                var parts = saved.Split(' ');
                var result = new RecordingUploadResult
                {
                    Success = true,
                    SavedName = parts.Length > 2 ? parts[2] : fileName,
                };
                result.Message = "تم إرسال التسجيل إلى الحاسوب (" + result.SavedName + ")";

                // session.log goes along only after the strict secret check; on Android it is the
                // file SessionLog writes in Application.persistentDataPath.
                string logText;
                long logLength;
                if (ReadLog(logPath, out logText, out logLength))
                {
                    var reason = RecordingUpload.LogUnsafeReason(logText, pairingCode);
                    if (reason != null)
                    {
                        result.Message += " — لم يُرسل session.log (" + reason + ")";
                    }
                    else
                    {
                        var logBytes = Encoding.UTF8.GetBytes(logText);
                        WriteLine(stream, RecordingUpload.BuildLogCommand(logBytes.LongLength));
                        var logReady = ReadLine(stream);
                        var logResponse = logReady;
                        if (logReady == "READY")
                        {
                            stream.Write(logBytes, 0, logBytes.Length);
                            stream.Flush();
                            logResponse = ReadLine(stream);
                        }
                        if (logResponse.StartsWith("OK UPLOAD_LOG", StringComparison.Ordinal))
                        {
                            result.LogSent = true;
                            result.Message += " مع session.log";
                        }
                        else
                        {
                            result.Message += " — لم يُرسل session.log (" + logResponse + ")";
                        }
                    }
                }
                else if (logLength > 0)
                {
                    result.Message += " — لم يُرسل session.log (السجل كبير جداً)";
                }
                return result;
            }
            catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException ||
                                      e is InvalidOperationException || e is ArgumentException)
            {
                return Fail("تعذر الاتصال بالحاسوب: " + e.Message);
            }
            finally
            {
                try
                {
                    client?.Close();
                }
                catch (Exception)
                {
                    // Closing only.
                }
            }
        }

        // True with the log's text when it exists and is small enough to check; logLength is the
        // file's size even when it was too large to read.
        static bool ReadLog(string logPath, out string text, out long length)
        {
            text = null;
            length = 0;
            if (string.IsNullOrEmpty(logPath))
                return false;
            try
            {
                var info = new FileInfo(logPath);
                if (!info.Exists)
                    return false;
                length = info.Length;
                if (length <= 0 || length > RecordingUpload.MaxLogBytes * 4L)
                    return false;
                text = File.ReadAllText(logPath, Encoding.UTF8);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException ||
                                      e is NotSupportedException || e is DecoderFallbackException)
            {
                length = 0;
                return false;
            }
        }

        static RecordingUploadResult Fail(string message) => new() { Success = false, Message = message };

        static void WriteLine(Stream stream, string line)
        {
            var bytes = Encoding.ASCII.GetBytes(line + "\n");
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }

        static string ReadLine(Stream stream)
        {
            var line = new StringBuilder(64);
            while (line.Length < 512)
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
