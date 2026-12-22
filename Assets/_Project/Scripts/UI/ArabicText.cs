using System.Text;

namespace CardboardXR.UI
{
    /// <summary>
    /// Arabic display text for TextMesh Pro: TextMesh Pro does not join Arabic letters itself, so
    /// Shape maps each letter to its isolated, initial, medial or final presentation form (and maps
    /// lam-alef to its ligature). Pair it with isRightToLeftText, which TextMesh Pro uses to place
    /// the shaped glyphs right to left. Pure, so EditMode tests can check every form.
    /// </summary>
    public static class ArabicText
    {
        // isolated, initial, medial, final. A zero entry means the letter has no such form
        // (right-joining letters such as alef, dal, reh, waw have no initial or medial form).
        static readonly System.Collections.Generic.Dictionary<char, (char iso, char ini, char med, char fin)> s_Forms =
            new()
            {
                ['\u0621'] = ('\uFE80', '\0', '\0', '\0'), // hamza
                ['\u0622'] = ('\uFE81', '\0', '\0', '\uFE82'), // alef madda
                ['\u0623'] = ('\uFE83', '\0', '\0', '\uFE84'), // alef hamza above
                ['\u0624'] = ('\uFE85', '\0', '\0', '\uFE86'), // waw hamza
                ['\u0625'] = ('\uFE87', '\0', '\0', '\uFE88'), // alef hamza below
                ['\u0626'] = ('\uFE89', '\uFE8A', '\uFE8B', '\uFE8C'), // yeh hamza
                ['\u0627'] = ('\uFE8D', '\0', '\0', '\uFE8E'), // alef
                ['\u0628'] = ('\uFE8F', '\uFE90', '\uFE91', '\uFE92'), // beh
                ['\u0629'] = ('\uFE93', '\0', '\0', '\uFE94'), // teh marbuta
                ['\u062A'] = ('\uFE95', '\uFE96', '\uFE97', '\uFE98'), // teh
                ['\u062B'] = ('\uFE99', '\uFE9A', '\uFE9B', '\uFE9C'), // theh
                ['\u062C'] = ('\uFE9D', '\uFE9E', '\uFE9F', '\uFEA0'), // jeem
                ['\u062D'] = ('\uFEA1', '\uFEA2', '\uFEA3', '\uFEA4'), // hah
                ['\u062E'] = ('\uFEA5', '\uFEA6', '\uFEA7', '\uFEA8'), // khah
                ['\u062F'] = ('\uFEA9', '\0', '\0', '\uFEAA'), // dal
                ['\u0630'] = ('\uFEAB', '\0', '\0', '\uFEAC'), // thal
                ['\u0631'] = ('\uFEAD', '\0', '\0', '\uFEAE'), // reh
                ['\u0632'] = ('\uFEAF', '\0', '\0', '\uFEB0'), // zain
                ['\u0633'] = ('\uFEB1', '\uFEB2', '\uFEB3', '\uFEB4'), // seen
                ['\u0634'] = ('\uFEB5', '\uFEB6', '\uFEB7', '\uFEB8'), // sheen
                ['\u0635'] = ('\uFEB9', '\uFEBA', '\uFEBB', '\uFEBC'), // sad
                ['\u0636'] = ('\uFEBD', '\uFEBE', '\uFEBF', '\uFEC0'), // dad
                ['\u0637'] = ('\uFEC1', '\uFEC2', '\uFEC3', '\uFEC4'), // tah
                ['\u0638'] = ('\uFEC5', '\uFEC6', '\uFEC7', '\uFEC8'), // zah
                ['\u0639'] = ('\uFEC9', '\uFECA', '\uFECB', '\uFECC'), // ain
                ['\u063A'] = ('\uFECD', '\uFECE', '\uFECF', '\uFED0'), // ghain
                ['\u0641'] = ('\uFED1', '\uFED2', '\uFED3', '\uFED4'), // feh
                ['\u0642'] = ('\uFED5', '\uFED6', '\uFED7', '\uFED8'), // qaf
                ['\u0643'] = ('\uFED9', '\uFEDA', '\uFEDB', '\uFEDC'), // kaf
                ['\u0644'] = ('\uFEDD', '\uFEDE', '\uFEDF', '\uFEE0'), // lam
                ['\u0645'] = ('\uFEE1', '\uFEE2', '\uFEE3', '\uFEE4'), // meem
                ['\u0646'] = ('\uFEE5', '\uFEE6', '\uFEE7', '\uFEE8'), // noon
                ['\u0647'] = ('\uFEE9', '\uFEEA', '\uFEEB', '\uFEEC'), // heh
                ['\u0648'] = ('\uFEED', '\0', '\0', '\uFEEE'), // waw
                ['\u0649'] = ('\uFEEF', '\0', '\0', '\uFEF0'), // alef maksura
                ['\u064A'] = ('\uFEF1', '\uFEF2', '\uFEF3', '\uFEF4'), // yeh
                ['\u067E'] = ('\uFB56', '\uFB57', '\uFB58', '\uFB59'), // peh
                ['\u0686'] = ('\uFB7A', '\uFB7B', '\uFB7C', '\uFB7D'), // tcheh
                ['\u0698'] = ('\uFB8A', '\0', '\0', '\uFB8B'), // jeh
                ['\u06A9'] = ('\uFB8E', '\uFB8F', '\uFB90', '\uFB91'), // keheh
                ['\u06AF'] = ('\uFB92', '\uFB93', '\uFB94', '\uFB95'), // gaf
                ['\u06CC'] = ('\uFBFC', '\uFBFD', '\uFBFE', '\uFBFF'), // farsi yeh
            };

