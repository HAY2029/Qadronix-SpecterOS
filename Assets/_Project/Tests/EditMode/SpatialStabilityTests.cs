using CardboardXR.Hands;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Stereo.Tests
{
    public class SpatialStabilityTests
    {
        [Test]
        public void HeadOffsetsStayWithinReachableDistanceAndInFront()
        {
            var tooNear = SpatialStability.ClampHeadOffset(new Vector3(0f, 0f, 0.1f));
            Assert.AreEqual(SpatialStability.MinHeadDistance, tooNear.magnitude, 1e-4f);

            var tooFar = SpatialStability.ClampHeadOffset(new Vector3(0f, 0f, 12f));
            Assert.AreEqual(SpatialStability.MaxHeadDistance, tooFar.magnitude, 1e-4f);

            var behind = SpatialStability.ClampHeadOffset(new Vector3(0f, 0f, -2f));
            Assert.GreaterOrEqual(behind.z, SpatialStability.MinForward - 1e-4f);

            var fine = new Vector3(0.1f, 0.05f, 1.2f);
            Assert.AreEqual(fine, SpatialStability.ClampHeadOffset(fine));

            for (var i = 0; i < 200; i++)
            {
                var raw = new Vector3(Mathf.Sin(i * 0.7f) * 4f, Mathf.Cos(i * 0.3f) * 4f, Mathf.Sin(i * 0.11f) * 5f);
                var clamped = SpatialStability.ClampHeadOffset(raw);
                Assert.GreaterOrEqual(clamped.magnitude, SpatialStability.MinHeadDistance - 1e-3f);
                Assert.LessOrEqual(clamped.magnitude, SpatialStability.MaxHeadDistance + 1e-3f);
                Assert.GreaterOrEqual(clamped.z, SpatialStability.MinForward - 1e-4f);
            }
        }

        [Test]
        public void HeadOffsetElevationStaysComfortable()
        {
            var high = SpatialStability.ClampHeadOffset(new Vector3(0f, 10f, 0.5f));
            var elevation = Mathf.Atan2(high.y, high.z) * Mathf.Rad2Deg;
            Assert.LessOrEqual(elevation, SpatialStability.MaxElevationDegrees + 0.01f);

            var low = SpatialStability.ClampHeadOffset(new Vector3(0f, -10f, 0.5f));
            var lowElevation = Mathf.Atan2(low.y, low.z) * Mathf.Rad2Deg;
            Assert.GreaterOrEqual(lowElevation, SpatialStability.MinElevationDegrees - 0.01f);
        }

        [Test]
        public void DistanceClampMatchesBounds()
        {
            Assert.AreEqual(0.5f, SpatialStability.ClampHeadDistance(0.1f));
            Assert.AreEqual(3f, SpatialStability.ClampHeadDistance(9f));
            Assert.AreEqual(1.4f, SpatialStability.ClampHeadDistance(1.4f));
        }

        [Test]
        public void ExponentialSmoothingConvergesWithoutOvershoot()
        {
            Assert.AreEqual(0f, SpatialStability.SmoothAlpha(10f, 0f));
            Assert.AreEqual(0f, SpatialStability.SmoothAlpha(0f, 0.1f));
            var current = Vector3.zero;
            var target = new Vector3(1f, 0f, 0f);
            for (var i = 0; i < 120; i++)
                current = SpatialStability.SmoothToward(current, target, 10f, 1f / 60f);
            Assert.AreEqual(1f, current.x, 0.01f);
            Assert.LessOrEqual(current.x, 1f + 1e-4f);
        }

        [Test]
        public void FocusHysteresisWaitsBeforeSwitchingOwners()
        {
            var focus = new FocusHysteresis(FocusHysteresis.Hud, enterSeconds: 0.12f, exitSeconds: 0.25f);
            // Gaze jumps to the browser for a moment: the HUD keeps ownership.
            Assert.AreEqual(FocusHysteresis.Hud, focus.Update(FocusHysteresis.Browser, 1.0f));
            Assert.AreEqual(FocusHysteresis.Hud, focus.Update(FocusHysteresis.Browser, 1.05f));
            // Gaze stays on the browser past the exit delay: the browser takes over.
            Assert.AreEqual(FocusHysteresis.Browser, focus.Update(FocusHysteresis.Browser, 1.30f));
            // A quick glance back at the HUD does not switch.
            Assert.AreEqual(FocusHysteresis.Browser, focus.Update(FocusHysteresis.Hud, 1.35f));
            // A steady look at the HUD past the exit delay switches.
            Assert.AreEqual(FocusHysteresis.Hud, focus.Update(FocusHysteresis.Hud, 1.65f));
        }

        [Test]
        public void SubmitDedupeRejectsOneEnterPressedTwice()
        {
            var last = float.NegativeInfinity;
            Assert.IsTrue(SpatialStability.ConsumeSubmit(ref last, 10f));
            Assert.IsFalse(SpatialStability.ConsumeSubmit(ref last, 10.02f));
            Assert.IsTrue(SpatialStability.ConsumeSubmit(ref last, 11f));
        }

        [Test]
        public void BackgroundPassthroughFallsBackToSavedPreference()
        {
            Assert.IsTrue(SpatialStability.IsPassthroughActive(null, true, (int)BackgroundMode.Passthrough));
            Assert.IsFalse(SpatialStability.IsPassthroughActive(null, true, (int)BackgroundMode.Virtual));
            Assert.IsFalse(SpatialStability.IsPassthroughActive(null, false, (int)BackgroundMode.Passthrough));
        }
    }
}
