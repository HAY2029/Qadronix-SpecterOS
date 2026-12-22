using System;

namespace CardboardXR.Hands
{
    // One quick favorite shown on the Web Mode home page: a public link, its title and a Material icon.
    public sealed class WebFavorite
    {
        public string Title;
        public string Url;
        public string Icon;
    }

    // Web Mode's rules, apart from anything on screen: which text is a direct link and which is a
    // Google search, the public home favorites, and the command that opens a link on the paired
    // Windows PC (DesktopStreamer control channel). No secrets or private data live here.
    public static class WebModeUrls
    {
        public const string SearchHome = "https://www.google.com";
        public const string SearchPrefix = "https://www.google.com/search?q=";
        public const string EasyEdaEditor = "https://easyeda.com/editor";
        public const string OpenOnPcPrefix = "OPEN_URL ";
        public const int MaxUrlLength = 512;

        // The small, public list on the Web Mode home page: Google search and the EasyEDA editor.
        public static readonly WebFavorite[] Favorites =
        {
            new WebFavorite { Title = "بحث Google", Url = SearchHome, Icon = "explore" },
            new WebFavorite { Title = "EasyEDA Editor", Url = EasyEdaEditor, Icon = "edit" },
        };

        // True only for an absolute http or https link with a host: never for javascript:, file: or
        // data: links, and never for text with spaces or control characters.
        public static bool IsValidHttpUrl(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return false;
            var trimmed = raw.Trim();
            if (trimmed.Length > MaxUrlLength)
                return false;
            for (var i = 0; i < trimmed.Length; i++)
            {
                var c = trimmed[i];
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                    return false;
            }
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
                return false;
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                return false;
            if (string.IsNullOrEmpty(uri.Host))
                return false;
            return uri.Host.IndexOf('.') > 0 || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);
        }

        // What the address bar does with its text: empty goes to the search home page; a link opens as
        // it is; a bare host such as "easyeda.com/editor" becomes https; anything else is a Google search.
        public static (string url, bool isSearch, string query) Resolve(string rawInput)
        {
            if (string.IsNullOrWhiteSpace(rawInput))
                return (SearchHome, false, string.Empty);
            var trimmed = rawInput.Trim();
            if (IsValidHttpUrl(trimmed))
                return (trimmed, false, string.Empty);
            if (LooksLikeBareHost(trimmed) && IsValidHttpUrl("https://" + trimmed))
                return ("https://" + trimmed, false, string.Empty);
            return (SearchPrefix + Uri.EscapeDataString(trimmed), true, trimmed);
        }

        // The host of a link for short labels, or the text itself when it is not a link.
        public static string DisplayHost(string url)
        {
            var trimmed = (url ?? string.Empty).Trim();
            return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host) ? uri.Host : trimmed;
        }

        // The control-channel command that opens a link in the Windows PC's default browser, or null
        // when the link is not a safe http(s) address to send.
        public static string OpenOnPcCommand(string url)
        {
            var trimmed = (url ?? string.Empty).Trim();
            return IsValidHttpUrl(trimmed) ? OpenOnPcPrefix + trimmed : null;
        }

        static bool LooksLikeBareHost(string text)
        {
            if (text.IndexOf(' ') >= 0 || text.IndexOf("://", StringComparison.Ordinal) >= 0)
                return false;
            var dot = text.IndexOf('.');
            return dot > 0 && dot < text.Length - 1 && !text.EndsWith(".", StringComparison.Ordinal) &&
                   text.IndexOf("..", StringComparison.Ordinal) < 0;
        }
    }
}
