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
            Assert.AreEqual(VoicePipelineStage.Cancelled,
                SpatialPipelineState.ResolveVoiceStage("Cancelled", false, false));
            Assert.AreEqual(VoicePipelineStage.Error,
                SpatialPipelineState.ResolveVoiceStage("Groq key missing", false, false));
            Assert.AreEqual(VoicePipelineStage.Error,
                SpatialPipelineState.ResolveVoiceStage("Cannot process command: Groq API key is missing", false, false));
            Assert.AreEqual(VoicePipelineStage.Error,
                SpatialPipelineState.ResolveVoiceStage("Groq request failed; check the network and API configuration", false, false));
            Assert.AreEqual(VoicePipelineStage.Error,
                SpatialPipelineState.ResolveVoiceStage("Command not understood: dance", false, false));
            Assert.AreEqual(VoicePipelineStage.Error,
                SpatialPipelineState.ResolveVoiceStage("Microphone muted", false, false));
            Assert.AreEqual(VoicePipelineStage.Completed,
                SpatialPipelineState.ResolveVoiceStage("Window resize applied for factor 1.50", false, false));
        }

        [Test]
        public void VoicePipelineResolvesImmediateArabicStates()
        {
            Assert.AreEqual(VoicePipelineStage.Listening,
                SpatialPipelineState.ResolveVoiceStage("أسمعك", false, false));
            Assert.AreEqual(VoicePipelineStage.Processing,
                SpatialPipelineState.ResolveVoiceStage("أفكر", false, false));
            Assert.AreEqual(VoicePipelineStage.Completed,
                SpatialPipelineState.ResolveVoiceStage("تم", false, false));
        }

        [Test]
        public void LocalSimpleCommandsParseArabicAndEnglishWithoutModel()
        {
            Assert.IsTrue(LocalVoiceCommands.TryParse("افتح المتصفح", out var openBrowser));
            Assert.AreEqual(LocalVoiceAction.Open, openBrowser.Action);
            Assert.AreEqual(LocalVoiceTarget.Browser, openBrowser.Target);

            Assert.IsTrue(LocalVoiceCommands.TryParse("أغلق النافذة", out var closeWindow));
            Assert.AreEqual(LocalVoiceAction.Close, closeWindow.Action);
            Assert.AreEqual(LocalVoiceTarget.Default, closeWindow.Target);

            Assert.IsTrue(LocalVoiceCommands.TryParse("كبّر", out var enlarge));
            Assert.AreEqual(LocalVoiceAction.Enlarge, enlarge.Action);

            Assert.IsTrue(LocalVoiceCommands.TryParse("صغّر النافذة", out var shrink));
            Assert.AreEqual(LocalVoiceAction.Shrink, shrink.Action);

            Assert.IsTrue(LocalVoiceCommands.TryParse("open keyboard", out var openKeyboard));
            Assert.AreEqual(LocalVoiceAction.Open, openKeyboard.Action);
            Assert.AreEqual(LocalVoiceTarget.Keyboard, openKeyboard.Target);

            Assert.IsTrue(LocalVoiceCommands.TryParse("close all", out var closeAll));
            Assert.AreEqual(LocalVoiceAction.Close, closeAll.Action);
            Assert.AreEqual(LocalVoiceTarget.All, closeAll.Target);

            Assert.IsFalse(LocalVoiceCommands.TryParse("what is the weather", out _));
        }

        [Test]
        public void StageTimingLogContainsAllStagesAndDefaultsToFastSilence()
        {
            var log = AICommandController.FormatTimingLog(120f, 450f, 780f, 2f);
            StringAssert.Contains("recording=120ms", log);
            StringAssert.Contains("whisper=450ms", log);
            StringAssert.Contains("model=780ms", log);
            StringAssert.Contains("execution=2ms", log);
            Assert.AreEqual(0.7f, AICommandController.DefaultWakeCommandSilenceSeconds, 0.001f);
        }

        [Test]
        public void ThemeHasSingleSharedColorSpacingAndIconTokens()
        {
            Assert.AreEqual(M3Theme.k_GlassBorderAlpha, M3Theme.GlassBorder.a, 0.0001f);
            Assert.AreEqual(0.42f, M3Theme.k_GlassBorderAlpha, 0.0001f);
            Assert.AreEqual(0.7f, AICommandController.DefaultWakeCommandSilenceSeconds, 0.001f);
            Assert.Greater(M3Theme.k_IconLarge, M3Theme.k_IconMedium);
            Assert.Greater(M3Theme.k_IconMedium, M3Theme.k_IconSmall);
            Assert.AreEqual(M3Theme.k_IconLarge, M3Theme.k_IconToolbar, 0.0001f);
            Assert.AreEqual(M3Theme.k_Gap, 2f * M3Theme.k_GapSmall, 0.0001f);
            Assert.AreEqual(M3Theme.k_Padding, 2f * M3Theme.k_Gap, 0.0001f);
            Assert.AreEqual(1f, M3Theme.Connected.a, 0.0001f);
            Assert.AreEqual(M3Theme.SurfaceCardSelected.a, M3Theme.SurfaceCard.a, 0.0001f);
            Assert.AreEqual(M3Theme.GlassBorder.a, M3Theme.k_GlassBorderAlpha, 0.0001f);
            Assert.AreEqual(M3Theme.KeyboardSurface.a, 1f, 0.0001f);
            Assert.AreEqual(M3Theme.k_IndicatorDot, 6f, 0.0001f);
        }

        [Test]
        public void HudBackgroundStylesStayDarkReadableAndSaved()
        {
            Assert.AreEqual(6, HudBackgrounds.Count);
            Assert.AreEqual(HudBackgroundStyle.Glass, HudBackgrounds.Default);
            Assert.IsFalse(HudBackgrounds.IsGenerated(HudBackgroundStyle.Glass));
            Assert.IsFalse(HudBackgrounds.IsGenerated(HudBackgroundStyle.Dark));
            Assert.IsTrue(HudBackgrounds.IsGenerated(HudBackgroundStyle.Gradient));
            Assert.IsTrue(HudBackgrounds.IsGenerated(HudBackgroundStyle.Aurora));
            Assert.IsTrue(HudBackgrounds.IsGenerated(HudBackgroundStyle.Waves));
            Assert.IsTrue(HudBackgrounds.IsGenerated(HudBackgroundStyle.Nebula));

            var gradientA = HudBackgrounds.EvaluateRgb(HudBackgroundStyle.Gradient, 0f, 0f);
            var gradientB = HudBackgrounds.EvaluateRgb(HudBackgroundStyle.Gradient, 1f, 1f);
            Assert.AreNotEqual(gradientA, gradientB, "gradient changes across the screen");

            var styles = new[]
            {
                HudBackgroundStyle.Gradient, HudBackgroundStyle.Aurora,
                HudBackgroundStyle.Waves, HudBackgroundStyle.Nebula,
            };
            foreach (var style in styles)
            {
                var sum = 0.0;
                var count = 0;
                for (var y = 0; y < 8; y++)
                {
                    for (var x = 0; x < 12; x++)
                    {
                        var color = HudBackgrounds.EvaluateRgb(style, (x + 0.5f) / 12f, (y + 0.5f) / 8f);
                        Assert.That(color.r, Is.InRange(0f, 1f));
                        Assert.That(color.g, Is.InRange(0f, 1f));
                        Assert.That(color.b, Is.InRange(0f, 1f));
                        Assert.AreNotEqual(Color.black, color, style + " should not be empty");
                        sum += HudBackgrounds.Luminance(color);
                        count++;
                    }
                }
                Assert.Less(sum / count, 0.12, style + " is too bright for the light HUD text");
            }

            var previous = PlayerPrefs.GetInt(HudBackgrounds.PrefsKey, -1);
            try
            {
                HudBackgrounds.Set(HudBackgroundStyle.Aurora);
                Assert.AreEqual(HudBackgroundStyle.Aurora, HudBackgrounds.Current);
                Assert.AreEqual((int)HudBackgroundStyle.Aurora, PlayerPrefs.GetInt(HudBackgrounds.PrefsKey, -1));
            }
            finally
            {
                if (previous < 0)
                    PlayerPrefs.DeleteKey(HudBackgrounds.PrefsKey);
                else
                    PlayerPrefs.SetInt(HudBackgrounds.PrefsKey, previous);
            }
        }

        [Test]
        public void BrowserUrlNormalizationHandlesUrlsHostsQueriesAndEmptyInput()
        {
            var empty = SpatialPipelineState.NormalizeUrl("   ");
            Assert.AreEqual(SpatialPipelineState.DefaultHomeUrl, empty.url);
            Assert.IsFalse(empty.isSearch);

            var specterHome = SpatialPipelineState.NormalizeUrl("specter://home");
            Assert.AreEqual(SpatialPipelineState.DefaultHomeUrl, specterHome.url);
            Assert.IsFalse(specterHome.isSearch);

            var full = SpatialPipelineState.NormalizeUrl("https://example.com/test");
            Assert.AreEqual("https://example.com/test", full.url);
            Assert.IsFalse(full.isSearch);
            Assert.IsTrue(SpatialPipelineState.IsHttpUrl(full.url));

            var host = SpatialPipelineState.NormalizeUrl("openai.com");
            Assert.AreEqual("https://openai.com", host.url);
            Assert.IsFalse(host.isSearch);

            var local = SpatialPipelineState.NormalizeUrl("localhost:8080/status");
            Assert.AreEqual("http://localhost:8080/status", local.url);
            Assert.IsFalse(local.isSearch);

            var unsupported = SpatialPipelineState.NormalizeUrl("ftp://example.com/file");
            Assert.AreEqual("ftp://example.com/file", unsupported.url);
            Assert.IsFalse(SpatialPipelineState.IsHttpUrl(unsupported.url));

            var dotted = SpatialPipelineState.NormalizeUrl("a..b");
            Assert.IsTrue(dotted.isSearch);

            var query = SpatialPipelineState.NormalizeUrl("orion ar glasses");
            Assert.IsTrue(query.isSearch);
            Assert.AreEqual("orion ar glasses", query.query);
            Assert.IsTrue(query.url.StartsWith("https://www.google.com/search?q="));
            Assert.IsTrue(SpatialPipelineState.TryExtractSearchQuery(query.url, out var extracted));
            Assert.AreEqual("orion ar glasses", extracted);
        }

        [Test]
        public void BrowserNavigationHistorySupportsBackForwardBranchingAndBound()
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

            var bounded = new SpatialBrowserWindow.NavigationHistory(SpatialPipelineState.DefaultHomeUrl, maxEntries: 4);
            for (var i = 1; i <= 6; i++)
                bounded.Push($"https://site-{i}.example");
            Assert.AreEqual(4, bounded.Count);
            Assert.AreEqual("https://site-6.example", bounded.Current);
            Assert.IsTrue(bounded.TryGoBack(out prev));
            Assert.AreEqual("https://site-5.example", prev);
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
                hud.SetStatusText("Failed", isProcessing: false, isResponse: false, isError: true);
                Assert.IsTrue(hud.IsError);
                hud.SetMicMuted(true);
                Assert.IsTrue(hud.IsMicMuted);

                var dock = go.AddComponent<SpecterDockBar>();
                dock.SetDockVisible(false);
                Assert.IsFalse(dock.IsDockVisible);
                Assert.IsFalse(dock.IsQuickMenuOpen);
                dock.SetDockVisible(true);
                dock.SetQuickMenuOpen(true);
                Assert.IsTrue(dock.IsQuickMenuOpen);
                dock.SetMicMuted(true);
                Assert.IsTrue(dock.IsMicMuted);
                dock.ToggleMicOrVoice();
                Assert.IsFalse(dock.IsMicMuted);
                dock.ToggleMicMute();
                Assert.IsTrue(dock.IsMicMuted);

                var browser = go.AddComponent<SpatialBrowserWindow>();
                browser.SetInputFocus(true);
                Assert.IsTrue(browser.IsInputFocused);
                browser.SetVisible(false);
                Assert.IsFalse(browser.IsInputFocused);
                browser.SetNightMode(false);
                Assert.IsFalse(browser.IsNightMode);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
