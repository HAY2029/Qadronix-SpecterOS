using CardboardXR.Hands;
using NUnit.Framework;

namespace CardboardXR.Stereo.Tests
{
    public class GroqBuildKeyTests
    {
        [Test]
        public void BuildTimeKeyIsTheLastFallback()
        {
            Assert.AreEqual("env", GroqKeyStore.ResolveKey("env", "saved", "serialized", "build"));
            Assert.AreEqual("saved", GroqKeyStore.ResolveKey("", "saved", "serialized", "build"));
            Assert.AreEqual("serialized", GroqKeyStore.ResolveKey("", "", "serialized", "build"));
            Assert.AreEqual("build", GroqKeyStore.ResolveKey("", "", "", "build"));
            Assert.AreEqual(string.Empty, GroqKeyStore.ResolveKey("", "", "", ""));
            Assert.AreEqual(string.Empty, GroqKeyStore.ResolveKey(null, null, null, null));
        }

        [Test]
        public void KeySourceDistinguishesBuildFromInputAndNone()
        {
            Assert.AreEqual(GroqKeyStore.KeySource.Input,
                GroqKeyStore.ResolveSource("env", "", "", "build"));
            Assert.AreEqual(GroqKeyStore.KeySource.Input,
                GroqKeyStore.ResolveSource("", "saved", "", "build"));
            Assert.AreEqual(GroqKeyStore.KeySource.Input,
                GroqKeyStore.ResolveSource("", "", "serialized", "build"));
            Assert.AreEqual(GroqKeyStore.KeySource.Build,
                GroqKeyStore.ResolveSource("", "", "", "build"));
            Assert.AreEqual(GroqKeyStore.KeySource.None,
                GroqKeyStore.ResolveSource("", "", "", ""));
            Assert.AreEqual("المفتاح مضبوط (من البناء)", GroqKeyStore.StatusText(GroqKeyStore.KeySource.Build));
            Assert.AreEqual("المفتاح مضبوط (من الإدخال)", GroqKeyStore.StatusText(GroqKeyStore.KeySource.Input));
            Assert.AreEqual("غير مضبوط", GroqKeyStore.StatusText(GroqKeyStore.KeySource.None));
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
