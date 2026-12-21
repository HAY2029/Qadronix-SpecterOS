using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Extra gestures from the 21 tracked hand joints (MediaPipe order, world meters). A fist has
    /// every fingertip closer to the wrist than that finger's middle joint. A thumb + middle pinch
    /// has the thumb and middle tips together while the index tip stays clear of the thumb, so the
    /// normal thumb + index pinch in HandSubsystemFeed is never mistaken for it.
    /// </summary>
    public static class HandGestures
    {
        public const int ThumbTip = HandGeometry.ThumbTip;
        public const int IndexTip = HandGeometry.IndexTip;
        public const int MiddleTip = 12;

        static readonly int[] s_Tips = { 8, 12, 16, 20 };
        static readonly int[] s_Pips = { 6, 10, 14, 18 };

        /// <summary>True when all four fingers are curled toward the palm. Pure.</summary>
        public static bool IsFist(Vector3[] joints)
        {
            if (joints == null || joints.Length < HandGeometry.JointCount)
                return false;
            var wrist = joints[0];
            for (var i = 0; i < s_Tips.Length; i++)
            {
                if (Vector3.Distance(joints[s_Tips[i]], wrist) >= Vector3.Distance(joints[s_Pips[i]], wrist))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// True when the thumb and middle tips are closer than distanceThreshold and the thumb and
        /// index tips are at least indexGuard apart. Pure.
        /// </summary>
        public static bool IsThumbMiddleClose(Vector3[] joints, float distanceThreshold, float indexGuard)
        {
            if (joints == null || joints.Length < HandGeometry.JointCount)
                return false;
            if (Vector3.Distance(joints[ThumbTip], joints[MiddleTip]) >= distanceThreshold)
                return false;
            return Vector3.Distance(joints[ThumbTip], joints[IndexTip]) >= indexGuard;
        }
    }

    /// <summary>
    /// Stateful detector for the fist and thumb + middle pinch gestures. Each gesture must be held
    /// briefly before it fires once, and must release before it can fire again. Thumb + middle
    /// uses hysteresis so it does not flicker at the threshold.
    /// </summary>
    public sealed class HandGestureDetector
    {
        public const float ThumbMiddleClose = 0.035f;
        public const float ThumbMiddleRelease = 0.06f;
        public const float ThumbIndexGuard = 0.05f;
        public const float HoldSeconds = 0.12f;

        float m_FistHeld;
        float m_ThumbMiddleHeld;
        bool m_IsFist;
        bool m_IsThumbMiddle;

        public bool IsFist => m_IsFist;
        public bool IsThumbMiddlePinch => m_IsThumbMiddle;
        /// <summary>True for one frame when the fist gesture fires.</summary>
        public bool FistStarted { get; private set; }
        /// <summary>True for one frame when the thumb + middle pinch fires.</summary>
        public bool ThumbMiddlePinchStarted { get; private set; }

        public void Update(Vector3[] joints, bool tracking, float deltaTime)
        {
            FistStarted = false;
            ThumbMiddlePinchStarted = false;
            if (!tracking || joints == null)
            {
                m_FistHeld = 0f;
                m_ThumbMiddleHeld = 0f;
                m_IsFist = false;
                m_IsThumbMiddle = false;
                return;
            }

            var fistNow = HandGestures.IsFist(joints);
            if (fistNow)
            {
                m_FistHeld += deltaTime;
                if (!m_IsFist && m_FistHeld >= HoldSeconds)
                {
                    m_IsFist = true;
                    FistStarted = true;
                }
            }
            else
            {
                m_FistHeld = 0f;
                m_IsFist = false;
            }

            var threshold = m_IsThumbMiddle ? ThumbMiddleRelease : ThumbMiddleClose;
            var thumbMiddleNow = !fistNow && HandGestures.IsThumbMiddleClose(joints, threshold, ThumbIndexGuard);
            if (thumbMiddleNow)
            {
                m_ThumbMiddleHeld += deltaTime;
                if (!m_IsThumbMiddle && m_ThumbMiddleHeld >= HoldSeconds)
                {
                    m_IsThumbMiddle = true;
                    ThumbMiddlePinchStarted = true;
                }
            }
            else
            {
                m_ThumbMiddleHeld = 0f;
                m_IsThumbMiddle = false;
            }
        }
    }
}
