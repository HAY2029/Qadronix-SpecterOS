using CardboardXR.Hands;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Stereo.Tests
{
    public class SpatialWindowMotionTests
    {
        [Test]
        public void IdleTranslationRemainsWithinSubCentimeterBounds()
        {
            const float side = 0.002f;
            const float vertical = 0.0045f;
            for (var i = 0; i < 600; i++)
            {
                var offset = SpatialWindow.CalculateIdleOffset(i * 0.1f, 1.73f);
                Assert.LessOrEqual(Mathf.Abs(offset.x), side + 0.000001f);
                Assert.LessOrEqual(Mathf.Abs(offset.y), vertical + 0.000001f);
                Assert.LessOrEqual(Mathf.Abs(offset.z), side * 0.5f + 0.000001f);
            }
        }

        [Test]
        public void IdleRotationRemainsSubtle()
        {
            for (var i = 0; i < 600; i++)
            {
                var rotation = SpatialWindow.CalculateIdleRotation(i * 0.1f, 2.41f);
                Assert.LessOrEqual(Quaternion.Angle(Quaternion.identity, rotation), 0.5f);
            }
        }

        [Test]
        public void RecoveringBasePoseDoesNotPersistTheAmbientOffset()
        {
            var basePosition = new Vector3(0.4f, 1.2f, 2.1f);
            var baseRotation = Quaternion.Euler(4f, 32f, -2f);
            var localOffset = new Vector3(0.0015f, -0.003f, 0.0005f);
            var localRotation = Quaternion.Euler(0.12f, -0.2f, 0.08f);
            var displayedPosition = basePosition + baseRotation * localOffset;
            var displayedRotation = baseRotation * localRotation;

            SpatialWindow.RecoverIdleBasePose(displayedPosition, displayedRotation, localOffset, localRotation,
                out var recoveredPosition, out var recoveredRotation);

            Assert.Less(Vector3.Distance(basePosition, recoveredPosition), 0.00001f);
            Assert.Less(Quaternion.Angle(baseRotation, recoveredRotation), 0.001f);
        }

        [Test]
        public void WindowsCanUseIndependentMotionPhases()
        {
            var first = SpatialWindow.CalculateIdleOffset(4.2f, 0.35f);
            var second = SpatialWindow.CalculateIdleOffset(4.2f, 2.15f);
            Assert.Greater(Vector3.Distance(first, second), 0.0001f);
        }
    }
}
