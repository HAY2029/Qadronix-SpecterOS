using CardboardXR.Hands;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Stereo.Tests
{
    // The welcome greeting follows a successful connection test and stays on until the key changes.
    public class GroqWelcomeTests
    {
        string m_PreviousKey;
        int m_PreviousVerified;

        [SetUp]
        public void SetUp()
        {
            m_PreviousKey = PlayerPrefs.GetString(GroqKeyStore.PrefsKey, string.Empty);
            m_PreviousVerified = PlayerPrefs.GetInt(GroqKeyStore.VerifiedPrefsKey, 0);
            GroqKeyStore.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            PlayerPrefs.DeleteKey(GroqKeyStore.PrefsKey);
            PlayerPrefs.DeleteKey(GroqKeyStore.VerifiedPrefsKey);
            if (!string.IsNullOrEmpty(m_PreviousKey))
                PlayerPrefs.SetString(GroqKeyStore.PrefsKey, m_PreviousKey);
            if (m_PreviousVerified != 0)
                PlayerPrefs.SetInt(GroqKeyStore.VerifiedPrefsKey, m_PreviousVerified);
            PlayerPrefs.Save();
        }

        [Test]
        public void VerifiedStartsFalseAndSticksAfterSuccess()
        {
            Assert.IsFalse(GroqKeyStore.IsVerified);
            GroqKeyStore.Save("test_key_value");
            Assert.IsFalse(GroqKeyStore.IsVerified, "a freshly saved key has not been tested yet");
            GroqKeyStore.MarkVerified();
            Assert.IsTrue(GroqKeyStore.IsVerified);
            GroqKeyStore.MarkVerified();
            Assert.IsTrue(GroqKeyStore.IsVerified);
        }

        [Test]
        public void ChangingOrClearingTheKeyClearsVerification()
        {
            GroqKeyStore.Save("first_key");
            GroqKeyStore.MarkVerified();
            GroqKeyStore.Save("second_key");
            Assert.IsFalse(GroqKeyStore.IsVerified, "a different key must pass Test Connection again");
            GroqKeyStore.MarkVerified();
            GroqKeyStore.Clear();
            Assert.IsFalse(GroqKeyStore.IsVerified);
        }

        [Test]
        public void GreetingTextIsTheRequestedArabicPhrase()
        {
            Assert.AreEqual("مرحبًا بك في", WelcomeGreeting.GreetingArabic);
            Assert.AreEqual("Qadronix", WelcomeGreeting.GreetingBrand);
            StringAssert.Contains("مرحبًا بك في Qadronix", WelcomeGreeting.SpokenPhrase);
        }
    }
}
