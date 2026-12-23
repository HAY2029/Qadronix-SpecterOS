using CardboardXR.Hands;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace CardboardXR.Stereo.Tests
{
    public class WakeWordTests
    {
        static void SetEnabledWithExpectedLog(bool enabled)
        {
            if (WakeWordSettings.Enabled == enabled)
                return;
            LogAssert.Expect(LogType.Log, "[Wake] Wake word " + (enabled ? "on" : "off"));
            WakeWordSettings.SetEnabled(enabled);
        }

        static void ExpectWakeWordToggle(bool enabled) =>
            LogAssert.Expect(LogType.Log, "[Wake] Wake word " + (enabled ? "on" : "off"));

        [Test]
        public void MatchesTheEnglishSpellingsAsWholeWords()
        {
            Assert.IsTrue(WakeWordMatcher.ContainsWakeWord("Qadronix"));
            Assert.IsTrue(WakeWordMatcher.ContainsWakeWord("hey qadronix open the browser"));
            Assert.IsTrue(WakeWordMatcher.ContainsWakeWord("Kadronix, resize the window"));
            Assert.IsTrue(WakeWordMatcher.ContainsWakeWord("CADRONIX!"));
            Assert.IsFalse(WakeWordMatcher.ContainsWakeWord("hello world"));
            Assert.IsFalse(WakeWordMatcher.ContainsWakeWord("qadronixxxxx"));
            Assert.IsFalse(WakeWordMatcher.ContainsWakeWord(""));
            Assert.IsFalse(WakeWordMatcher.ContainsWakeWord(null));
        }

        [Test]
        public void MatchesTheArabicSpellingsWithOrWithoutDiacritics()
        {
            Assert.IsTrue(WakeWordMatcher.ContainsWakeWord("قادرونكس"));
            Assert.IsTrue(WakeWordMatcher.ContainsWakeWord("كادرونكس"));
            Assert.IsTrue(WakeWordMatcher.ContainsWakeWord("يا قَادَرُونِكْس افتح المتصفح"));
            Assert.IsTrue(WakeWordMatcher.ContainsWakeWord("اكتب كادرونكس"));
            Assert.IsFalse(WakeWordMatcher.ContainsWakeWord("افتح المتصفح"));
        }

        [Test]
        public void AliasesListIsEditable()
        {
            var custom = new[] { "hey specter" };
            Assert.IsTrue(WakeWordMatcher.ContainsWakeWord("Hey Specter, zoom in", custom));
            Assert.IsFalse(WakeWordMatcher.ContainsWakeWord("hey qadronix", custom));
            Assert.AreEqual(5, WakeWordSettings.DefaultAliases.Length);
            Assert.IsTrue(WakeWordSettings.DefaultAliases.Length > 0);
        }

        [Test]
        public void CancelWordsMatchEnglishAndArabic()
        {
            Assert.IsTrue(WakeWordMatcher.IsCancel("cancel"));
            Assert.IsTrue(WakeWordMatcher.IsCancel("Cancel!"));
            Assert.IsTrue(WakeWordMatcher.IsCancel("إلغاء"));
            Assert.IsTrue(WakeWordMatcher.IsCancel("الغاء"));
            Assert.IsTrue(WakeWordMatcher.IsCancel("ألغي"));
            Assert.IsFalse(WakeWordMatcher.IsCancel("cancel the snap"));
            Assert.IsFalse(WakeWordMatcher.IsCancel("open the browser"));
            Assert.IsFalse(WakeWordMatcher.IsCancel(""));
        }

        [Test]
        public void NormalizeRemovesPunctuationDiacriticsAndCase()
        {
            Assert.AreEqual("qadronix open", WakeWordMatcher.Normalize("  Qadronix,   OPEN! "));
            Assert.AreEqual("قادرونكس افتح", WakeWordMatcher.Normalize("قَادَرُونِكْس افتح"));
            Assert.AreEqual("", WakeWordMatcher.Normalize(null));
        }

        [Test]
        public void VadMeasuresLoudnessOfSamples()
        {
            var silence = new float[1600];
            Assert.AreEqual(0f, WakeWordVad.Rms(silence, 0, silence.Length), 1e-6f);
            Assert.IsFalse(WakeWordVad.IsSpeech(silence, 0, silence.Length));

            var loud = new float[1600];
            for (var i = 0; i < loud.Length; i++)
                loud[i] = 0.5f * Mathf.Sin(2f * Mathf.PI * 440f * i / WakeWordVad.SampleRate);
            var rms = WakeWordVad.Rms(loud, 0, loud.Length);
            Assert.Greater(rms, WakeWordVad.SpeechRms);
            Assert.IsTrue(WakeWordVad.IsSpeech(loud, 0, loud.Length));

            Assert.AreEqual(0f, WakeWordVad.Rms(null, 0, 10), 1e-6f);
            Assert.AreEqual(0f, WakeWordVad.Rms(loud, 10, 0), 1e-6f);
        }

        [Test]
        public void ThrottleEnforcesCooldownAndRequestsPerMinute()
        {
            var throttle = new WakeWordThrottle(maxPerMinute: 2, cooldownSeconds: 1f);
            Assert.IsTrue(throttle.TryConsume(0f));
            Assert.IsFalse(throttle.TryConsume(0.5f), "inside the cooldown");
            Assert.IsTrue(throttle.TryConsume(1.1f));
            Assert.IsFalse(throttle.CanRequest(2.5f), "two requests already in this minute");
            Assert.IsTrue(throttle.TryConsume(61.2f), "the first request left the rolling minute");
        }

        [Test]
        public void WakeWordSettingIsSavedAndOffByDefaultInCode()
        {
            var previous = WakeWordSettings.Enabled;
            try
            {
                SetEnabledWithExpectedLog(false);
                Assert.IsFalse(WakeWordSettings.Enabled);
                Assert.AreEqual(0, PlayerPrefs.GetInt(WakeWordSettings.PrefsKey, 0));

                SetEnabledWithExpectedLog(true);
                Assert.IsTrue(WakeWordSettings.Enabled);
                Assert.AreEqual(1, PlayerPrefs.GetInt(WakeWordSettings.PrefsKey, 0));

                SetEnabledWithExpectedLog(false);
                Assert.IsFalse(WakeWordSettings.Enabled);
            }
            finally
            {
                SetEnabledWithExpectedLog(previous);
            }
        }

        [Test]
        public void SettingsExtrasTogglesTheWakeWordSetting()
        {
            var previous = WakeWordSettings.Enabled;
            var go = new GameObject("Settings Extras Test");
            try
            {
                WakeWordSettings.SetEnabled(false);
                var extras = go.AddComponent<SettingsExtras>();
                ExpectWakeWordToggle(true);
                extras.ToggleWakeWord();
                Assert.IsTrue(WakeWordSettings.Enabled);
                ExpectWakeWordToggle(false);
                extras.ToggleWakeWord();
                Assert.IsFalse(WakeWordSettings.Enabled);
            }
            finally
            {
                WakeWordSettings.SetEnabled(previous);
                Object.DestroyImmediate(go);
            }
        }
    }
}
