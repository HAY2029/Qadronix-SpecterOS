using CardboardXR.Hands;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Stereo.Tests
{
    public class GroqBuildKeyTests
    {
        [Test]
        public void BuildTimeKeyIsIgnored()
        {
            Assert.AreEqual("env", GroqKeyStore.ResolveKey("env", "saved", "serialized", "build"));
            Assert.AreEqual("saved", GroqKeyStore.ResolveKey("", "saved", "serialized", "build"));
            Assert.AreEqual(string.Empty, GroqKeyStore.ResolveKey("", "", "serialized", "build"));
            Assert.AreEqual(string.Empty, GroqKeyStore.ResolveKey("", "", "", "build"));
            Assert.AreEqual(string.Empty, GroqKeyStore.ResolveKey("", "", "", ""));
            Assert.AreEqual(string.Empty, GroqKeyStore.ResolveKey(null, null, null, null));
        }

        [Test]
        public void KeySourceDistinguishesInputFromNone()
        {
            Assert.AreEqual(GroqKeyStore.KeySource.Input,
                GroqKeyStore.ResolveSource("env", "", "", "build"));
            Assert.AreEqual(GroqKeyStore.KeySource.Input,
                GroqKeyStore.ResolveSource("", "saved", "", "build"));
            Assert.AreEqual(GroqKeyStore.KeySource.None,
                GroqKeyStore.ResolveSource("", "", "serialized", "build"));
            Assert.AreEqual(GroqKeyStore.KeySource.None,
                GroqKeyStore.ResolveSource("", "", "", "build"));
            Assert.AreEqual(GroqKeyStore.KeySource.None,
                GroqKeyStore.ResolveSource("", "", "", ""));
            Assert.AreEqual("المفتاح مضبوط (من الإدخال)", GroqKeyStore.StatusText(GroqKeyStore.KeySource.Input));
            Assert.AreEqual("غير مضبوط", GroqKeyStore.StatusText(GroqKeyStore.KeySource.None));
        }

        [Test]
        public void PublishBuildsNeverInjectTheKey()
        {
            Assert.IsFalse(GroqKeyStore.ShouldInjectBuildKey(publishBuild: true, "gsk_example"));
            Assert.IsFalse(GroqKeyStore.ShouldInjectBuildKey(publishBuild: false, "gsk_example"));
            Assert.IsFalse(GroqKeyStore.ShouldInjectBuildKey(publishBuild: false, ""));
            Assert.IsFalse(GroqKeyStore.ShouldInjectBuildKey(publishBuild: false, null));
            Assert.IsTrue(GroqKeyStore.IsPublishValue("true"));
            Assert.IsTrue(GroqKeyStore.IsPublishValue("TRUE"));
            Assert.IsTrue(GroqKeyStore.IsPublishValue("1"));
            Assert.IsTrue(GroqKeyStore.IsPublishValue("yes"));
            Assert.IsFalse(GroqKeyStore.IsPublishValue("false"));
            Assert.IsFalse(GroqKeyStore.IsPublishValue("0"));
            Assert.IsFalse(GroqKeyStore.IsPublishValue(""));
            Assert.IsFalse(GroqKeyStore.IsPublishValue(null));
        }

        [Test]
        public void UserKeyIsKeptInMemoryAndNeverWrittenToPlayerPrefs()
        {
            var previousKey = PlayerPrefs.GetString(GroqKeyStore.PrefsKey, string.Empty);
            var previousVerified = PlayerPrefs.GetInt(GroqKeyStore.VerifiedPrefsKey, 0);
            try
            {
                PlayerPrefs.DeleteKey(GroqKeyStore.PrefsKey);
                PlayerPrefs.DeleteKey(GroqKeyStore.VerifiedPrefsKey);
                GroqKeyStore.Clear();
                GroqKeyStore.Save("gsk_session_test");
                Assert.AreEqual("gsk_session_test", GroqKeyStore.ResolveKey(string.Empty));
                Assert.IsTrue(GroqKeyStore.HasStoredKey);
                Assert.IsFalse(PlayerPrefs.HasKey(GroqKeyStore.PrefsKey));
                GroqKeyStore.Clear();
                Assert.AreEqual(string.Empty, GroqKeyStore.ResolveKey(string.Empty));
            }
            finally
            {
                GroqKeyStore.Clear();
                if (!string.IsNullOrEmpty(previousKey))
                {
                    PlayerPrefs.SetString(GroqKeyStore.PrefsKey, previousKey);
                    GroqKeyStore.Save(previousKey);
                }
                if (previousVerified != 0)
                    PlayerPrefs.SetInt(GroqKeyStore.VerifiedPrefsKey, previousVerified);
                else
                    PlayerPrefs.DeleteKey(GroqKeyStore.VerifiedPrefsKey);
                PlayerPrefs.Save();
            }
        }

        [Test]
        public void LegacyPlaintextKeyIsMigratedToMemoryAndDeleted()
        {
            var previousKey = PlayerPrefs.GetString(GroqKeyStore.PrefsKey, string.Empty);
            var previousVerified = PlayerPrefs.GetInt(GroqKeyStore.VerifiedPrefsKey, 0);
            try
            {
                GroqKeyStore.Clear();
                PlayerPrefs.SetString(GroqKeyStore.PrefsKey, "gsk_legacy_test");
                PlayerPrefs.Save();
                Assert.AreEqual("gsk_legacy_test", GroqKeyStore.ResolveKey(string.Empty));
                Assert.IsFalse(PlayerPrefs.HasKey(GroqKeyStore.PrefsKey),
                    "legacy plaintext must be deleted after migration");
                Assert.IsTrue(GroqKeyStore.HasStoredKey);
            }
            finally
            {
                GroqKeyStore.Clear();
                if (!string.IsNullOrEmpty(previousKey))
                {
                    PlayerPrefs.SetString(GroqKeyStore.PrefsKey, previousKey);
                    PlayerPrefs.Save();
                }
                if (previousVerified != 0)
                    PlayerPrefs.SetInt(GroqKeyStore.VerifiedPrefsKey, previousVerified);
                else
                    PlayerPrefs.DeleteKey(GroqKeyStore.VerifiedPrefsKey);
                PlayerPrefs.Save();
            }
        }

        [Test]
        public void ConnectionFailureExplainsTheReasonWithoutTheKey()
        {
            Assert.AreEqual("المفتاح غير مضبوط", AICommandController.ConnectionNoKey);
            StringAssert.Contains("غير صالح", AICommandController.DescribeConnectionFailure(401, "Unauthorized"));
            StringAssert.Contains("غير صالح", AICommandController.DescribeConnectionFailure(403, "Forbidden"));
            StringAssert.Contains("حد الطلبات", AICommandController.DescribeConnectionFailure(429, "Too Many Requests"));
            StringAssert.Contains("خادم Groq", AICommandController.DescribeConnectionFailure(503, "Service Unavailable"));
            StringAssert.Contains("HTTP 404", AICommandController.DescribeConnectionFailure(404, "Not Found"));
            StringAssert.Contains("الشبكة", AICommandController.DescribeConnectionFailure(0, "Cannot resolve host"));
            StringAssert.Contains("مهلة", AICommandController.DescribeConnectionFailure(0, "Request timeout"));
        }
    }
}
