using System;
using System.Collections.Generic;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Keeps the spatial windows tidy: one main window shows at a time, the other main window is
    /// minimized to an icon in the Dock; the keyboard and touchpad also take turns, as they share
    /// the space under the main window. Every window not showing has a Dock icon that reopens it.
    /// Close All hides every window and Arrange returns them to their default poses. Pure state, so
    /// EditMode tests can drive it with stand-in windows.
    /// </summary>
    public static class WindowDeck
    {
        public const string MainGroup = "main";
        public const string InputGroup = "input";

        public sealed class Entry
        {
            public string Id;
            public string Title;
            public string Icon;
            public string Group;
            public Func<bool> IsOpen;
            public Action Show;
            public Action Hide;
        }

        static readonly Dictionary<string, Entry> s_Entries = new();
        static readonly List<Entry> s_Order = new();
        static bool s_Suppress;

        /// <summary>Raised when a window opens or closes or the list changes (the Dock tray follows it).</summary>
        public static event Action Changed;

        /// <summary>Rises when the set of windows or their icons changes (the Dock rebuilds its tray).</summary>
        public static int LayoutVersion { get; private set; }

        /// <summary>Rises when any window opens or closes (the Dock refreshes tray visibility).</summary>
        public static int StateVersion { get; private set; }

        public static IReadOnlyList<Entry> Entries => s_Order;

        public static void Register(string id, string title, string icon, string group, Func<bool> isOpen, Action show, Action hide)
        {
            if (string.IsNullOrEmpty(id))
                return;
            if (s_Entries.TryGetValue(id, out var existing))
                s_Order.Remove(existing);
            var entry = new Entry { Id = id, Title = title, Icon = icon, Group = group, IsOpen = isOpen, Show = show, Hide = hide };
            s_Entries[id] = entry;
            s_Order.Add(entry);
            LayoutVersion++;
            NotifyChanged();
        }

        public static void Unregister(string id)
        {
            if (string.IsNullOrEmpty(id) || !s_Entries.TryGetValue(id, out var entry))
                return;
            s_Entries.Remove(id);
            s_Order.Remove(entry);
            LayoutVersion++;
            NotifyChanged();
        }

        public static void Clear()
        {
            s_Entries.Clear();
            s_Order.Clear();
            s_Suppress = false;
            LayoutVersion++;
            NotifyChanged();
        }

        public static bool TryGet(string id, out Entry entry) => s_Entries.TryGetValue(id ?? string.Empty, out entry);

        public static bool IsOpen(string id) => s_Entries.TryGetValue(id ?? string.Empty, out var entry) && entry.IsOpen != null && entry.IsOpen();

        /// <summary>Shows a window, first minimizing any other window in its group (main or input).</summary>
        public static void Open(string id)
        {
            if (!s_Entries.TryGetValue(id ?? string.Empty, out var target))
                return;
            s_Suppress = true;
            HideGroupSiblings(target);
            target.Show?.Invoke();
            s_Suppress = false;
            NotifyChanged();
        }

        /// <summary>Called by a window after its own SetVisible changes. Opening it minimizes the
        /// other window in its group; closing it only updates the Dock.</summary>
        public static void NotifyVisibility(string id, bool visible)
        {
            if (s_Suppress)
                return;
            if (visible && s_Entries.TryGetValue(id ?? string.Empty, out var entry))
            {
                s_Suppress = true;
                HideGroupSiblings(entry);
                s_Suppress = false;
            }
            NotifyChanged();
        }

        /// <summary>Hides every window; each shows as an icon in the Dock.</summary>
        public static void CloseAll()
        {
            s_Suppress = true;
            for (var i = s_Order.Count - 1; i >= 0; i--)
                s_Order[i].Hide?.Invoke();
            s_Suppress = false;
            NotifyChanged();
        }

        /// <summary>Returns every registered window to its own default pose, clear of the others.</summary>
        public static void ArrangeAll()
        {
            WindowRegistry.RecenterAll();
        }

        static void HideGroupSiblings(Entry target)
        {
            if (string.IsNullOrEmpty(target.Group))
                return;
            for (var i = 0; i < s_Order.Count; i++)
            {
                var other = s_Order[i];
                if (other == target || other.Group != target.Group)
                    continue;
                if (other.IsOpen != null && !other.IsOpen())
                    continue;
                other.Hide?.Invoke();
            }
        }

        static void NotifyChanged()
        {
            StateVersion++;
            Changed?.Invoke();
        }
    }
}
