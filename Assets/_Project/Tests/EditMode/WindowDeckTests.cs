using CardboardXR.Hands;
using NUnit.Framework;

namespace CardboardXR.Stereo.Tests
{
    // One main window at a time, keyboard and touchpad take turns, Close All hides everything.
    public class WindowDeckTests
    {
        sealed class FakeWindow
        {
            public string Id;
            public bool Open;
        }

        [SetUp]
        public void SetUp() => WindowDeck.Clear();

        [TearDown]
        public void TearDown() => WindowDeck.Clear();

        static FakeWindow Add(string id, string group, bool open)
        {
            var window = new FakeWindow { Id = id, Open = open };
            WindowDeck.Register(id, id, "home", group, () => window.Open,
                () => { window.Open = true; WindowDeck.NotifyVisibility(id, true); },
                () => { window.Open = false; WindowDeck.NotifyVisibility(id, false); });
            return window;
        }

        [Test]
        public void OpeningTheOtherMainWindowMinimizesTheFirst()
        {
            var hud = Add(WindowRegistry.HudId, WindowDeck.MainGroup, true);
            var browser = Add(WindowRegistry.BrowserId, WindowDeck.MainGroup, false);

            WindowDeck.Open(WindowRegistry.BrowserId);

            Assert.IsFalse(hud.Open);
            Assert.IsTrue(browser.Open);
            Assert.AreEqual(1, CountOpen(WindowDeck.MainGroup));
        }

        [Test]
        public void KeyboardAndTouchpadTakeTurns()
        {
            var keyboard = Add(WindowRegistry.KeyboardId, WindowDeck.InputGroup, true);
            var touchpad = Add(WindowRegistry.TouchpadId, WindowDeck.InputGroup, false);

            WindowDeck.Open(WindowRegistry.TouchpadId);
            Assert.IsFalse(keyboard.Open);
            Assert.IsTrue(touchpad.Open);

            WindowDeck.Open(WindowRegistry.KeyboardId);
            Assert.IsTrue(keyboard.Open);
            Assert.IsFalse(touchpad.Open);
        }

        [Test]
        public void AWindowOutsideTheGroupsStaysOpen()
        {
            var hud = Add(WindowRegistry.HudId, WindowDeck.MainGroup, true);
            var keyPanel = Add(WindowRegistry.KeyPanelId, string.Empty, false);

            WindowDeck.Open(WindowRegistry.KeyPanelId);

            Assert.IsTrue(hud.Open);
            Assert.IsTrue(keyPanel.Open);
        }

        [Test]
        public void CloseAllHidesEveryWindowSoEachReturnsToTheDock()
        {
            var hud = Add(WindowRegistry.HudId, WindowDeck.MainGroup, true);
            var keyboard = Add(WindowRegistry.KeyboardId, WindowDeck.InputGroup, true);

            WindowDeck.CloseAll();

            Assert.IsFalse(hud.Open);
            Assert.IsFalse(keyboard.Open);
            Assert.IsFalse(WindowDeck.IsOpen(WindowRegistry.HudId));
            Assert.IsTrue(WindowDeck.TryGet(WindowRegistry.HudId, out var entry));
            Assert.AreEqual("home", entry.Icon);
        }

        [Test]
        public void UnregisterRemovesWindowFromTheTray()
        {
            Add(WindowRegistry.HudId, WindowDeck.MainGroup, true);
            WindowDeck.Unregister(WindowRegistry.HudId);
            Assert.IsFalse(WindowDeck.TryGet(WindowRegistry.HudId, out _));
            Assert.AreEqual(0, WindowDeck.Entries.Count);
        }

        static int CountOpen(string group)
        {
            var count = 0;
            for (var i = 0; i < WindowDeck.Entries.Count; i++)
            {
                var entry = WindowDeck.Entries[i];
                if (entry.Group == group && entry.IsOpen != null && entry.IsOpen())
                    count++;
            }
            return count;
        }
    }
}
