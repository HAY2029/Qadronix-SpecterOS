using CardboardXR.Hands;
using NUnit.Framework;

namespace CardboardXR.Stereo.Tests
{
    public class SpecterKeyAndKeyboardTests
    {
        [Test]
        public void KeyCharsAreLowercaseByDefaultAndUppercaseWithShift()
        {
            Assert.AreEqual('q', AirKeyboard.ResolveKeyChar('Q', shift: false, capsLock: false));
            Assert.AreEqual('q', AirKeyboard.ResolveKeyChar('q', shift: false, capsLock: false));
            Assert.AreEqual('Q', AirKeyboard.ResolveKeyChar('Q', shift: true, capsLock: false));
            Assert.AreEqual('Q', AirKeyboard.ResolveKeyChar('q', shift: true, capsLock: false));
            Assert.AreEqual('Q', AirKeyboard.ResolveKeyChar('Q', shift: false, capsLock: true));
            Assert.AreEqual('q', AirKeyboard.ResolveKeyChar('Q', shift: true, capsLock: true));
            Assert.AreEqual('a', AirKeyboard.ResolveKeyChar('A', shift: false, capsLock: false));
            Assert.AreEqual('Z', AirKeyboard.ResolveKeyChar('Z', shift: false, capsLock: true));
        }

        [Test]
        public void DigitsAndSymbolsUseShiftedCharactersOnlyWithShift()
        {
            Assert.AreEqual('1', AirKeyboard.ResolveKeyChar('1', shift: false, capsLock: false));
            Assert.AreEqual('!', AirKeyboard.ResolveKeyChar('1', shift: true, capsLock: false));
            Assert.AreEqual('@', AirKeyboard.ResolveKeyChar('2', shift: true, capsLock: true));
            Assert.AreEqual('2', AirKeyboard.ResolveKeyChar('2', shift: false, capsLock: true));
            Assert.AreEqual('0', AirKeyboard.ResolveKeyChar('0', shift: false, capsLock: false));
            Assert.AreEqual(')', AirKeyboard.ResolveKeyChar('0', shift: true, capsLock: false));
            Assert.AreEqual('9', AirKeyboard.ResolveKeyChar('9', shift: false, capsLock: false));
            Assert.AreEqual('(', AirKeyboard.ResolveKeyChar('9', shift: true, capsLock: false));
            Assert.AreEqual('-', AirKeyboard.ResolveKeyChar('-', shift: false, capsLock: false));
            Assert.AreEqual('_', AirKeyboard.ResolveKeyChar('-', shift: true, capsLock: false));
        }

        [Test]
        public void KeyResolutionLeavesSpecialKeysAlone()
        {
            Assert.AreEqual(' ', AirKeyboard.ResolveKeyChar(' ', shift: true, capsLock: true));
        }

        [Test]
        public void StoredKeyResolutionUsesOnlyEnvironmentAndSavedKey()
        {
            Assert.AreEqual("env_key", GroqKeyStore.ResolveKey("env_key", "saved_key", "serialized_key"));
            Assert.AreEqual("saved_key", GroqKeyStore.ResolveKey("  ", "saved_key", "serialized_key"));
            Assert.AreEqual(string.Empty, GroqKeyStore.ResolveKey(null, "", "serialized_key"),
                "a serialized key must never be used as a key source");
            Assert.AreEqual(string.Empty, GroqKeyStore.ResolveKey(null, "  ", null));
        }

        [Test]
        public void StoredKeyResolutionTrimsValues()
        {
            Assert.AreEqual("trimmed_key", GroqKeyStore.ResolveKey("  trimmed_key  ", null, null));
            Assert.AreEqual("saved_key", GroqKeyStore.ResolveKey("", " saved_key ", ""));
            Assert.AreEqual(string.Empty, GroqKeyStore.ResolveKey(" ", " ", " serialized_key "));
        }
    }
}
