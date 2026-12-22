using CardboardXR.Demos;
using CardboardXR.UI;
using NUnit.Framework;
using UnityEditor;

namespace CardboardXR.Stereo.Tests
{
    // The app library: Web Mode, the Windows PC app and the Cyber Rush XR game are real catalog apps
    // with working icons, and Web Mode's URL rules work apart from Unity.
    public class AppLibraryAndGameTests
    {
        const string k_CatalogPath = "Assets/_Project/Demos/DemoCatalog.asset";

        static DemoCatalog LoadCatalog()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<DemoCatalog>(k_CatalogPath);
            Assert.IsNotNull(catalog, $"Missing {k_CatalogPath}");
            return catalog;
        }

        static DemoCatalog.Entry Find(DemoCatalog catalog, string id)
        {
            var index = catalog.IndexOf(id);
            return index >= 0 ? catalog.Demos[index] : null;
        }

        [Test]
        public void LibraryHasWebModeAndWindowsPcApps()
        {
            var catalog = LoadCatalog();
            var web = Find(catalog, "web-mode");
            Assert.IsNotNull(web, "Web Mode is not in the app library");
            Assert.AreEqual("وضع الويب", web.Title);
            Assert.IsTrue(M3Icons.Codepoints.ContainsKey(web.Icon), "Web Mode icon is not in M3Icons: " + web.Icon);
            Assert.AreEqual("Assets/_Project/Demos/WebMode/WebMode.unity", web.ScenePath);
            Assert.IsFalse(string.IsNullOrWhiteSpace(web.Tagline));

            var pc = Find(catalog, "remote-desktop");
            Assert.IsNotNull(pc, "The Windows PC app is not in the app library");
            Assert.AreEqual("الحاسوب / ويندوز", pc.Title);
            Assert.AreEqual("desktop_windows", pc.Icon);
            Assert.IsTrue(M3Icons.Codepoints.ContainsKey(pc.Icon));
            Assert.IsFalse(string.IsNullOrWhiteSpace(pc.Tagline));
            // Prominent: the Windows PC app is the first app in the library.
            Assert.AreEqual(0, catalog.IndexOf("remote-desktop"));
        }

        [Test]
        public void DiscoveryAnnouncementsNeedTheRightServiceAndPorts()
        {
            const string good = "{\"service\":\"qadronix-specter\",\"version\":1,\"name\":\"My PC\",\"host\":\"192.168.1.20\",\"port\":7890,\"controlPort\":7891}";
            Assert.IsTrue(DesktopDiscovery.TryParse(good, out var found));
            Assert.AreEqual("My PC", found.Name);
            Assert.AreEqual("192.168.1.20", found.Host);
            Assert.AreEqual(7890, found.Port);
            Assert.AreEqual(7891, found.ControlPort);

            Assert.IsTrue(DesktopDiscovery.TryParse(
                "{\"service\":\"qadronix-specter\",\"host\":\"10.0.0.5\",\"port\":7890,\"controlPort\":7891}", out var unnamed));
            Assert.AreEqual("Windows PC", unnamed.Name);

            Assert.IsFalse(DesktopDiscovery.TryParse("{\"service\":\"other\",\"host\":\"192.168.1.20\",\"port\":7890,\"controlPort\":7891}", out _));
            Assert.IsFalse(DesktopDiscovery.TryParse("{\"service\":\"qadronix-specter\",\"host\":\"\",\"port\":7890,\"controlPort\":7891}", out _));
            Assert.IsFalse(DesktopDiscovery.TryParse("{\"service\":\"qadronix-specter\",\"host\":\"192.168.1.20\",\"port\":0,\"controlPort\":7891}", out _));
            Assert.IsFalse(DesktopDiscovery.TryParse("{\"service\":\"qadronix-specter\",\"host\":\"192.168.1.20\",\"port\":7890,\"controlPort\":7890}", out _));
            Assert.IsFalse(DesktopDiscovery.TryParse("not json", out _));
            Assert.IsFalse(DesktopDiscovery.TryParse("", out _));
            Assert.IsFalse(DesktopDiscovery.TryParse(null, out _));
        }

        [Test]
        public void FavoritesAreSafePublicLinks()
        {
            Assert.GreaterOrEqual(WebModeUrls.Favorites.Length, 2);
            Assert.AreEqual("https://www.google.com", WebModeUrls.Favorites[0].Url);
            Assert.AreEqual("https://easyeda.com/editor", WebModeUrls.Favorites[1].Url);
            foreach (var favorite in WebModeUrls.Favorites)
            {
                Assert.IsTrue(WebModeUrls.IsValidHttpUrl(favorite.Url), favorite.Url);
                Assert.IsFalse(string.IsNullOrWhiteSpace(favorite.Title));
                Assert.IsTrue(M3Icons.Codepoints.ContainsKey(favorite.Icon), favorite.Icon);
            }
        }

        [Test]
        public void DirectLinksOpenAndTextSearches()
        {
            Assert.IsTrue(WebModeUrls.IsValidHttpUrl("https://easyeda.com/editor"));
            Assert.IsTrue(WebModeUrls.IsValidHttpUrl("http://192.168.1.18:8080/page"));
            Assert.IsFalse(WebModeUrls.IsValidHttpUrl("javascript:alert(1)"));
            Assert.IsFalse(WebModeUrls.IsValidHttpUrl("file:///etc/passwd"));
            Assert.IsFalse(WebModeUrls.IsValidHttpUrl("data:text/html,hi"));
            Assert.IsFalse(WebModeUrls.IsValidHttpUrl("https://easy eda.com"));
            Assert.IsFalse(WebModeUrls.IsValidHttpUrl("easyeda.com"));
            Assert.IsFalse(WebModeUrls.IsValidHttpUrl(""));
            Assert.IsFalse(WebModeUrls.IsValidHttpUrl(null));

            var direct = WebModeUrls.Resolve("https://easyeda.com/editor");
            Assert.AreEqual(("https://easyeda.com/editor", false, string.Empty), direct);

            var host = WebModeUrls.Resolve("easyeda.com/editor");
            Assert.AreEqual(("https://easyeda.com/editor", false, string.Empty), host);

            var search = WebModeUrls.Resolve("مدار كهربائي");
            Assert.IsTrue(search.isSearch);
            Assert.AreEqual("مدار كهربائي", search.query);
            Assert.IsTrue(search.url.StartsWith(WebModeUrls.SearchPrefix));

            var empty = WebModeUrls.Resolve("   ");
            Assert.AreEqual((WebModeUrls.SearchHome, false, string.Empty), empty);

            // An unknown scheme is searched, never opened.
            var script = WebModeUrls.Resolve("javascript:alert(1)");
            Assert.IsTrue(script.isSearch);
            Assert.IsFalse(script.url.StartsWith("javascript", System.StringComparison.OrdinalIgnoreCase));

            Assert.AreEqual("easyeda.com", WebModeUrls.DisplayHost("https://easyeda.com/editor"));
        }

        [Test]
        public void OpenOnPcSendsOnlyHttpLinks()
        {
            Assert.AreEqual("OPEN_URL https://easyeda.com/editor", WebModeUrls.OpenOnPcCommand("https://easyeda.com/editor"));
            Assert.IsNull(WebModeUrls.OpenOnPcCommand("file:///C:/Windows/system32"));
            Assert.IsNull(WebModeUrls.OpenOnPcCommand("javascript:alert(1)"));
            Assert.IsNull(WebModeUrls.OpenOnPcCommand(""));
            Assert.IsNull(WebModeUrls.OpenOnPcCommand(null));
        }
    }
}
