using CardboardXR.Stereo;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Pure helpers that keep floating windows stable: reachable bounds, smoothing, focus hysteresis,
    /// submit de-duplication and a safe read of the background mode. No Unity objects are touched here,
    /// so EditMode tests can check every rule directly.
    /// </summary>
    public static class SpatialStability
    {
        public const float MinHeadDistance = 0.5f;
        public const float MaxHeadDistance = 3.0f;
        // Comfortable vertical range around the horizon, in degrees.
        public const float MaxElevationDegrees = 32f;
        public const float MinElevationDegrees = -40f;
        // The window must stay in front of the face, so its forward offset never drops below this.
        public const float MinForward = 0.05f;
        // Two submits closer than this are one Enter press (TMP onSubmit + AirKeyboard KEY ENTER).
        public const float SubmitDedupeSeconds = 0.1f;
        // Mirrors the private key inside BackgroundModeController. Reading it avoids reading
        // CurrentMode before that component's Start has finished.
        public const string BackgroundModePrefsKey = "BackgroundMode";

        public static float ClampHeadDistance(float distance) =>
            Mathf.Clamp(distance, MinHeadDistance, MaxHeadDistance);

        /// <summary>
        /// Clamps a head-relative offset (x right, y up, z forward, in meters) so the window stays in
        /// front of the user, inside a comfortable elevation range and between MinHeadDistance and
        /// MaxHeadDistance from the head. Pure.
        /// </summary>
        public static Vector3 ClampHeadOffset(Vector3 offset)
        {
            if (offset.z < MinForward)
                offset.z = MinForward;

            var horizontal = Mathf.Sqrt(offset.x * offset.x + offset.z * offset.z);
            if (horizontal < 1e-4f)
                horizontal = MinForward;
            var maxY = horizontal * Mathf.Tan(MaxElevationDegrees * Mathf.Deg2Rad);
            var minY = horizontal * Mathf.Tan(MinElevationDegrees * Mathf.Deg2Rad);
            offset.y = Mathf.Clamp(offset.y, minY, maxY);

            var distance = offset.magnitude;
            if (distance < 1e-4f)
                return new Vector3(0f, 0f, MinHeadDistance);
            if (distance < MinHeadDistance)
                offset *= MinHeadDistance / distance;
            else if (distance > MaxHeadDistance)
            {
                offset *= MaxHeadDistance / distance;
                // Scaling down to the maximum distance can push the offset behind the face plane.
                // Keep it in front and fit the rest of the offset inside the maximum distance.
                if (offset.z < MinForward)
                {
                    offset.z = MinForward;
                    var lateral = new Vector2(offset.x, offset.y);
                    var maxLateral = Mathf.Sqrt(Mathf.Max(0f, MaxHeadDistance * MaxHeadDistance - MinForward * MinForward));
                    if (lateral.magnitude > maxLateral)
                    {
                        lateral = lateral.normalized * maxLateral;
                        offset.x = lateral.x;
                        offset.y = lateral.y;
                    }
                    horizontal = Mathf.Sqrt(offset.x * offset.x + offset.z * offset.z);
                    if (horizontal < 1e-4f)
                        horizontal = MinForward;
                    offset.y = Mathf.Clamp(offset.y, horizontal * Mathf.Tan(MinElevationDegrees * Mathf.Deg2Rad),
                        horizontal * Mathf.Tan(MaxElevationDegrees * Mathf.Deg2Rad));
                }
            }
            return offset;
        }

        /// <summary>Frame-rate independent blend factor for exponential smoothing. Pure.</summary>
        public static float SmoothAlpha(float rate, float deltaTime)
        {
            if (rate <= 0f || deltaTime <= 0f)
                return 0f;
            return 1f - Mathf.Exp(-rate * deltaTime);
        }

        /// <summary>Moves a value toward a target by exponential smoothing. Pure.</summary>
        public static Vector3 SmoothToward(Vector3 current, Vector3 target, float rate, float deltaTime) =>
            Vector3.Lerp(current, target, SmoothAlpha(rate, deltaTime));

        /// <summary>
        /// True when a submit at this time is a new submit, not the second half of the same Enter
        /// press. Updates lastSubmitTime when it accepts. Pure.
        /// </summary>
        public static bool ConsumeSubmit(ref float lastSubmitTime, float now)
        {
            if (lastSubmitTime > float.NegativeInfinity && now - lastSubmitTime < SubmitDedupeSeconds)
                return false;
            lastSubmitTime = now;
            return true;
        }

        /// <summary>
        /// Passthrough state that is correct even before BackgroundModeController.Start has run:
        /// the passthrough controller is authoritative when present, otherwise the saved preference.
        /// Pure.
        /// </summary>
        public static bool IsPassthroughActive(PassthroughController passthrough, bool hasSavedMode, int savedMode)
        {
            if (passthrough != null)
                return passthrough.IsOn;
            return hasSavedMode && savedMode == (int)BackgroundMode.Passthrough;
        }
    }

    /// <summary>
    /// Keeps a chosen owner (HUD or browser) from switching too fast while the gaze moves between the
    /// two windows. A new owner must stay observed for enterSeconds; leaving the active owner needs
    /// exitSeconds of a new steady observation. Pure logic, used by CoreServices.
    /// </summary>
    public sealed class FocusHysteresis
    {
        public const int None = 0;
        public const int Hud = 1;
        public const int Browser = 2;

        readonly float m_EnterSeconds;
        readonly float m_ExitSeconds;
        int m_Active;
        int m_Candidate;
        float m_CandidateSince;

        public int Active => m_Active;

        public FocusHysteresis(int initial = None, float enterSeconds = 0.12f, float exitSeconds = 0.25f)
        {
            m_EnterSeconds = Mathf.Max(0f, enterSeconds);
            m_ExitSeconds = Mathf.Max(0f, exitSeconds);
            m_Active = initial;
            m_Candidate = initial;
        }

        /// <summary>Feeds the current observation and returns the active owner.</summary>
        public int Update(int observed, float time)
        {
            if (observed == None)
            {
                // Gaze left both windows: cancel any pending switch, keep the active owner.
                m_Candidate = m_Active;
                m_CandidateSince = time;
                return m_Active;
            }
            if (observed == m_Active)
            {
                m_Candidate = observed;
                m_CandidateSince = time;
                return m_Active;
            }
            if (observed != m_Candidate)
            {
                m_Candidate = observed;
                m_CandidateSince = time;
                return m_Active;
            }
            var wait = m_Active == None ? m_EnterSeconds : m_ExitSeconds;
            if (time - m_CandidateSince >= wait)
                m_Active = observed;
            return m_Active;
        }

        public void Reset(int active, float time)
        {
            m_Active = active;
            m_Candidate = active;
            m_CandidateSince = time;
        }
    }
}
