using System.Text;

namespace CardboardXR.UI
{
    /// <summary>
    /// Arabic display text for TextMesh Pro: TextMesh Pro does not join Arabic letters itself, so
    /// Shape maps each letter to its isolated, initial, medial or final presentation form (and maps
    /// lam-alef to its ligature). Pair it with isRightToLeftText, which TextMesh Pro uses to place
    /// the shaped glyphs right to left. TMP reverses the whole string, which also mirrors numbers and
    /// Latin words, so Shape pre-reverses non-Arabic runs to cancel that. Pure, so EditMode tests can
    /// check every form.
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
                ['\u0626'] = ('\uFE89', '\uFE8B', '\uFE8C', '\uFE8A'), // yeh hamza
                ['\u0627'] = ('\uFE8D', '\0', '\0', '\uFE8E'), // alef
                ['\u0628'] = ('\uFE8F', '\uFE91', '\uFE92', '\uFE90'), // beh
                ['\u0629'] = ('\uFE93', '\0', '\0', '\uFE94'), // teh marbuta
                ['\u062A'] = ('\uFE95', '\uFE97', '\uFE98', '\uFE96'), // teh
                ['\u062B'] = ('\uFE99', '\uFE9B', '\uFE9C', '\uFE9A'), // theh
                ['\u062C'] = ('\uFE9D', '\uFE9F', '\uFEA0', '\uFE9E'), // jeem
                ['\u062D'] = ('\uFEA1', '\uFEA3', '\uFEA4', '\uFEA2'), // hah
                ['\u062E'] = ('\uFEA5', '\uFEA7', '\uFEA8', '\uFEA6'), // khah
                ['\u062F'] = ('\uFEA9', '\0', '\0', '\uFEAA'), // dal
                ['\u0630'] = ('\uFEAB', '\0', '\0', '\uFEAC'), // thal
                ['\u0631'] = ('\uFEAD', '\0', '\0', '\uFEAE'), // reh
                ['\u0632'] = ('\uFEAF', '\0', '\0', '\uFEB0'), // zain
                ['\u0633'] = ('\uFEB1', '\uFEB3', '\uFEB4', '\uFEB2'), // seen
                ['\u0634'] = ('\uFEB5', '\uFEB7', '\uFEB8', '\uFEB6'), // sheen
                ['\u0635'] = ('\uFEB9', '\uFEBB', '\uFEBC', '\uFEBA'), // sad
                ['\u0636'] = ('\uFEBD', '\uFEBF', '\uFEC0', '\uFEBE'), // dad
                ['\u0637'] = ('\uFEC1', '\uFEC3', '\uFEC4', '\uFEC2'), // tah
                ['\u0638'] = ('\uFEC5', '\uFEC7', '\uFEC8', '\uFEC6'), // zah
                ['\u0639'] = ('\uFEC9', '\uFECB', '\uFECC', '\uFECA'), // ain
                ['\u063A'] = ('\uFECD', '\uFECF', '\uFED0', '\uFECE'), // ghain
                ['\u0641'] = ('\uFED1', '\uFED3', '\uFED4', '\uFED2'), // feh
                ['\u0642'] = ('\uFED5', '\uFED7', '\uFED8', '\uFED6'), // qaf
                ['\u0643'] = ('\uFED9', '\uFEDB', '\uFEDC', '\uFEDA'), // kaf
                ['\u0644'] = ('\uFEDD', '\uFEDF', '\uFEE0', '\uFEDE'), // lam
                ['\u0645'] = ('\uFEE1', '\uFEE3', '\uFEE4', '\uFEE2'), // meem
                ['\u0646'] = ('\uFEE5', '\uFEE7', '\uFEE8', '\uFEE6'), // noon
                ['\u0647'] = ('\uFEE9', '\uFEEB', '\uFEEC', '\uFEEA'), // heh
                ['\u0648'] = ('\uFEED', '\0', '\0', '\uFEEE'), // waw
                ['\u0649'] = ('\uFEEF', '\0', '\0', '\uFEF0'), // alef maksura
                ['\u064A'] = ('\uFEF1', '\uFEF3', '\uFEF4', '\uFEF2'), // yeh
                ['\u067E'] = ('\uFB56', '\uFB58', '\uFB59', '\uFB57'), // peh
                ['\u0686'] = ('\uFB7A', '\uFB7C', '\uFB7D', '\uFB7B'), // tcheh
                ['\u0698'] = ('\uFB8A', '\0', '\0', '\uFB8B'), // jeh
                ['\u06A9'] = ('\uFB8E', '\uFB90', '\uFB91', '\uFB8F'), // keheh
                ['\u06AF'] = ('\uFB92', '\uFB94', '\uFB95', '\uFB93'), // gaf
                ['\u06CC'] = ('\uFBFC', '\uFBFE', '\uFBFF', '\uFBFD'), // farsi yeh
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

        // Harakat (vowel and tanween marks) and superscript alef. They sit on a letter and must not
        // break its join to the next letter.
        static bool IsMark(char c) =>
            (c >= '\u064B' && c <= '\u065F') || c == '\u0670' || (c >= '\u06D6' && c <= '\u06ED');

