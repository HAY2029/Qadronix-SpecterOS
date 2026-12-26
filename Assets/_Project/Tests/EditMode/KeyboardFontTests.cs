using System.Collections.Generic;
using System.IO;
using CardboardXR.Hands;
using CardboardXR.UI;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Stereo.Tests
{
    // The keyboard letters must be visible: the buttons must leave room for a letter, the English
    // font must have the Latin letters and digits, and the Arabic font must have every Arabic key
    // both as a base letter and as its joined presentation form.
    public class KeyboardFontTests
    {
        static string FontPath(string fileName) => Path.Combine(Application.dataPath, "_Project", "UI", "Fonts", fileName);

        static HashSet<int> Cmap(string fileName)
        {
            var data = File.ReadAllBytes(FontPath(fileName));
            var tables = 0;
            tables |= data[4] << 8;
            tables |= data[5];
            var cmapOffset = -1;
            for (var i = 0; i < tables; i++)
            {
                var record = 12 + i * 16;
                var tag = "" + (char)data[record] + (char)data[record + 1] + (char)data[record + 2] + (char)data[record + 3];
                if (tag != "cmap")
                    continue;
                cmapOffset = (data[record + 8] << 24) | (data[record + 9] << 16) | (data[record + 10] << 8) | data[record + 11];
                break;
            }
            Assert.GreaterOrEqual(cmapOffset, 0, fileName + " has a cmap table");
            var codes = new HashSet<int>();
            int U16(int offset) => (data[offset] << 8) | data[offset + 1];
            int U32(int offset) => (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
            var subtables = U16(cmapOffset + 2);
            for (var i = 0; i < subtables; i++)
            {
                var record = cmapOffset + 4 + i * 8;
                var sub = cmapOffset + U32(record + 4);
                var format = U16(sub);
                if (format == 4)
                {
                    var segCount = U16(sub + 6) / 2;
                    var ends = sub + 14;
                    var starts = ends + segCount * 2 + 2;
                    for (var s = 0; s < segCount; s++)
                    {
                        var start = U16(starts + s * 2);
                        var end = U16(ends + s * 2);
                        if (start == 0xFFFF)
                            continue;
                        for (var c = start; c <= end; c++)
                            codes.Add(c);
                    }
                }
                else if (format == 12)
                {
                    var groups = U32(sub + 12);
                    for (var g = 0; g < groups; g++)
                    {
                        var group = sub + 16 + g * 12;
                        var start = U32(group);
                        var end = U32(group + 4);
                        for (var c = start; c <= end; c++)
                            codes.Add(c);
                    }
                }
            }
            return codes;
        }

        [Test]
        public void RobotoHasEveryEnglishKeyLetterAndDigit()
        {
            foreach (var file in new[] { "Roboto-Regular.ttf", "Roboto-Medium.ttf" })
            {
                var codes = Cmap(file);
                foreach (var c in AirKeyboard.EnglishKeyLetters + "abcdefghijklmnopqrstuvwxyz0123456789")
                    Assert.IsTrue(codes.Contains(c), $"{file} lacks '{c}' (U+{(int)c:X4})");
            }
        }

        [Test]
        public void ArabicFontHasEveryArabicKeyAndItsShapedForm()
        {
            var codes = Cmap("Amiri-Regular.ttf");
            foreach (var c in AirKeyboard.ArabicKeyLetters)
                Assert.IsTrue(codes.Contains(c), $"Amiri lacks base letter '{c}' (U+{(int)c:X4})");
            foreach (var c in AirKeyboard.ArabicKeyLetters)
            {
                var shaped = ArabicText.Shape(c.ToString());
                Assert.AreEqual(1, shaped.Length, "one glyph per key");
                Assert.IsTrue(codes.Contains(shaped[0]), $"Amiri lacks the shaped form of '{c}' (U+{(int)shaped[0]:X4})");
            }
            // The thal letter is on the Arabic keyboard and Amiri has its shaped form.
            Assert.IsTrue(AirKeyboard.ArabicKeyLetters.IndexOf('ذ') >= 0);
            // The lam-alef key maps to its ligature and that ligature is in the font.
            var lamAlef = ArabicText.Shape("لا");
            Assert.AreEqual('\uFEFB', lamAlef[0]);
            Assert.IsTrue(codes.Contains(lamAlef[0]));
            // A joined word uses forms that all exist in the font.
            foreach (var c in ArabicText.Shape("مرحبا"))
                Assert.IsTrue(codes.Contains(c), $"Amiri lacks U+{(int)c:X4}");
        }

        [Test]
        public void RobotoHasNoArabicLetters()
        {
            // Evidence for the diagnosis: the original font could never draw Arabic keys.
            var codes = Cmap("Roboto-Regular.ttf");
            Assert.IsFalse(codes.Contains('ض'));
            Assert.IsFalse(codes.Contains('م'));
        }

        [Test]
        public void NarrowKeyButtonsLeaveRoomForALetter()
        {
            // The old label box was width - 48 + 4 = 4 dp for a 48 dp key and 0 dp for 44 dp:
            // ellipsized away. The label now has room for at least one 14 dp glyph.
            Assert.GreaterOrEqual(M3.LabelWidth(44f, false), 24f);
            Assert.GreaterOrEqual(M3.LabelWidth(48f, false), 24f);
            Assert.GreaterOrEqual(M3.LabelWidth(72f, false), 40f);
            Assert.Greater(M3.LabelWidth(164f, true), 80f);
        }

        [Test]
        public void ArabicShapingUsesIsolatedInitialMedialFinalAndLamAlef()
        {
            Assert.IsFalse(ArabicText.ContainsArabic("Qadronix 123"));
            Assert.IsTrue(ArabicText.ContainsArabic("قادرونكس"));
            Assert.AreEqual("\uFE8F", ArabicText.Shape("ب"));
            Assert.AreEqual("\uFE91\uFE90", ArabicText.Shape("بب"));
            Assert.AreEqual("\uFE91\uFE92\uFE90", ArabicText.Shape("ببب"));
            Assert.AreEqual("\uFB56", ArabicText.Shape("پ"));
            Assert.AreEqual("\uFB58\uFB57", ArabicText.Shape("پپ"),
                "Persian peh must use its initial, then final presentation form");
            Assert.AreEqual("\uFE8D", ArabicText.Shape("ا"));
            Assert.AreEqual("\uFEA9", ArabicText.Shape("د"));
            Assert.AreEqual("\uFE8D\uFE8F", ArabicText.Shape("اب"),
                "right-joining alef must not connect forward to beh");
            Assert.AreEqual("\uFEFB", ArabicText.Shape("لا"));
            Assert.AreEqual("\uFE91\uFEFC", ArabicText.Shape("بلا"));
            Assert.AreEqual("\uFEF7", ArabicText.Shape("لأ"), "hamza-above alef needs its own ligature");
            Assert.AreEqual("\uFEF9", ArabicText.Shape("لإ"), "hamza-below alef needs its own ligature");
            Assert.AreEqual("\uFEF5", ArabicText.Shape("لآ"), "madda alef needs its own ligature");
            Assert.AreEqual("\uFEF7\u064E", ArabicText.Shape("لَأ"),
                "harakat between lam and alef must survive ligature formation");
            Assert.AreEqual("\uFEF7\u0651\u064E", ArabicText.Shape("لَّأ"),
                "multiple harakat must keep their original order");
            Assert.AreEqual("\uFE91\uFEF8", ArabicText.Shape("بلأ"),
                "a preceding joining letter must select the final hamza-above ligature");
            Assert.AreEqual("Qadronix", ArabicText.Shape("Qadronix"));
            // Mixed text is pre-ordered for TMP's RTL pass: the number and Latin word stay readable.
            Assert.IsTrue(ArabicText.Shape("مرحبا 123").EndsWith(" 321"));
            Assert.IsTrue(ArabicText.Shape("مرحبا Google").EndsWith(" elgooG"));
            // TMP draws the lines in order (top to bottom), so explicit lines keep their order.
            Assert.AreEqual(ArabicText.Shape("ب") + "\n" + ArabicText.Shape("ج"), ArabicText.Shape("ب\nج"));
        }
    }
}
