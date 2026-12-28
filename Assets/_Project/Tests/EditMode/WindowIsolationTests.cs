using System.Collections.Generic;
using CardboardXR.Hands;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Stereo.Tests
{
    public class WindowIsolationTests
    {
        const string k_TestPoseId = "test-pose";

        [SetUp]
        public void SetUp()
        {
            WindowRegistry.Clear();
            SpatialWindow.ClearSavedPose(k_TestPoseId);
        }

        [TearDown]
        public void TearDown()
        {
            WindowRegistry.Clear();
            SpatialWindow.ClearSavedPose(k_TestPoseId);
        }

        [Test]
        public void HeadYawRotationKeepsOnlyTheHeading()
        {
            var tilted = Quaternion.Euler(25f, 60f, 15f);
            var yaw = WindowLayout.HeadYawRotation(tilted);
            Assert.AreEqual(0f, yaw.eulerAngles.x, 0.01f);
            Assert.AreEqual(0f, yaw.eulerAngles.z, 0.01f);
            Assert.AreEqual(60f, yaw.eulerAngles.y, 0.01f);
        }

        [Test]
        public void WorldPoseRoundTripsThroughHeadRelativePose()
        {
            var headPosition = new Vector3(1f, 2f, 3f);
            var headRotation = Quaternion.Euler(10f, 90f, 0f);
            var offset = new Vector3(0.4f, 0.15f, 1.2f);
            var localRotation = Quaternion.Euler(0f, 20f, 0f);

            var worldPosition = WindowLayout.WorldPosition(headPosition, headRotation, offset);
            var worldRotation = WindowLayout.WorldRotation(headRotation, localRotation);
            var pose = WindowLayout.ToPose(headPosition, headRotation, worldPosition, worldRotation, 1.5f);

            Assert.AreEqual(offset.x, pose.Offset.x, 0.001f);
            Assert.AreEqual(offset.y, pose.Offset.y, 0.001f);
            Assert.AreEqual(offset.z, pose.Offset.z, 0.001f);
            Assert.Less(Quaternion.Angle(localRotation, pose.LocalRotation), 0.01f);
            Assert.AreEqual(1.5f, pose.Scale, 0.0001f);
        }

        [Test]
        public void ScaleIsClampedToTheSupportedRange()
        {
            Assert.AreEqual(WindowLayout.MinScale, WindowLayout.ClampScale(0.01f));
            Assert.AreEqual(WindowLayout.MaxScale, WindowLayout.ClampScale(99f));
            Assert.AreEqual(1.3f, WindowLayout.ClampScale(1.3f));
        }

        [Test]
        public void AngularRectMeasuresYawPitchAndSize()
        {
            var rect = WindowLayout.AngularRect(Vector3.zero, Quaternion.identity, new Vector3(0f, 0f, 1f), 1f, 0.5f);
            var expectedHalfWidth = Mathf.Atan2(0.5f, 1f) * Mathf.Rad2Deg;
            var expectedHalfHeight = Mathf.Atan2(0.25f, 1f) * Mathf.Rad2Deg;
            Assert.AreEqual(0f, rect.center.x, 0.001f);
            Assert.AreEqual(0f, rect.center.y, 0.001f);
            Assert.AreEqual(expectedHalfWidth, rect.width * 0.5f, 0.01f);
            Assert.AreEqual(expectedHalfHeight, rect.height * 0.5f, 0.01f);

            var right = WindowLayout.AngularRect(Vector3.zero, Quaternion.identity, new Vector3(1f, 0f, 1f), 0.2f, 0.2f);
            Assert.AreEqual(45f, right.center.x, 0.01f);
        }

        [Test]
        public void FindClearYawMovesANewWindowBesideAnExistingOne()
        {
            var occupied = new List<Rect>
            {
                Rect.MinMaxRect(-30f, -15f, 30f, 15f),
            };
            var yaw = WindowLayout.FindClearYaw(0f, 0f, 25f, 10f, occupied);
            var candidate = Rect.MinMaxRect(yaw - 25f, -10f, yaw + 25f, 10f);
            Assert.IsFalse(WindowLayout.Overlaps(candidate, occupied[0]), $"yaw {yaw} still overlaps");
            Assert.GreaterOrEqual(Mathf.Abs(yaw), 30f + 25f + WindowLayout.GapDegrees - 0.01f);
        }

        [Test]
        public void FindClearYawKeepsThePreferredYawWhenTheWayIsClear()
        {
            var occupied = new List<Rect>
            {
                Rect.MinMaxRect(-80f, -20f, -50f, 20f),
            };
            Assert.AreEqual(0f, WindowLayout.FindClearYaw(0f, 0f, 20f, 10f, occupied), 0.001f);
            Assert.AreEqual(0f, WindowLayout.FindClearYaw(0f, 0f, 20f, 10f, new List<Rect>()), 0.001f);
            Assert.AreEqual(0f, WindowLayout.FindClearYaw(0f, 0f, 20f, 10f, null), 0.001f);
        }

        [Test]
        public void FindClearYawTakesTheNearestSideWhenBothAreClear()
        {
            var occupied = new List<Rect>
            {
                Rect.MinMaxRect(-30f, -15f, 30f, 15f),
            };
            var right = WindowLayout.FindClearYaw(0f, 0f, 20f, 10f, occupied);
            Assert.AreEqual(52f, right, 0.01f, "right side is tried first: 30 + 20 + gap 2");

            var leftOnly = new List<Rect>
            {
                Rect.MinMaxRect(10f, -15f, 90f, 15f),
            };
            var left = WindowLayout.FindClearYaw(0f, 0f, 20f, 10f, leftOnly);
            Assert.Less(left, 0f);
        }

        [Test]
        public void IdleWindowMotionIsSmoothDeterministicAndBounded()
        {
            const float time = 12.5f;
            const float phase = 1.7f;
            var first = SpatialWindow.CalculateIdleOffset(time, phase);
            var repeated = SpatialWindow.CalculateIdleOffset(time, phase);
            Assert.AreEqual(first, repeated, "the same window phase and time must produce the same pose offset");
            Assert.LessOrEqual(Mathf.Abs(first.x), 0.00201f);
            Assert.LessOrEqual(Mathf.Abs(first.y), 0.00451f);
            Assert.LessOrEqual(Mathf.Abs(first.z), 0.00101f);
            var rotation = SpatialWindow.CalculateIdleRotation(time, phase);
            Assert.LessOrEqual(Quaternion.Angle(Quaternion.identity, rotation), 0.5f,
                "ambient rotation must remain subtle");
        }

        [Test]
        public void IdleWindowMotionCanUseIndependentPhases()
        {
            var first = SpatialWindow.CalculateIdleOffset(4f, 0.25f);
            var second = SpatialWindow.CalculateIdleOffset(4f, 2.1f);
            Assert.Greater(Vector3.Distance(first, second), 0.0001f,
                "different floating windows should not move in lockstep");
        }

        [Test]
        public void RegistryFindsWindowsByIdAndOnlyRecentersRegisteredOnes()
        {
            var go = new GameObject("HUD Window", typeof(RectTransform));
            var demo = new GameObject("Demo Canvas", typeof(RectTransform));
            try
            {
                var hud = go.AddComponent<SpatialWindow>();
                hud.Configure(WindowRegistry.HudId, (RectTransform)go.transform, null);
                WindowRegistry.Register(hud);

                var recentered = 0;
                hud.RecenterRequested += () => recentered++;

                Assert.AreEqual(1, WindowRegistry.Count);
                Assert.AreSame(hud, WindowRegistry.Find(WindowRegistry.HudId));
                Assert.IsNull(WindowRegistry.Find(WindowRegistry.BrowserId));
                Assert.IsNull(WindowRegistry.Find("demo"));

                WindowRegistry.RecenterAll();
                Assert.AreEqual(1, recentered, "the registered window recenters itself");

                WindowRegistry.Unregister(hud);
                Assert.AreEqual(0, WindowRegistry.Count);
                WindowRegistry.RecenterAll();
                Assert.AreEqual(1, recentered, "an unregistered window is never touched");
                Assert.IsNotNull(demo);
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(demo);
            }
        }

        [Test]
        public void PrimaryManipulatorPrefersTheHud()
        {
            var keyboardGo = new GameObject("Keyboard", typeof(RectTransform));
            var hudGo = new GameObject("HUD", typeof(RectTransform));
            try
            {
                keyboardGo.AddComponent<WindowManipulator>();
                var keyboard = keyboardGo.AddComponent<SpatialWindow>();
                keyboard.Configure(WindowRegistry.KeyboardId, (RectTransform)keyboardGo.transform, null);
                WindowRegistry.Register(keyboard);
                Assert.AreSame(keyboardGo.GetComponent<WindowManipulator>(), WindowRegistry.PrimaryManipulator);

                var hudManipulator = hudGo.AddComponent<WindowManipulator>();
                var hud = hudGo.AddComponent<SpatialWindow>();
                hud.Configure(WindowRegistry.HudId, (RectTransform)hudGo.transform, null);
                WindowRegistry.Register(hud);
                Assert.AreSame(hudManipulator, WindowRegistry.PrimaryManipulator);
            }
            finally
            {
                Object.DestroyImmediate(keyboardGo);
                Object.DestroyImmediate(hudGo);
            }
        }

        [Test]
        public void SavedPoseIsPerWindowAndRestoresNearTheHead()
        {
            var headGo = new GameObject("Head");
            var windowGo = new GameObject("Browser Window", typeof(RectTransform));
            try
            {
                var head = headGo.transform;
                head.SetPositionAndRotation(new Vector3(0f, 1.6f, 0f), Quaternion.Euler(0f, 30f, 0f));
                var surface = (RectTransform)windowGo.transform;
                var window = windowGo.AddComponent<SpatialWindow>();
                window.Configure(k_TestPoseId, surface, head);
                Assert.IsFalse(window.HasSavedPose);

                surface.SetPositionAndRotation(new Vector3(0.8f, 1.7f, 1.4f), Quaternion.Euler(0f, 15f, 0f));
                window.SaveCurrentPose();
                Assert.IsTrue(window.HasSavedPose);

                // Another window's saved pose is independent.
                Assert.IsFalse(WindowRegistry.Find(WindowRegistry.HudId) != null);
                var otherGo = new GameObject("Other Window", typeof(RectTransform));
                try
                {
                    var other = otherGo.AddComponent<SpatialWindow>();
                    other.Configure("test-other", (RectTransform)otherGo.transform, head);
                    Assert.IsFalse(other.HasSavedPose, "saving one window must not mark another as saved");
                }
                finally
                {
                    SpatialWindow.ClearSavedPose("test-other");
                    Object.DestroyImmediate(otherGo);
                }

                var expectedPosition = surface.position;
                var expectedRotation = surface.rotation;
                surface.SetPositionAndRotation(new Vector3(-5f, -5f, -5f), Quaternion.identity);
                Assert.IsTrue(window.TryApplySavedPose());
                Assert.Less(Vector3.Distance(expectedPosition, surface.position), 0.002f);
                Assert.Less(Quaternion.Angle(expectedRotation, surface.rotation), 0.1f);
            }
            finally
            {
                Object.DestroyImmediate(windowGo);
                Object.DestroyImmediate(headGo);
            }
        }
    }
}
