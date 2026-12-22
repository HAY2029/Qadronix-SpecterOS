using CardboardXR.Hands;
using NUnit.Framework;

namespace CardboardXR.Stereo.Tests
{
    // The update card's pure rules: version comparison, messages, build info and download URLs.
    public class UpdateCheckerTests
    {
        [Test]
        public void VersionCodesParseLikeTheBuildScript()
        {
            Assert.AreEqual(10203, UpdateChecker.ParseVersionCode("1.2.3"));
            Assert.AreEqual(100, UpdateChecker.ParseVersionCode("0.1.0"));
            Assert.AreEqual(0, UpdateChecker.ParseVersionCode("0.0.0"));
            Assert.AreEqual(-1, UpdateChecker.ParseVersionCode(""));
            Assert.AreEqual(-1, UpdateChecker.ParseVersionCode("1.x.0"));
        }

        [Test]
        public void NewerBuildIsDetectedByVersionCodeThenVersionName()
        {
            Assert.IsTrue(UpdateChecker.IsNewer(100, "1.0.0", 101, "1.0.1"));
            Assert.IsFalse(UpdateChecker.IsNewer(101, "1.0.1", 101, "1.0.1"));
            Assert.IsFalse(UpdateChecker.IsNewer(102, "1.0.2", 101, "1.0.1"));
            // Without usable codes, the version names decide.
            Assert.IsTrue(UpdateChecker.IsNewer(0, "1.2.3", 0, "1.2.4"));
            Assert.IsFalse(UpdateChecker.IsNewer(0, "1.2.3", 0, "1.2.3"));
        }

        [Test]
        public void MessagesAreTheThreeRequestedOutcomes()
        {
            Assert.AreEqual("محدّث", UpdateChecker.MessageUpToDate);
            Assert.AreEqual("يوجد إصدار جديد", UpdateChecker.MessageNewVersion);
            Assert.AreEqual("تعذر الاتصال", UpdateChecker.MessageFailed);

            var upToDate = UpdateChecker.Resolve(new VersionManifest { version = "1.0.0", versionCode = 100 }, 100, "1.0.0");
            Assert.AreEqual(UpdateState.UpToDate, upToDate.State);
            Assert.AreEqual(UpdateChecker.MessageUpToDate, upToDate.Message);

            var newer = UpdateChecker.Resolve(new VersionManifest { version = "1.0.1", versionCode = 101 }, 100, "1.0.0");
            Assert.AreEqual(UpdateState.NewVersion, newer.State);
            Assert.AreEqual(UpdateChecker.MessageNewVersion, newer.Message);

            var failed = UpdateChecker.Resolve(null, 100, "1.0.0");
            Assert.AreEqual(UpdateState.Failed, failed.State);
            Assert.AreEqual(UpdateChecker.MessageFailed, failed.Message);

            var empty = UpdateChecker.Resolve(new VersionManifest(), 100, "1.0.0");
            Assert.AreEqual(UpdateState.Failed, empty.State);
        }

        [Test]
        public void BuildInfoParsesAndBuildsThePublicUrls()
        {
            QadronixBuildInfo.Parse("branch=feature/wake-word-and-window-isolation\ncommit=8a17cb6\nreleasesRepo=HAY2029/Releases\n",
                out var branch, out var commit, out var repo);
            Assert.AreEqual("feature/wake-word-and-window-isolation", branch);
            Assert.AreEqual("8a17cb6", commit);
            Assert.AreEqual("HAY2029/Releases", repo);
            Assert.AreEqual("https://raw.githubusercontent.com/HAY2029/Releases/main/version.json",
                QadronixBuildInfo.ManifestUrl(repo));
            Assert.AreEqual("https://github.com/HAY2029/Releases/raw/main/Qadronix-SpecterOS.apk",
                QadronixBuildInfo.ApkUrl(repo));
            Assert.AreEqual("https://github.com/HAY2029/Releases", QadronixBuildInfo.PageUrl(repo));
            Assert.AreEqual(string.Empty, QadronixBuildInfo.ManifestUrl(""));
        }

        [Test]
        public void IosOpensTheDownloadPageAndAndroidOpensTheApk()
        {
            Assert.AreEqual("https://example.test/app.apk",
                UpdateChecker.ResolveDownloadUrl(false, "https://example.test/app.apk", "https://example.test/page"));
            Assert.AreEqual("https://example.test/page",
                UpdateChecker.ResolveDownloadUrl(true, "https://example.test/app.apk", "https://example.test/page"));
            Assert.AreEqual(string.Empty, UpdateChecker.ResolveDownloadUrl(true, "https://example.test/app.apk", ""));
        }
    }
}
