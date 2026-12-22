using System.Collections.Generic;
using CardboardXR.Hands;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Stereo.Tests
{
    // First-run room setup: the pure wall-clearance check keeps the default layout out of walls.
    public class RoomSetupTests
    {
        static RoomSetupGeometry.WallSpan Wall(float x, float z, float halfWidth = 1.5f, float minY = -1f,
            float maxY = 1.6f) => new()
        {
            Center = new Vector3(x, 0f, z),
            Normal = Vector3.forward,
            Across = Vector3.right,
            HalfWidth = halfWidth,
            MinY = minY,
            MaxY = maxY,
        };

        [Test]
        public void EmptyRoomAllowsTheLayout()
        {
            var walls = new List<RoomSetupGeometry.WallSpan>();
            Assert.IsTrue(RoomSetupGeometry.CanPlaceLayout(Vector3.zero, Vector3.forward, walls, out var clearance));
            Assert.IsTrue(float.IsPositiveInfinity(clearance));
        }

        [Test]
        public void FarWallAllowsTheLayout()
        {
            var walls = new List<RoomSetupGeometry.WallSpan> { Wall(0f, 3f) };
            Assert.IsTrue(RoomSetupGeometry.CanPlaceLayout(Vector3.zero, Vector3.forward, walls, out var clearance));
            Assert.IsTrue(float.IsPositiveInfinity(clearance), "a wall beyond the required clearance is not in the way");
        }

        [Test]
        public void NearWallBlocksTheLayout()
        {
            var walls = new List<RoomSetupGeometry.WallSpan> { Wall(0f, 1.0f) };
            Assert.IsFalse(RoomSetupGeometry.CanPlaceLayout(Vector3.zero, Vector3.forward, walls, out var clearance));
            Assert.AreEqual(1.0f, clearance, 0.001f);
            Assert.Greater(RoomSetupGeometry.RequiredClearance, 1.0f);
        }

        [Test]
        public void WallBesideTheLookDirectionIsIgnored()
        {
            var walls = new List<RoomSetupGeometry.WallSpan> { Wall(4f, 1.0f, halfWidth: 0.5f) };
            Assert.IsTrue(RoomSetupGeometry.CanPlaceLayout(Vector3.zero, Vector3.forward, walls, out _));
        }

        [Test]
        public void WallBehindTheUserIsIgnored()
        {
            var walls = new List<RoomSetupGeometry.WallSpan>
            {
                new()
                {
                    Center = new Vector3(0f, 0f, -1f),
                    Normal = Vector3.forward,
                    Across = Vector3.right,
                    HalfWidth = 2f,
                    MinY = -1f,
                    MaxY = 1.6f,
                },
            };
            Assert.IsTrue(RoomSetupGeometry.CanPlaceLayout(Vector3.zero, Vector3.forward, walls, out _));
        }

        [Test]
        public void LowTableEdgeIsNotATallWall()
        {
            var walls = new List<RoomSetupGeometry.WallSpan> { Wall(0f, 1.0f, minY: -1.6f, maxY: -1.1f) };
            Assert.IsTrue(RoomSetupGeometry.CanPlaceLayout(Vector3.zero, Vector3.forward, walls, out _),
                "a surface below the layout's vertical extent does not block the screen");
        }

        [Test]
        public void ClearanceLeavesRoomForTheLargestHud()
        {
            Assert.Greater(RoomSetupGeometry.RequiredClearance, WindowLayout.HudDistance);
            Assert.GreaterOrEqual(RoomSetupGeometry.WallMargin, 0.25f);
        }

        [Test]
        public void VerticalNormalsAreWallsAndUpNormalsAreNot()
        {
            Assert.IsTrue(RoomSetupGeometry.IsVerticalNormal(Vector3.forward));
            Assert.IsTrue(RoomSetupGeometry.IsVerticalNormal(Vector3.right));
            Assert.IsFalse(RoomSetupGeometry.IsVerticalNormal(Vector3.up));
            Assert.IsFalse(RoomSetupGeometry.IsVerticalNormal(Vector3.down));
        }
    }
}
