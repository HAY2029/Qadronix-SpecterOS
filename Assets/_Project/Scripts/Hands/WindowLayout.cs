using System.Collections.Generic;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// One window's pose relative to the head: Offset is in meters in the head's yaw frame (x right,
    /// y up, z forward), LocalRotation is the rotation relative to that frame, and Scale is the size
    /// factor (1 = the window's default size). Pure, so EditMode tests can check it.
    /// </summary>
    public struct WindowPose
    {
        public Vector3 Offset;
        public Quaternion LocalRotation;
        public float Scale;

        public static WindowPose Default => new()
        {
            Offset = new Vector3(0f, 0f, 1.2f),
            LocalRotation = Quaternion.identity,
            Scale = 1f,
        };
    }

    /// <summary>
    /// Pure helpers for placing spatial windows around the head without letting one window's state
    /// touch another's: head-yaw frames, saved poses, and angular slots that do not overlap.
    /// </summary>
    public static class WindowLayout
    {
        public const float MinScale = 0.5f;
        public const float MaxScale = 2.5f;

        // Default poses, in meters relative to the head (y up) and metres to the canvas. The main
        // HUD is a big screen at about 1.5 m: its default preset (1.1x of the 760 dp canvas) covers
        // about 60 degrees horizontally. It sits high enough that its largest preset stays clear of
        // the keyboard and touchpad below it; the Dock's pill is at the bottom. With these values no
        // two default panels overlap (see LayoutDefaultsTests).
        public const float HudOffsetY = 0.36f;
        public const float HudDistance = 1.5f;
        public const float BrowserOffsetY = 0.18f;
        public const float BrowserDistance = 1.32f;
        public const float KeyboardOffsetY = -0.36f;
        public const float KeyboardDistance = 0.88f;
        public const float TouchpadOffsetY = -0.36f;
        public const float TouchpadDistance = 0.88f;
        public const float DockOffsetY = -0.82f;
        public const float DockDistance = 0.94f;
        // Windows keep this many degrees apart, so a new one never touches an old one's edge.
        public const float GapDegrees = 2f;
        public const float StepDegrees = 12f;
        public const float MaxSearchDegrees = 85f;

        /// <summary>The head's rotation around the vertical only, with any pitch and roll removed.</summary>
        public static Quaternion HeadYawRotation(Quaternion headRotation)
        {
            var forward = Vector3.ProjectOnPlane(headRotation * Vector3.forward, Vector3.up);
            if (forward.sqrMagnitude < 1e-4f)
                forward = Vector3.forward;
            return Quaternion.LookRotation(forward.normalized, Vector3.up);
        }

        public static float ClampScale(float scale) => Mathf.Clamp(scale, MinScale, MaxScale);

        public static Vector3 WorldPosition(Vector3 headPosition, Quaternion headRotation, Vector3 offset) =>
            headPosition + HeadYawRotation(headRotation) * SpatialStability.ClampHeadOffset(offset);

        public static Quaternion WorldRotation(Quaternion headRotation, Quaternion localRotation) =>
            HeadYawRotation(headRotation) * localRotation;

        /// <summary>The pose of a world transform, relative to the head's current yaw frame.</summary>
        public static WindowPose ToPose(Vector3 headPosition, Quaternion headRotation, Vector3 worldPosition,
            Quaternion worldRotation, float scale)
        {
            var inverse = Quaternion.Inverse(HeadYawRotation(headRotation));
            return new WindowPose
            {
                Offset = SpatialStability.ClampHeadOffset(inverse * (worldPosition - headPosition)),
                LocalRotation = inverse * worldRotation,
                Scale = ClampScale(scale),
            };
        }

        /// <summary>Yaw of a head-relative offset (x right, z forward), in degrees.</summary>
        public static float YawDegrees(Vector3 offset) => Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;

        /// <summary>Pitch of a head-relative offset (y up, x/z forward), in degrees.</summary>
        public static float PitchDegrees(Vector3 offset) =>
            Mathf.Atan2(offset.y, new Vector2(offset.x, offset.z).magnitude) * Mathf.Rad2Deg;

        /// <summary>
        /// A window's angular rectangle around the head, in degrees: x is yaw (left negative, right
        /// positive), y is pitch (up positive); width and height are its angular size.
        /// </summary>
        public static Rect AngularRect(Vector3 headPosition, Quaternion headRotation, Vector3 worldPosition,
            float worldWidth, float worldHeight)
        {
            var local = Quaternion.Inverse(HeadYawRotation(headRotation)) * (worldPosition - headPosition);
            var depth = Mathf.Max(0.1f, new Vector2(local.x, local.z).magnitude);
            var distance = Mathf.Max(0.1f, local.magnitude);
            var yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            var pitch = Mathf.Atan2(local.y, depth) * Mathf.Rad2Deg;
            var halfWidth = Mathf.Atan2(Mathf.Max(0f, worldWidth) * 0.5f, distance) * Mathf.Rad2Deg;
            var halfHeight = Mathf.Atan2(Mathf.Max(0f, worldHeight) * 0.5f, distance) * Mathf.Rad2Deg;
            return Rect.MinMaxRect(yaw - halfWidth, pitch - halfHeight, yaw + halfWidth, pitch + halfHeight);
        }

        public static bool Overlaps(Rect a, Rect b, float margin = GapDegrees) =>
            a.xMin - margin < b.xMax && a.xMax + margin > b.xMin &&
            a.yMin - margin < b.yMax && a.yMax + margin > b.yMin;

        static float OverlapArea(Rect a, Rect b)
        {
            var width = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
            var height = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
            return width > 0f && height > 0f ? width * height : 0f;
        }

        static float OverlapScore(Rect candidate, IReadOnlyList<Rect> occupied)
        {
            var total = 0f;
            for (var i = 0; i < occupied.Count; i++)
                total += OverlapArea(candidate, occupied[i]);
            return total;
        }

        /// <summary>
        /// The yaw (degrees, relative to where the head faces) where a window of this angular size at
        /// this pitch covers none of the occupied angular rectangles. Tries the preferred yaw, then
        /// the same distance to the right and left, then farther out, up to maxSearch. If every slot
        /// overlaps, returns the one that overlaps the least. Pure.
        /// </summary>
        public static float FindClearYaw(float preferredYaw, float pitchDegrees, float halfWidthDegrees,
            float halfHeightDegrees, IReadOnlyList<Rect> occupied, float maxSearchDegrees = MaxSearchDegrees,
            float stepDegrees = StepDegrees)
        {
            if (occupied == null || occupied.Count == 0)
                return preferredYaw;
            if (stepDegrees <= 0.01f)
                stepDegrees = StepDegrees;
            if (halfWidthDegrees < 0f)
                halfWidthDegrees = 0f;
            if (halfHeightDegrees < 0f)
                halfHeightDegrees = 0f;
            var maxSteps = Mathf.Max(1, Mathf.FloorToInt(maxSearchDegrees / stepDegrees));
            var bestYaw = preferredYaw;
            var bestScore = float.MaxValue;

            Rect Candidate(float yaw) => Rect.MinMaxRect(yaw - halfWidthDegrees, pitchDegrees - halfHeightDegrees,
                yaw + halfWidthDegrees, pitchDegrees + halfHeightDegrees);

            void Consider(float yaw)
            {
                var candidate = Candidate(yaw);
                var score = OverlapScore(candidate, occupied);
                var clear = true;
                for (var i = 0; i < occupied.Count && clear; i++)
                    clear = !Overlaps(candidate, occupied[i]);
                if (clear)
                {
                    bestYaw = yaw;
                    bestScore = 0f;
                    return;
                }
                if (score < bestScore)
                {
                    bestScore = score;
                    bestYaw = yaw;
                }
            }

            Consider(preferredYaw);
            if (bestScore <= 0f)
                return bestYaw;

            // A clear slot starts at an occupied rectangle's edge plus the window's half width
            // and the gap. Try those exact edges outward so the window sits as close as possible.
            var edgeCandidates = new List<(float yaw, float distance, int side)>();
            for (var i = 0; i < occupied.Count; i++)
            {
                var rect = occupied[i];
                var right = rect.xMax + halfWidthDegrees + GapDegrees;
                var rightDistance = right - preferredYaw;
                if (rightDistance > 0f && rightDistance <= maxSearchDegrees)
                    edgeCandidates.Add((right, rightDistance, 0));
                var left = rect.xMin - halfWidthDegrees - GapDegrees;
                var leftDistance = preferredYaw - left;
                if (leftDistance > 0f && leftDistance <= maxSearchDegrees)
                    edgeCandidates.Add((left, leftDistance, 1));
            }
            edgeCandidates.Sort((a, b) =>
            {
                var byDistance = a.distance.CompareTo(b.distance);
                return byDistance != 0 ? byDistance : a.side.CompareTo(b.side);
            });
            for (var i = 0; i < edgeCandidates.Count; i++)
            {
                var yaw = edgeCandidates[i].yaw;
                var candidate = Candidate(yaw);
                var clear = true;
                for (var j = 0; j < occupied.Count && clear; j++)
                    clear = !Overlaps(candidate, occupied[j]);
                if (clear)
                    return yaw;
            }

            for (var step = 1; step <= maxSteps; step++)
            {
                var right = preferredYaw + step * stepDegrees;
                var rightScore = OverlapScore(Candidate(right), occupied);
                if (rightScore <= 0f)
                    return right;
                if (rightScore < bestScore)
                {
                    bestScore = rightScore;
                    bestYaw = right;
                }
                var left = preferredYaw - step * stepDegrees;
                var leftScore = OverlapScore(Candidate(left), occupied);
                if (leftScore <= 0f)
                    return left;
                if (leftScore < bestScore)
                {
                    bestScore = leftScore;
                    bestYaw = left;
                }
            }
            return bestYaw;
        }
    }
}
