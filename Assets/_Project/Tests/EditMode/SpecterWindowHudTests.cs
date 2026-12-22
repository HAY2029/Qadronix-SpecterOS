using CardboardXR.Hands;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Stereo.Tests
{
    public class SpecterWindowHudTests
    {
        [Test]
        public void NetworkStatusFormatsReachabilityStates()
        {
            Assert.AreEqual(("Wi-Fi", true), SpecterWindowHud.FormatNetworkStatus(NetworkReachability.ReachableViaLocalAreaNetwork));
            Assert.AreEqual(("Cellular", true), SpecterWindowHud.FormatNetworkStatus(NetworkReachability.ReachableViaCarrierDataNetwork));
            Assert.AreEqual(("Offline", false), SpecterWindowHud.FormatNetworkStatus(NetworkReachability.NotReachable));
        }

        [Test]
        public void PulseValueStaysWithinUnitRange()
        {
            for (var t = 0f; t < 10f; t += 0.25f)
            {
                var value = SpecterWindowHud.PulseValue(t);
                Assert.That(value, Is.InRange(0f, 1f));
            }
        }

        [Test]
        public void PipelineBadgeAndStatusUpdateProgrammatically()
        {
            var go = new GameObject("HUD Test");
            try
            {
                var hud = go.AddComponent<SpecterWindowHud>();
                Assert.AreEqual("Speech-to-Text → LLM", hud.PipelineStage);

                hud.SetPipelineStage("LLM → Action Executor");
                Assert.AreEqual("LLM → Action Executor", hud.PipelineStage);

                hud.SetPipelineStage("   ");
                Assert.AreEqual("Speech-to-Text → LLM", hud.PipelineStage);

                hud.SetStatusText("جاري المعالجة...", isProcessing: true);
                Assert.IsTrue(hud.IsProcessing);

                hud.SetStatusText("Window resize applied", isProcessing: false, isResponse: true);
                Assert.IsFalse(hud.IsProcessing);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void AIStatusClassifiesProcessingIdleErrorAndResponseStates()
        {
            Assert.AreEqual(("جاري المعالجة...", true, false), SpecterWindowHud.ClassifyAIStatus("Thinking..."));
            Assert.AreEqual(("Listening...", false, false), SpecterWindowHud.ClassifyAIStatus("Listening..."));
            Assert.AreEqual(("Transcription failed", false, false), SpecterWindowHud.ClassifyAIStatus("Transcription failed"));
            Assert.AreEqual(("Groq key missing", false, false), SpecterWindowHud.ClassifyAIStatus("Groq key missing"));
            Assert.AreEqual(("No microphone", false, false), SpecterWindowHud.ClassifyAIStatus("No microphone"));
            Assert.AreEqual(("Window resize applied for factor 1.50", false, true),
                SpecterWindowHud.ClassifyAIStatus("Window resize applied for factor 1.50"));
            Assert.AreEqual(("أسمعك", false, false), SpecterWindowHud.ClassifyAIStatus("أسمعك"));
            Assert.AreEqual(("أفكر", true, false), SpecterWindowHud.ClassifyAIStatus("أفكر"));
            Assert.AreEqual(("تم", false, true), SpecterWindowHud.ClassifyAIStatus("تم"));
        }

        [Test]
        public void SearchFieldClearsAndHandlesNullInputSafely()
        {
            var go = new GameObject("HUD Input Test");
            try
            {
                var hud = go.AddComponent<SpecterWindowHud>();
                if (hud.SearchInput == null)
                    Assert.Ignore("HUD builds its canvas in Awake when executed in runtime mode.");
                hud.SearchInput.text = "HELLO";
                hud.ClearSearchInput();
                Assert.AreEqual(string.Empty, hud.SearchInput.text);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
