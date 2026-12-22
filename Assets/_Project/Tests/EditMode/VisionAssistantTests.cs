using System;
using CardboardXR.Hands;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Stereo.Tests
{
    // Vision AI: visual-intent detection, on-request policy, key-panel privacy guard, image limits,
    // request JSON and reply parsing. Pure logic only; the screen capture and network call need a device.
    public class VisionAssistantTests
    {
        [Serializable]
        class TestPayload
        {
            public string model;
            public TestMessage[] messages;
            public int max_tokens;
            public float temperature;
        }

        [Serializable]
        class TestMessage
        {
            public string role;
            public TestPart[] content;
        }

        [Serializable]
        class TestPart
        {
            public string type;
            public string text;
            public TestImage image_url;
        }

        [Serializable]
        class TestImage
        {
            public string url;
        }

        [Test]
        public void VisualRequestsAreDetectedInArabicAndEnglish()
        {
            var visual = new[]
            {
                "ماذا ترى؟", "ماذا ترى في الشاشة", "انظر إلى الشاشة", "اشرح لي هذا الخطأ",
                "ترجم هذا النص إلى العربية", "اقرأ الشاشة", "ما هذا الخطأ؟", "صف لي الشاشة",
                "what do you see?", "Explain this code", "Translate this text", "read screen",
                "What's this error?",
            };
            foreach (var text in visual)
                Assert.IsTrue(VisionIntent.IsVisual(text), text);
        }

        [Test]
        public void NormalCommandsAreNotVisualRequests()
        {
            var normal = new[]
            {
                "", "   ", null, "افتح المتصفح", "أغلق الشاشة", "كبّر الشاشة", "صغّر النافذة",
                "اعد ضبط النوافذ", "open browser", "close all windows", "recenter the window",
                "ما هو الطقس اليوم", "ماذا تريد أن تفعل", "اقراض", "الخطأ",
            };
            foreach (var text in normal)
                Assert.IsFalse(VisionIntent.IsVisual(text), text ?? "(null)");
        }

        [Test]
        public void CaptureIsBlockedWhileTheKeyPanelIsOpen()
        {
            Assert.IsFalse(VisionPolicy.CanCapture(true, true, true, out var reason));
            Assert.AreEqual(VisionPolicy.KeyPanelReason, reason);
        }

        [Test]
        public void CaptureNeedsEnabledVisionAndAKey()
        {
            Assert.IsTrue(VisionPolicy.CanCapture(true, false, true, out var okReason));
            Assert.IsEmpty(okReason);

            Assert.IsFalse(VisionPolicy.CanCapture(false, false, true, out var disabledReason));
            Assert.AreEqual(VisionPolicy.DisabledReason, disabledReason);

            Assert.IsFalse(VisionPolicy.CanCapture(true, false, false, out var noKeyReason));
            Assert.AreEqual(VisionPolicy.NoKeyReason, noKeyReason);
        }

        [Test]
        public void VisionIsOnByDefaultAndNormalCommandsSkipIt()
        {
            Assert.AreEqual(1, VisionSettings.DefaultEnabledValue, "vision is enabled by default");
            // An ordinary command is never sent to the vision model, even with vision on.
            Assert.IsFalse(VisionSettings.DefaultEnabledValue == 1 && VisionIntent.IsVisual("افتح المتصفح"));
            Assert.IsTrue(VisionSettings.DefaultEnabledValue == 1 && VisionIntent.IsVisual("ماذا ترى"));
        }

        [Test]
        public void VisionModelIsLlama4ScoutAndCanBeOverridden()
        {
            Assert.AreEqual("meta-llama/llama-4-scout-17b-16e-instruct", VisionSettings.DefaultModel);
            Assert.AreEqual(VisionSettings.DefaultModel, VisionSettings.ResolveModel(null));
            Assert.AreEqual(VisionSettings.DefaultModel, VisionSettings.ResolveModel("  "));
            Assert.AreEqual("custom/vision-model", VisionSettings.ResolveModel(" custom/vision-model "));
        }

        [Test]
        public void ImagePlanKeepsAspectAndFitsTheLimit()
        {
            Assert.AreEqual((1024, 1365), VisionImage.FitWidth(2064, 2752, 1024));
            Assert.AreEqual((800, 600), VisionImage.FitWidth(800, 600, 1024), "small images are not upscaled");
            Assert.AreEqual((768, 432), VisionImage.FitWidth(1920, 1080, 768));
            Assert.AreEqual((768, 2), VisionImage.FitWidth(1000, 2, 768));
            Assert.AreEqual((0, 0), VisionImage.FitWidth(0, 0, 1024));

            Assert.IsTrue(VisionImage.StepAt(0, out var first));
            Assert.AreEqual(1024, first.MaxWidth);
            Assert.AreEqual(75, first.Quality);
            Assert.IsTrue(VisionImage.StepAt(2, out var lowQuality));
            Assert.AreEqual(1024, lowQuality.MaxWidth);
            Assert.AreEqual(50, lowQuality.Quality);
            Assert.IsTrue(VisionImage.StepAt(3, out var smaller));
            Assert.AreEqual(768, smaller.MaxWidth);
            Assert.AreEqual(60, smaller.Quality);
            Assert.IsTrue(VisionImage.StepAt(4, out var last));
            Assert.AreEqual(768, last.MaxWidth);
            Assert.AreEqual(50, last.Quality);
            Assert.IsFalse(VisionImage.StepAt(5, out _));

            Assert.IsTrue(VisionImage.IsWithinLimit(VisionImage.MaxBytes));
            Assert.IsFalse(VisionImage.IsWithinLimit(VisionImage.MaxBytes + 1));
            Assert.IsFalse(VisionImage.IsWithinLimit(0));
            Assert.AreEqual(500 * 1024, VisionImage.MaxBytes);
        }

        [Test]
        public void RequestJsonCarriesModelQuestionAndImage()
        {
            const string question = "اشرح \"هذا\" السطر\nثم ترجمه";
            var body = VisionRequest.BuildJson(VisionSettings.DefaultModel, question, "QUJD");
            Assert.IsFalse(body.Contains("null"), "no null fields are sent");
            var payload = JsonUtility.FromJson<TestPayload>(body);
            Assert.IsNotNull(payload);
            Assert.AreEqual("meta-llama/llama-4-scout-17b-16e-instruct", payload.model);
            Assert.AreEqual(VisionRequest.MaxTokens, payload.max_tokens);
            Assert.AreEqual(2, payload.messages.Length);

            Assert.AreEqual("system", payload.messages[0].role);
            Assert.AreEqual("text", payload.messages[0].content[0].type);
            Assert.AreEqual(VisionRequest.SystemPrompt, payload.messages[0].content[0].text);

            var user = payload.messages[1];
            Assert.AreEqual("user", user.role);
            Assert.AreEqual(2, user.content.Length);
            Assert.AreEqual("text", user.content[0].type);
            Assert.AreEqual(question, user.content[0].text);
            Assert.AreEqual("image_url", user.content[1].type);
            Assert.AreEqual("data:image/jpeg;base64,QUJD", user.content[1].image_url.url);
            Assert.AreEqual("data:image/jpeg;base64,QUJD", VisionRequest.DataUrl("QUJD"));
        }

        [Test]
        public void EmptyQuestionFallsBackToADefaultQuestion()
        {
            var payload = JsonUtility.FromJson<TestPayload>(
                VisionRequest.BuildJson(VisionSettings.DefaultModel, "  ", "QUJD"));
            Assert.AreEqual(VisionRequest.DefaultQuestion, payload.messages[1].content[0].text);
        }

        [Test]
        public void CompletionWithJsonReplyAndCommandIsParsed()
        {
            const string content = "{\"reply\":\"هذا خطأ في الاتصال بالشبكة.\",\"command\":\"افتح الإعدادات\"}";
            var completion = "{\"choices\":[{\"message\":{\"content\":" + Quote(content) + "}}]}";
            var reply = VisionResponse.ParseCompletion(completion);
            Assert.IsTrue(reply.Ok);
            Assert.AreEqual("هذا خطأ في الاتصال بالشبكة.", reply.Text);
            Assert.AreEqual("افتح الإعدادات", reply.Command);
        }

        [Test]
        public void CodeFencedAndPlainTextRepliesAreHandled()
        {
            var fenced = VisionResponse.ParseContent("```json\n{\"reply\":\"Translated text\",\"command\":\"\"}\n```");
            Assert.IsTrue(fenced.Ok);
            Assert.AreEqual("Translated text", fenced.Text);
            Assert.IsEmpty(fenced.Command);

            var plain = VisionResponse.ParseContent("This screen shows a browser error 404.");
            Assert.IsTrue(plain.Ok);
            Assert.AreEqual("This screen shows a browser error 404.", plain.Text);
            Assert.IsEmpty(plain.Command);

            var withProse = VisionResponse.ParseContent("Here is the answer: {\"reply\":\"مرحباً\",\"command\":\"\"}");
            Assert.AreEqual("مرحباً", withProse.Text);

            Assert.IsFalse(VisionResponse.ParseCompletion("").Ok);
            Assert.IsFalse(VisionResponse.ParseCompletion("not json").Ok);
            Assert.IsFalse(VisionResponse.ParseCompletion("{\"choices\":[]}").Ok);
            Assert.IsFalse(VisionResponse.ParseContent("   ").Ok);
        }

        [Test]
        public void SupportedReplyCommandsRunThroughTheLocalCommandPath()
        {
            Assert.IsTrue(LocalVoiceCommands.TryParse("افتح المتصفح", out var open));
            Assert.AreEqual(LocalVoiceAction.Open, open.Action);
            Assert.IsTrue(LocalVoiceCommands.TryParse("كبّر الشاشة", out var enlarge));
            Assert.AreEqual(LocalVoiceAction.Enlarge, enlarge.Action);
            Assert.IsTrue(LocalVoiceCommands.TryParse("أغلق كل النوافذ", out var closeAll));
            Assert.AreEqual(LocalVoiceAction.Close, closeAll.Action);
            Assert.AreEqual(LocalVoiceTarget.All, closeAll.Target);
            Assert.IsFalse(LocalVoiceCommands.TryParse("اكتب رسالة إلى أحمد", out _),
                "an unsupported command is only shown, never run");
        }

        [Test]
        public void FailureMessagesNeverIncludeTheKeyOrBody()
        {
            var unauthorized = VisionResponse.DescribeFailure(401, "HTTP 401 with gsk_secret");
            StringAssert.DoesNotContain("gsk_secret", unauthorized);
            StringAssert.Contains("401", unauthorized);
            StringAssert.Contains("غير صالح", VisionResponse.DescribeFailure(401, null));
            StringAssert.Contains("429", VisionResponse.DescribeFailure(429, null));
        }

        [Test]
        public void TimingLogListsStagesWithoutImageData()
        {
            var line = VisionLog.FormatTimingLog(120.4f, 45.2f, 830.6f);
            Assert.AreEqual("[Vision] Timing capture=120ms compress=45ms model=831ms", line);
            Assert.AreEqual("[Vision] Image 1024x1365 182KB", VisionLog.FormatImageLog(1024, 1365, 182 * 1024));
            StringAssert.DoesNotContain("base64", line);
        }

        static string Quote(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
