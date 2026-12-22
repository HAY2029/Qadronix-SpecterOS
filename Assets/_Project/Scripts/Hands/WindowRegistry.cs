using System.Collections.Generic;
using CardboardXR.UI;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// The app's central list of spatial windows. Only windows registered here (the HUD, the browser,
    /// the keyboard, the AI key panel, the touchpad and the dock, each with a SpatialWindow component)
    /// take part in recentering, placement, saved poses and glass styling. Demo canvases that never
    /// register stay exactly as their demo placed them.
    /// </summary>
    public static class WindowRegistry
    {
        public const string HudId = "hud";
        public const string BrowserId = "browser";
        public const string KeyboardId = "keyboard";
        public const string KeyPanelId = "keypanel";
        public const string TouchpadId = "touchpad";
        public const string DockId = "dock";

        static readonly List<SpatialWindow> s_Windows = new();

        public static IReadOnlyList<SpatialWindow> Windows => s_Windows;
        public static int Count => s_Windows.Count;

        public static void Register(SpatialWindow window)
        {
            if (window == null || s_Windows.Contains(window))
                return;
            s_Windows.Add(window);
        }

        public static void Unregister(SpatialWindow window)
        {
            if (window != null)
                s_Windows.Remove(window);
        }

        public static void Clear() => s_Windows.Clear();

        public static SpatialWindow Find(string id)
        {
            if (string.IsNullOrEmpty(id))
                return null;
            for (var i = 0; i < s_Windows.Count; i++)
            {
                if (s_Windows[i] != null && s_Windows[i].Id == id)
                    return s_Windows[i];
            }
            return null;
        }

        public static WindowManipulator FindManipulator(string id)
        {
            var window = Find(id);
            return window != null ? window.Manipulator : null;
        }

        /// <summary>The HUD's manipulator, so voice/window commands never pick a demo window by mistake.</summary>
        public static WindowManipulator PrimaryManipulator
        {
            get
            {
                var hud = FindManipulator(HudId);
                if (hud != null)
                    return hud;
                for (var i = 0; i < s_Windows.Count; i++)
                {
                    if (s_Windows[i] != null && s_Windows[i].Manipulator != null)
                        return s_Windows[i].Manipulator;
                }
                return null;
            }
        }

        /// <summary>Asks every registered window to return to its own default pose. Each window moves
        /// only itself and keeps its own scale and state.</summary>
        public static void RecenterAll()
        {
            for (var i = 0; i < s_Windows.Count; i++)
                s_Windows[i]?.RequestRecenter();
        }

        /// <summary>The angular rectangles of every registered window that is showing, except skipId.</summary>
        public static void CollectOccupied(Transform head, string skipId, List<Rect> output)
        {
            if (output == null)
                return;
            output.Clear();
            if (head == null)
                return;
            for (var i = 0; i < s_Windows.Count; i++)
            {
                var window = s_Windows[i];
                if (window == null || window.Id == skipId || !window.gameObject.activeInHierarchy)
                    continue;
                var surface = window.Surface;
                if (surface == null)
                    continue;
                var scale = surface.lossyScale;
                var width = surface.rect.width * Mathf.Abs(scale.x);
                var height = surface.rect.height * Mathf.Abs(scale.y);
                output.Add(WindowLayout.AngularRect(head.position, head.rotation, surface.position, width, height));
            }
        }

        /// <summary>
        /// A yaw for a window of this size (dp, at its distance) and head-relative offset so it covers
        /// none of the other registered windows. Returns the preferred yaw (0) when nothing else shows.
        /// </summary>
        public static float FindClearYaw(string selfId, Transform head, Vector3 headOffset, float distance,
            float widthDp, float heightDp, float preferredYaw = 0f)
        {
            if (head == null || distance <= 0f)
                return preferredYaw;
            var occupied = new List<Rect>();
            CollectOccupied(head, selfId, occupied);
            if (occupied.Count == 0)
                return preferredYaw;
            var worldWidth = M3Theme.DpToMeters(widthDp, distance);
            var worldHeight = M3Theme.DpToMeters(heightDp, distance);
            var halfWidth = Mathf.Atan2(worldWidth * 0.5f, distance) * Mathf.Rad2Deg;
            var halfHeight = Mathf.Atan2(worldHeight * 0.5f, distance) * Mathf.Rad2Deg;
            var pitch = WindowLayout.PitchDegrees(headOffset);
            return WindowLayout.FindClearYaw(preferredYaw, pitch, halfWidth, halfHeight, occupied);
        }
    }
}