        /// <summary>True when the text has any Arabic character (base or presentation form).</summary>
        public static bool ContainsArabic(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if ((c >= '\u0600' && c <= '\u06FF') || (c >= '\u0750' && c <= '\u077F') ||
                    (c >= '\uFB50' && c <= '\uFDFF') || (c >= '\uFE70' && c <= '\uFEFF'))
                    return true;
            }
            return false;
        }

        static bool JoinsForward(char c) => s_Forms.TryGetValue(c, out var f) && f.ini != '\0';

        static bool JoinsBackward(char c) => s_Forms.TryGetValue(c, out var f) && (f.fin != '\0' || f.iso != '\0');

        static bool IsLamAlefPartner(char c) => c is '\u0627' or '\u0622' or '\u0623' or '\u0625';

        /// <summary>Maps Arabic letters to their contextual presentation forms. Other characters pass through.</summary>
        public static string Shape(string text)
        {
            if (string.IsNullOrEmpty(text) || !ContainsArabic(text))
                return text ?? string.Empty;
            var chars = text.ToCharArray();
            var builder = new StringBuilder(chars.Length);
            for (var i = 0; i < chars.Length; i++)
            {
                var c = chars[i];
                if (!s_Forms.TryGetValue(c, out var forms))
                {
                    builder.Append(c);
                    continue;
                }
                // Lam followed by alef becomes one ligature; if the letter before joins, the final form.
                if (c == '\u0644' && i + 1 < chars.Length && IsLamAlefPartner(chars[i + 1]))
                {
                    var prevJoinsLam = i > 0 && JoinsForward(chars[i - 1]);
                    builder.Append(prevJoinsLam ? '\uFEFC' : '\uFEFB');
                    i++;
                    continue;
                }
                var connectsBefore = i > 0 && JoinsForward(chars[i - 1]) && JoinsBackward(c);
                var connectsAfter = i + 1 < chars.Length && JoinsBackward(chars[i + 1]) && forms.ini != '\0';
                char shaped;
                if (connectsBefore && connectsAfter)
                    shaped = forms.med;
                else if (connectsBefore)
                    shaped = forms.fin;
                else if (connectsAfter)
                    shaped = forms.ini;
                else
                    shaped = forms.iso;
                if (shaped == '\0')
                    shaped = forms.iso != '\0' ? forms.iso : c;
                builder.Append(shaped);
            }
            return builder.ToString();
        }
    }
}
