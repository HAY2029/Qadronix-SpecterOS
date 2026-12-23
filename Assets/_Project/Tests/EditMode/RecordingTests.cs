using System;
using CardboardXR.Hands;
using NUnit.Framework;

namespace CardboardXR.Stereo.Tests
{
    // Screen recording upload: the pure checks that guard the control-port protocol and the
    // session.log secret scan (mirrored in DesktopStreamer/uploads.py and its Python tests).
    public class RecordingTests
    {
        [Test]
        public void RecordingNamesMustBeSafeMp4()
        {
            Assert.IsTrue(RecordingUpload.IsValidFileName("qadronix-20261222-101500.mp4"));
            Assert.IsTrue(RecordingUpload.IsValidFileName("clip.MP4"));
            Assert.IsFalse(RecordingUpload.IsValidFileName(null));
            Assert.IsFalse(RecordingUpload.IsValidFileName(""));
            Assert.IsFalse(RecordingUpload.IsValidFileName("../clip.mp4"));
            Assert.IsFalse(RecordingUpload.IsValidFileName("a/b.mp4"));
            Assert.IsFalse(RecordingUpload.IsValidFileName("a\\b.mp4"));
            Assert.IsFalse(RecordingUpload.IsValidFileName(".hidden.mp4"));
            Assert.IsFalse(RecordingUpload.IsValidFileName("-clip.mp4"));
            Assert.IsFalse(RecordingUpload.IsValidFileName("clip.mov"));
            Assert.IsFalse(RecordingUpload.IsValidFileName("clip name.mp4"));
            Assert.IsFalse(RecordingUpload.IsValidFileName("clip.mp4\n"));
            Assert.IsFalse(RecordingUpload.IsValidFileName(new string('x', 81) + ".mp4"));
        }

        [Test]
        public void PairingCodesAreSixAsciiDigits()
        {
            Assert.IsTrue(RecordingUpload.IsValidPairingCode("482731"));
            Assert.IsFalse(RecordingUpload.IsValidPairingCode("48273"));
            Assert.IsFalse(RecordingUpload.IsValidPairingCode("4827310"));
            Assert.IsFalse(RecordingUpload.IsValidPairingCode("48273a"));
            Assert.IsFalse(RecordingUpload.IsValidPairingCode("٤٨٢٧٣١"));
            Assert.IsFalse(RecordingUpload.IsValidPairingCode(null));
        }

        [Test]
        public void ControlPairLineRequiresSixDigitCode()
        {
            Assert.AreEqual("PAIR 482731", RecordingUploadClient.BuildPairLine("482731"));
            Assert.AreEqual("PAIR TRUSTED", RecordingUploadClient.BuildPairLine(string.Empty, trustedLan: true));
            Assert.Throws<ArgumentException>(() => RecordingUploadClient.BuildPairLine(string.Empty));
            Assert.Throws<ArgumentException>(() => RecordingUploadClient.BuildPairLine("12345"));
        }

        [Test]
        public void UploadCommandsMatchTheStreamerProtocol()
        {
            Assert.AreEqual("UPLOAD_RECORDING clip.mp4 1234", RecordingUpload.BuildRecordingCommand("clip.mp4", 1234));
            Assert.AreEqual("UPLOAD_LOG 99", RecordingUpload.BuildLogCommand(99));
            Assert.Throws<ArgumentException>(() => RecordingUpload.BuildRecordingCommand("../clip.mp4", 10));
            Assert.Throws<ArgumentOutOfRangeException>(() => RecordingUpload.BuildRecordingCommand("clip.mp4", 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => RecordingUpload.BuildRecordingCommand("clip.mp4",
                RecordingUpload.MaxRecordingBytes + 1L));
            Assert.Throws<ArgumentOutOfRangeException>(() => RecordingUpload.BuildLogCommand(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => RecordingUpload.BuildLogCommand(RecordingUpload.MaxLogBytes + 1));
        }

        [Test]
        public void SafeSessionLogIsAccepted()
        {
            const string log = "10:15:00.123 Log [Room] Setup step 1: scan the room\n" +
                               "10:15:01.000 Log [AI] Command done in 712 ms\n";
            Assert.IsTrue(RecordingUpload.IsLogSafe(log, "482731"));
            Assert.IsNull(RecordingUpload.LogUnsafeReason(log, "482731"));
            Assert.IsTrue(RecordingUpload.IsLogSafe("id 14827310 is not the code", "482731"));
        }

        [Test]
        public void SessionLogWithSecretsOrPairingCodeIsRejected()
        {
            var unsafeLines = new[]
            {
                "key gsk_abcdefghijklmnopqrstuvwxyz0123456789",
                "GROQ_API_KEY=abc",
                "Authorization: Bearer abc.def",
                "token ghp_abcdefgh12345678",
                "-----BEGIN RSA PRIVATE KEY-----",
                "password hunter2",
                "PAIR 482731",
                "code 482731 to pair",
                "bad \u0000 byte",
            };
            foreach (var line in unsafeLines)
            {
                Assert.IsNotNull(RecordingUpload.LogUnsafeReason(line, "482731"), line);
                Assert.IsFalse(RecordingUpload.IsLogSafe(line, "482731"), line);
            }
            Assert.IsNotNull(RecordingUpload.LogUnsafeReason(new string('x', RecordingUpload.MaxLogBytes + 1), "482731"));
            Assert.IsNotNull(RecordingUpload.LogUnsafeReason(null, "482731"));
        }

        [Test]
        public void RecordingLimitsMatchTheRequirements()
        {
            Assert.AreEqual(120, ScreenRecorder.MaxSeconds, "the recording stops after two minutes");
        }

        [Test]
        public void SendWithoutPairingFailsWithoutTouchingTheNetwork()
        {
            var result = RecordingUploadClient.SendRecording(string.Empty, RecordingUploadClient.DefaultControlPort,
                string.Empty, false, "missing.mp4", "clip.mp4", null);
            Assert.IsFalse(result.Success);
            Assert.IsNotEmpty(result.Message);
            var missingCode = RecordingUploadClient.SendRecording("192.0.2.1", 7891, string.Empty,
                false, "missing.mp4", "clip.mp4", null);
            Assert.IsFalse(missingCode.Success);
            StringAssert.Contains("رمز الاقتران", missingCode.Message);
            var wrongCode = RecordingUploadClient.SendRecording("192.0.2.1", 7891, "12345",
                false, "missing.mp4", "clip.mp4", null);
            Assert.IsFalse(wrongCode.Success);
        }
    }
}
