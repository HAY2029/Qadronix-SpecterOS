using CardboardXR.Hands;
using CardboardXR.UI;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Stereo.Tests
{
    // The starting layout keeps the HUD in front of the eye, the keyboard or touchpad below it and
    // the dock pill at the bottom, with clear gaps between them.
    public class LayoutDefaultsTests
    {
        static Rect AngularRect(float offsetX, float offsetY, float distance, float widthDp, float heightDp)
        {
            var pitch = Mathf.Atan2(offsetY, distance) * Mathf.Rad2Deg;
            var yaw = Mathf.Atan2(offsetX, distance) * Mathf.Rad2Deg;
            var halfWidth = Mathf.Atan2(M3Theme.DpToMeters(widthDp, distance) * 0.5f, distance) * Mathf.Rad2Deg;
            var halfHeight = Mathf.Atan2(M3Theme.DpToMeters(heightDp, distance) * 0.5f, distance) * Mathf.Rad2Deg;
            return Rect.MinMaxRect(yaw - halfWidth, pitch - halfHeight, yaw + halfWidth, pitch + halfHeight);
        }

        static Rect Hud(float scale) => AngularRect(0f, WindowLayout.HudOffsetY, WindowLayout.HudDistance,
            SpecterWindowHud.HudWidthDp * scale, SpecterWindowHud.HudHeightDp * scale);
        static Rect Hud() => Hud(SpecterWindowHud.HudSizeScales[0]);
        static Rect Keyboard() => AngularRect(0f, WindowLayout.KeyboardOffsetY, WindowLayout.KeyboardDistance, 760f, 452f);
        static Rect Touchpad() => AngularRect(0f, WindowLayout.TouchpadOffsetY, WindowLayout.TouchpadDistance, 340f, 240f);

        // The dock's visible pill sits 78 dp below its canvas centre and is 92 dp tall.
        static Rect DockPill() => AngularRect(0f,
            WindowLayout.DockOffsetY - M3Theme.DpToMeters(78f, WindowLayout.DockDistance),
            WindowLayout.DockDistance, 568f, 92f);

        static bool Overlap(Rect a, Rect b) =>
            a.xMin < b.xMax && a.xMax > b.xMin && a.yMin < b.yMax && a.yMax > b.yMin;

        [Test]
        public void MainWindowStaysNearEyeLevel()
        {
            var hud = Hud();
            var pitch = (hud.yMin + hud.yMax) * 0.5f;
            Assert.LessOrEqual(Mathf.Abs(pitch), 15f, "HUD is in front of the eye, not far above it");
        }

        [Test]
        public void DefaultHudCoversAboutSixtyDegreesAtOnePointFiveMeters()
        {
            Assert.That(WindowLayout.HudDistance, Is.InRange(1.45f, 1.55f));
            var normalWidth = SpecterWindowHud.HudAngularWidthDegrees(SpecterWindowHud.HudSizeScales[0]);
            Assert.That(normalWidth, Is.InRange(58f, 62f));
            Assert.Greater(SpecterWindowHud.HudAngularWidthDegrees(SpecterWindowHud.HudSizeScales[1]), normalWidth);
            Assert.Greater(SpecterWindowHud.HudAngularWidthDegrees(SpecterWindowHud.HudSizeScales[2]),
                SpecterWindowHud.HudAngularWidthDegrees(SpecterWindowHud.HudSizeScales[1]));
            Assert.AreEqual(3, SpecterWindowHud.HudSizeScales.Length);
        }

        [Test]
        public void EveryHudSizeStaysClearOfKeyboardTouchpadAndDock()
        {
            foreach (var scale in SpecterWindowHud.HudSizeScales)
            {
                var hud = Hud(scale);
                var keyboard = Keyboard();
                var touchpad = Touchpad();
                var dock = DockPill();
                Assert.IsFalse(Overlap(hud, keyboard), $"HUD scale {scale} overlaps keyboard");
                Assert.IsFalse(Overlap(hud, touchpad), $"HUD scale {scale} overlaps touchpad");
                Assert.IsFalse(Overlap(hud, dock), $"HUD scale {scale} overlaps dock");
                Assert.Less(keyboard.yMax, hud.yMin, $"HUD scale {scale} covers keyboard");
                Assert.Less(dock.yMax, hud.yMin, $"HUD scale {scale} covers dock");
            }
        }

        [Test]
        public void OldSavedHudSizeIsMigratedOnce()
        {
            Assert.IsTrue(SpecterWindowHud.NeedsHudLayoutMigration(0));
            Assert.IsTrue(SpecterWindowHud.NeedsHudLayoutMigration(SpecterWindowHud.HudLayoutVersion - 1));
            Assert.IsFalse(SpecterWindowHud.NeedsHudLayoutMigration(SpecterWindowHud.HudLayoutVersion));
        }

        [Test]
        public void DefaultPanelsDoNotOverlap()
        {
            var hud = Hud();
            var keyboard = Keyboard();
            var touchpad = Touchpad();
            var dock = DockPill();
            Assert.IsFalse(Overlap(hud, keyboard), "HUD and keyboard overlap");
            Assert.IsFalse(Overlap(hud, touchpad), "HUD and touchpad overlap");
            Assert.IsFalse(Overlap(hud, dock), "HUD and dock overlap");
            Assert.IsFalse(Overlap(keyboard, dock), "keyboard and dock overlap");
            Assert.IsFalse(Overlap(touchpad, dock), "touchpad and dock overlap");
            Assert.Less(keyboard.yMax, hud.yMin, "keyboard is below the HUD");
            Assert.Less(touchpad.yMax, hud.yMin, "touchpad is below the HUD");
            Assert.Less(dock.yMax, keyboard.yMin, "dock is below the keyboard");
        }
    }
}
