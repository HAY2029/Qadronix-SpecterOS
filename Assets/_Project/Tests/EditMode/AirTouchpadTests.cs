using CardboardXR.Hands;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Stereo.Tests
{
    public class AirTouchpadTests
    {
        [Test]
        public void RelativeMappingCoversTheRectAndClampsOutside()
        {
            var rect = new Rect(-100f, -50f, 200f, 100f);
            Assert.AreEqual(Vector2.zero, AirTouchpad.ToRelative(new Vector2(-100f, -50f), rect));
            Assert.AreEqual(Vector2.one, AirTouchpad.ToRelative(new Vector2(100f, 50f), rect));
            Assert.AreEqual(new Vector2(0.5f, 0.5f), AirTouchpad.ToRelative(Vector2.zero, rect));
            Assert.AreEqual(Vector2.zero, AirTouchpad.ToRelative(new Vector2(-500f, -500f), rect));
            Assert.AreEqual(Vector2.one, AirTouchpad.ToRelative(new Vector2(500f, 500f), rect));
        }

        [Test]
        public void RelativeCursorFollowsSensitivityAndStaysInsideBounds()
        {
            var start = new Vector2(0.5f, 0.5f);
            var moved = AirTouchpad.ApplyRelative(start, new Vector2(0.01f, 0f), sensitivity: 1f, acceleration: 0f, deltaTime: 1f / 60f);
            Assert.AreEqual(0.51f, moved.x, 1e-4f);
            Assert.AreEqual(0.5f, moved.y, 1e-4f);

            var doubleSensitivity = AirTouchpad.ApplyRelative(start, new Vector2(0.01f, 0f), sensitivity: 2f, acceleration: 0f, deltaTime: 1f / 60f);
            Assert.AreEqual(0.52f, doubleSensitivity.x, 1e-4f);

            var clamped = AirTouchpad.ApplyRelative(new Vector2(0.99f, 0.01f), new Vector2(1f, -1f), sensitivity: 4f, acceleration: 0f, deltaTime: 1f / 60f);
            Assert.AreEqual(new Vector2(1f, 0f), clamped);

            var frozen = AirTouchpad.ApplyRelative(start, new Vector2(0.2f, 0.2f), sensitivity: 0f, acceleration: 0f, deltaTime: 1f / 60f);
            Assert.AreEqual(start, frozen);
        }

        [Test]
        public void AccelerationCurveGivesMoreSpeedToFastSwipes()
        {
            var start = new Vector2(0.5f, 0.5f);
            var slow = AirTouchpad.ApplyRelative(start, new Vector2(0.001f, 0f), sensitivity: 1f, acceleration: 1f, deltaTime: 1f / 30f);
            var fast = AirTouchpad.ApplyRelative(start, new Vector2(0.01f, 0f), sensitivity: 1f, acceleration: 1f, deltaTime: 1f / 30f);
            var slowGain = (slow.x - 0.5f) / 0.001f;
            var fastGain = (fast.x - 0.5f) / 0.01f;
            Assert.Greater(fastGain, slowGain);
            Assert.LessOrEqual(fastGain, 20f);
        }

        [Test]
        public void ScrollStepsAccumulateAndKeepTheRemainder()
        {
            var accumulator = 0f;
            Assert.AreEqual(0, AirTouchpad.ConsumeScrollSteps(ref accumulator, 0.05f, 0.1f));
            Assert.AreEqual(0.05f, accumulator, 1e-5f);
            Assert.AreEqual(1, AirTouchpad.ConsumeScrollSteps(ref accumulator, 0.07f, 0.1f));
            Assert.AreEqual(0.02f, accumulator, 1e-5f);
            Assert.AreEqual(-2, AirTouchpad.ConsumeScrollSteps(ref accumulator, -0.25f, 0.1f));
            Assert.AreEqual(-0.03f, accumulator, 1e-5f);
            Assert.AreEqual(0, AirTouchpad.ConsumeScrollSteps(ref accumulator, 0.5f, 0f));
        }
    }
}
