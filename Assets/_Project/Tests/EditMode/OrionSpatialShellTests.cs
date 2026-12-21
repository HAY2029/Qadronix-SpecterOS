using CardboardXR.Hands;
using CardboardXR.UI;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Stereo.Tests
{
    public class OrionSpatialShellTests
    {
        [Test]
        public void TrackingFallbackResolvesSafelyForEveryMode()
        {
            Assert.AreEqual(SpatialTrackingFallback.ArCore6Dof,
                SpatialPipelineState.ResolveTrackingFallback(true, true, true));
            Assert.AreEqual(SpatialTrackingFallback.HudLockedFallback,
                SpatialPipelineState.ResolveTrackingFallback(true, true, false));
            Assert.AreEqual(SpatialTrackingFallback.ThreeDofGyro,
                SpatialPipelineState.ResolveTrackingFallback(true, false, false));
            Assert.AreEqual(SpatialTrackingFallback.HudLockedFallback,
                SpatialPipelineState.ResolveTrackingFallback(false, true, true));

            Assert.AreEqual("6DoF AR", SpatialPipelineState.FormatTrackingLabel(SpatialTrackingFallback.ArCore6Dof));
            Assert.AreEqual("3DoF Gyro", SpatialPipelineState.FormatTrackingLabel(SpatialTrackingFallback.ThreeDofGyro));
            Assert.AreEqual("HUD Fallback", SpatialPipelineState.FormatTrackingLabel(SpatialTrackingFallback.HudLockedFallback));
        }

        [Test]
        public void VoicePipelineResolvesAllStagesIncludingCancelAndError()
        {
            Assert.AreEqual(VoicePipelineStage.Idle,
                SpatialPipelineState.ResolveVoiceStage("Ready", false, false));
            Assert.AreEqual(VoicePipelineStage.Listening,
                SpatialPipelineState.ResolveVoiceStage("Listening...", true, false));
            Assert.AreEqual(VoicePipelineStage.Processing,
                SpatialPipelineState.ResolveVoiceStage("Thinking...", false, false));
            Assert.AreEqual(VoicePipelineStage.Executing,
                SpatialPipelineState.ResolveVoiceStage("Opening RemoteDesktop", false, false));
            Assert.AreEqual(VoicePipelineStage.Cancelled,
                SpatialPipelineState.ResolveVoiceStage("Thinking...", false, true));
            Assert.AreEqual(VoicePipelineStage.Error,
                SpatialPipelineState.ResolveVoiceStage("Groq key missing", false, false));
            Assert.AreEqual(VoicePipelineStage.Completed,
                SpatialPipelineState.ResolveVoiceStage("Window resize applied for factor 1.50", false, false));
        }

        [Test]
        public void BrowserUrlNormalizationHandlesUrlsHostsQueriesAndEmptyInput()
        {
            var empty = SpatialPipelineState.NormalizeUrl("   ");
            Assert.AreEqual(SpatialPipelineState.DefaultHomeUrl, empty.url);
            Assert.IsFalse(empty.isSearch);

            var full = SpatialPipelineState.NormalizeUrl("https://example.com/test");
            Assert.AreEqual("https://example.com/test", full.url);
            Assert.IsFalse(full.isSearch);

            var host = SpatialPipelineState.NormalizeUrl("openai.com");
            Assert.AreEqual("https://openai.com", host.url);
            Assert.IsFalse(host.isSearch);

            var query = SpatialPipelineState.NormalizeUrl("orion ar glasses");
            Assert.IsTrue(query.isSearch);
            Assert.AreEqual("orion ar glasses", query.query);
            Assert.IsTrue(query.url.StartsWith("https://www.google.com/search?q="));
        }

        [Test]
        public void BrowserNavigationHistorySupportsBackForwardAndBranching()
        {
            var history = new SpatialBrowserWindow.NavigationHistory(SpatialPipelineState.DefaultHomeUrl);
            Assert.IsFalse(history.CanGoBack);
            Assert.IsFalse(history.CanGoForward);

            history.Push("https://a.example");
            history.Push("https://b.example");
            Assert.IsTrue(history.CanGoBack);
            Assert.AreEqual("https://b.example", history.Current);

            Assert.IsTrue(history.TryGoBack(out var prev));
            Assert.AreEqual("https://a.example", prev);
            Assert.IsTrue(history.CanGoForward);

            history.Push("https://c.example");
            Assert.IsFalse(history.CanGoForward);
            Assert.AreEqual("https://c.example", history.Current);
            Assert.AreEqual(3, history.Count);

            Assert.IsTrue(history.TryGoBack(out prev));
            Assert.AreEqual("https://a.example", prev);
            Assert.IsTrue(history.TryGoForward(out var next));
            Assert.AreEqual("https://c.example", next);
        }

        [Test]
        public void ShellIconsAllExistInM3IconTable()
        {
            string[] icons =
            {
                "chevron_left", "chevron_right", "refresh", "home", "my_location",
                "visibility", "open_with", "close", "apps", "auto_awesome",
                "stop", "view_in_ar", "view_agenda", "settings", "edit", "aspect_ratio",
            };
            foreach (var icon in icons)
                Assert.IsTrue(M3Icons.Codepoints.ContainsKey(icon), $"Missing M3 icon: {icon}");
        }

        [Test]
        public void HudAndDockStateTogglesWorkWithoutCanvasAwake()
        {
            var go = new GameObject("Orion Shell Test");
            try
            {
                var hud = go.AddComponent<SpecterWindowHud>();
                hud.SetAcceptKeyboardInput(false);
                Assert.IsFalse(hud.AcceptsKeyboardInput);
                hud.CancelActiveCommand();
                Assert.AreEqual(VoicePipelineStage.Cancelled, hud.CurrentVoiceStage);

                var dock = go.AddComponent<SpecterDockBar>();
                dock.SetDockVisible(false);
                Assert.IsFalse(dock.IsDockVisible);
                Assert.IsFalse(dock.IsQuickMenuOpen);
                dock.SetDockVisible(true);
                dock.SetQuickMenuOpen(true);
                Assert.IsTrue(dock.IsQuickMenuOpen);
                dock.SetMicMuted(true);
                Assert.IsTrue(dock.IsMicMuted);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