        static bool JoinsForward(char c) => s_Forms.TryGetValue(c, out var f) && f.ini != '\0';

        static bool JoinsBackward(char c) => s_Forms.TryGetValue(c, out var f) && f.fin != '\0';

        static (char isolated, char final) LamAlefLigatures(char alef)
        {
            switch (alef)
            {
                case '\u0622': return ('\uFEF5', '\uFEF6'); // alef madda
                case '\u0623': return ('\uFEF7', '\uFEF8'); // alef hamza above
                case '\u0625': return ('\uFEF9', '\uFEFA'); // alef hamza below
                default: return ('\uFEFB', '\uFEFC');      // plain alef
            }
        }

        static bool IsLamAlefPartner(char c) => c is '\u0627' or '\u0622' or '\u0623' or '\u0625';

        static int PreviousBase(char[] chars, int index)
        {
            for (var i = index - 1; i >= 0; i--)
                if (!IsMark(chars[i]))
                    return i;
            return -1;
        }

        static int NextBase(char[] chars, int index)
        {
            for (var i = index + 1; i < chars.Length; i++)
                if (!IsMark(chars[i]))
                    return i;
            return -1;
        }

        /// <summary>Maps Arabic letters to their contextual presentation forms and orders mixed text for TMP RTL. Other characters are kept.</summary>
        public static string Shape(string text)
        {
            if (string.IsNullOrEmpty(text) || !ContainsArabic(text))
                return text ?? string.Empty;
            // TMP's RTL mode draws each line right to left in the order the lines come, so explicit
            // lines stay top to bottom. Only the letters inside each line need shaping.
            var normalized = text.Replace("\r\n", "\n");
            if (normalized.IndexOf('\n') < 0)
                return ShapeLine(normalized);
            var lines = normalized.Split('\n');
            for (var i = 0; i < lines.Length; i++)
                lines[i] = ShapeLine(lines[i]);
            return string.Join("\n", lines);
        }

        static string ShapeLine(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;
            var chars = text.ToCharArray();
            var builder = new StringBuilder(chars.Length);
            for (var i = 0; i < chars.Length; i++)
            {
                var c = chars[i];
                if (IsMark(c))
                {
                    builder.Append(c);
                    continue;
                }
                if (!s_Forms.TryGetValue(c, out var forms))
                {
                    builder.Append(c);
                    continue;
                }
                var prev = PreviousBase(chars, i);
                var next = NextBase(chars, i);
                // Lam followed by alef becomes one ligature; if the letter before joins, the final form.
                if (c == '\u0644' && next >= 0 && IsLamAlefPartner(chars[next]))
                {
                    var prevJoinsLam = prev >= 0 && JoinsForward(chars[prev]);
                    var (isolatedLigature, finalLigature) = LamAlefLigatures(chars[next]);
                    builder.Append(prevJoinsLam ? finalLigature : isolatedLigature);
                    // Keep any harakat between lam and alef; NextBase skips them only for joining.
                    for (var mark = i + 1; mark < next; mark++)
                        builder.Append(chars[mark]);
                    i = next;
                    continue;
                }
                var connectsBefore = prev >= 0 && JoinsForward(chars[prev]) && JoinsBackward(c);
                var connectsAfter = next >= 0 && JoinsBackward(chars[next]) && forms.ini != '\0';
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
            return ReorderMixedForRtl(builder.ToString());
        }

        // TMP's RTL mode reverses the whole string, which also turns "123" into "321" and mirrors
        // English words. Pre-reversing each non-Arabic run (inside its surrounding spaces) cancels
        // that: TMP then places the Arabic right to left and keeps numbers and Latin text readable.
        static string ReorderMixedForRtl(string shaped)
        {
            var result = new StringBuilder(shaped.Length);
            var i = 0;
            while (i < shaped.Length)
            {
                if (IsArabicRtlChar(shaped[i]))
                {
                    result.Append(shaped[i]);
                    i++;
                    continue;
                }
                var start = i;
                while (i < shaped.Length && !IsArabicRtlChar(shaped[i]))
                    i++;
                var coreStart = start;
                var coreEnd = i;
                while (coreStart < coreEnd && char.IsWhiteSpace(shaped[coreStart]))
                    coreStart++;
                while (coreEnd > coreStart && char.IsWhiteSpace(shaped[coreEnd - 1]))
                    coreEnd--;
                for (var w = start; w < coreStart; w++)
                    result.Append(shaped[w]);
                for (var c = coreEnd - 1; c >= coreStart; c--)
                    result.Append(shaped[c]);
                for (var w = coreEnd; w < i; w++)
                    result.Append(shaped[w]);
            }
            return result.ToString();
        }

        static bool IsArabicRtlChar(char c)
        {
            if ((c >= '\uFB50' && c <= '\uFDFF') || (c >= '\uFE70' && c <= '\uFEFF'))
                return true;
            return IsMark(c) || s_Forms.ContainsKey(c) || (c >= '\u0750' && c <= '\u077F');
        }
    }
}
