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
    }
}
