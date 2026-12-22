using CardboardXR.Demos;
using CardboardXR.Hands;
using CardboardXR.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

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
        public void LibraryHasTheNewGameOnTheFirstPage()
        {
            var catalog = LoadCatalog();
            var game = Find(catalog, "cyber-rush");
            Assert.IsNotNull(game, "Qadronix Cyber Rush XR is not in the app library");
            Assert.AreEqual("Qadronix Cyber Rush XR", game.Title);
            Assert.AreEqual("bolt", game.Icon);
            Assert.IsTrue(M3Icons.Codepoints.ContainsKey(game.Icon));
            Assert.AreEqual("Assets/_Project/Demos/CyberRush/CyberRush.unity", game.ScenePath);
            Assert.IsFalse(string.IsNullOrWhiteSpace(game.Tagline));
            // The lobby is place 0, so the first catalog entry is place 1.
            var place = catalog.IndexOf("cyber-rush") + 1;
            Assert.AreEqual(0, AppLibrary.PageOf(place), "The game should be on the library's first page");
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

        // ---- Qadronix Cyber Rush XR rules --------------------------------------------------------

        [Test]
        public void ComboMultipliesScoreAtFourTenAndTwenty()
        {
            Assert.AreEqual(1, CyberRushRules.Multiplier(0));
            Assert.AreEqual(1, CyberRushRules.Multiplier(3));
            Assert.AreEqual(2, CyberRushRules.Multiplier(4));
            Assert.AreEqual(2, CyberRushRules.Multiplier(9));
            Assert.AreEqual(4, CyberRushRules.Multiplier(10));
            Assert.AreEqual(4, CyberRushRules.Multiplier(19));
            Assert.AreEqual(8, CyberRushRules.Multiplier(20));
            Assert.AreEqual(8, CyberRushRules.Multiplier(999));

            var session = new CyberRushSession(CyberRushDifficulty.Normal);
            // The multiplier applies to the combo before the hit: the first four hits score x1.
            for (var i = 0; i < 4; i++)
                Assert.AreEqual(100, session.Hit(CyberRushTargetKind.Drone));
            Assert.AreEqual(4, session.Combo);
            Assert.AreEqual(2, session.Multiplier);
            Assert.AreEqual(200, session.Hit(CyberRushTargetKind.Drone));
            Assert.AreEqual(600, session.Score);
            Assert.AreEqual(5, session.Kills);

            // A chain-reaction kill scores half, and still raises the combo.
            var chain = new CyberRushSession(CyberRushDifficulty.Normal);
            Assert.AreEqual(75, chain.Hit(CyberRushTargetKind.Explosive, chain: true));
            Assert.AreEqual(1, chain.Combo);
        }

        [Test]
        public void WavesGetHarderAndEndWithBosses()
        {
            Assert.IsFalse(CyberRushRules.IsBossWave(1, CyberRushDifficulty.Normal));
            Assert.IsFalse(CyberRushRules.IsBossWave(3, CyberRushDifficulty.Normal));
            Assert.IsTrue(CyberRushRules.IsBossWave(4, CyberRushDifficulty.Normal));
            Assert.IsTrue(CyberRushRules.IsBossWave(8, CyberRushDifficulty.Normal));
            Assert.IsTrue(CyberRushRules.IsBossWave(CyberRushRules.FinalWave, CyberRushDifficulty.Normal));
            Assert.IsTrue(CyberRushRules.IsBossWave(3, CyberRushDifficulty.Insane));
            Assert.IsFalse(CyberRushRules.IsBossWave(4, CyberRushDifficulty.Insane));
            Assert.IsTrue(CyberRushRules.IsBossWave(CyberRushRules.FinalWave, CyberRushDifficulty.Insane));

            Assert.Greater(CyberRushRules.TargetsInWave(5, CyberRushDifficulty.Normal), CyberRushRules.TargetsInWave(1, CyberRushDifficulty.Normal));
            Assert.Greater(CyberRushRules.TargetsInWave(1, CyberRushDifficulty.Insane), CyberRushRules.TargetsInWave(1, CyberRushDifficulty.Normal));
            Assert.Less(CyberRushRules.SpawnInterval(8, CyberRushDifficulty.Normal), CyberRushRules.SpawnInterval(1, CyberRushDifficulty.Normal));
            Assert.Less(CyberRushRules.SpawnInterval(1, CyberRushDifficulty.Insane), CyberRushRules.SpawnInterval(1, CyberRushDifficulty.Normal));
            Assert.Greater(CyberRushRules.Speed(CyberRushTargetKind.Drone, 5, CyberRushDifficulty.Normal), CyberRushRules.Speed(CyberRushTargetKind.Drone, 1, CyberRushDifficulty.Normal));
            Assert.Greater(CyberRushRules.Speed(CyberRushTargetKind.Drone, 1, CyberRushDifficulty.Insane), CyberRushRules.Speed(CyberRushTargetKind.Drone, 1, CyberRushDifficulty.Normal));
            Assert.Greater(CyberRushRules.Speed(CyberRushTargetKind.Drone, 1, CyberRushDifficulty.Normal), CyberRushRules.Speed(CyberRushTargetKind.Boss, 1, CyberRushDifficulty.Normal));

            Assert.AreEqual(CyberRushTargetKind.Drone, CyberRushRules.KindAt(1, 0));
            Assert.AreEqual(CyberRushTargetKind.Armored, CyberRushRules.KindAt(1, 4));
            Assert.AreEqual(CyberRushTargetKind.Drone, CyberRushRules.KindAt(2, 0));
            Assert.AreEqual(CyberRushTargetKind.Armored, CyberRushRules.KindAt(2, 2));
            Assert.AreEqual(CyberRushTargetKind.Explosive, CyberRushRules.KindAt(2, 3));
            Assert.AreEqual(CyberRushTargetKind.Drone, CyberRushRules.KindAt(1, 3));

            Assert.AreEqual(3, CyberRushRules.TargetHealth(CyberRushTargetKind.Armored, 1, CyberRushDifficulty.Normal));
            Assert.AreEqual(4, CyberRushRules.TargetHealth(CyberRushTargetKind.Armored, 1, CyberRushDifficulty.Insane));
            Assert.AreEqual(1, CyberRushRules.TargetHealth(CyberRushTargetKind.Explosive, 3, CyberRushDifficulty.Normal));
            Assert.Greater(CyberRushRules.BossHealth(8, CyberRushDifficulty.Normal), CyberRushRules.BossHealth(4, CyberRushDifficulty.Normal));
            Assert.Greater(CyberRushRules.BossHealth(4, CyberRushDifficulty.Insane), CyberRushRules.BossHealth(4, CyberRushDifficulty.Normal));
        }

        [Test]
        public void LeaksCostHealthAndDefeatEndsTheRun()
        {
            var session = new CyberRushSession(CyberRushDifficulty.Normal, best: 100);
            Assert.AreEqual(100, session.MaxHealth);
            Assert.AreEqual(100, session.Health);
            for (var i = 0; i < 3; i++)
                session.Hit(CyberRushTargetKind.Drone);
            Assert.AreEqual(300, session.Score);
            Assert.AreEqual(3, session.Combo);

            Assert.AreEqual(8, session.Leak(CyberRushTargetKind.Drone));
            Assert.AreEqual(92, session.Health);
            Assert.AreEqual(0, session.Combo, "A leak resets the combo");
            Assert.AreEqual(1, session.Misses);

            while (session.Outcome == CyberRushOutcome.Playing)
                session.Leak(CyberRushTargetKind.Drone);
            Assert.AreEqual(CyberRushOutcome.Defeat, session.Outcome);
            Assert.AreEqual(0, session.Health);
            Assert.IsTrue(session.NewBest);
            Assert.AreEqual(300, session.Best);
            Assert.AreEqual(0, session.Hit(CyberRushTargetKind.Drone), "No scoring after the run ends");
            Assert.AreEqual(0, session.Leak(CyberRushTargetKind.Drone));
            Assert.AreEqual(0, session.MaxHealth > 0 ? session.Health : 1);

            // Insane is harsher: less health and more damage.
            var insane = new CyberRushSession(CyberRushDifficulty.Insane);
            Assert.AreEqual(75, insane.MaxHealth);
            Assert.AreEqual(12, CyberRushRules.DamageToCore(CyberRushTargetKind.Drone, CyberRushDifficulty.Insane));
            Assert.AreEqual(45, CyberRushRules.DamageToCore(CyberRushTargetKind.Boss, CyberRushDifficulty.Insane));
        }

        [Test]
        public void ClearingTheFinalWaveWins()
        {
            var winner = new CyberRushSession(CyberRushDifficulty.Normal);
            for (var wave = 1; wave <= CyberRushRules.FinalWave; wave++)
            {
                Assert.AreEqual(wave, winner.Wave);
                Assert.IsTrue(winner.CompleteWave());
            }
            Assert.AreEqual(CyberRushOutcome.Victory, winner.Outcome);
            Assert.AreEqual(CyberRushRules.FinalWave, winner.Wave);
            Assert.IsFalse(winner.CompleteWave());
            Assert.AreEqual(0, winner.Hit(CyberRushTargetKind.Boss));
            Assert.IsFalse(winner.NewBest, "A score of zero is not a new best");
        }

        [Test]
        public void OverdriveFillsWithHitsAndSlowsTime()
        {
            var session = new CyberRushSession(CyberRushDifficulty.Insane);
            Assert.IsFalse(session.CanActivateOverdrive);
            Assert.IsFalse(session.ActivateOverdrive());
            for (var i = 0; i < 5; i++)
                session.Hit(CyberRushTargetKind.Drone);
            Assert.AreEqual(40f, session.Overdrive, 1e-3f);
            for (var i = 0; i < 8; i++)
                session.Hit(CyberRushTargetKind.Drone);
            Assert.AreEqual(CyberRushRules.OverdriveMax, session.Overdrive, 1e-3f, "The meter stops at full");
            Assert.IsTrue(session.CanActivateOverdrive);
            Assert.IsTrue(session.ActivateOverdrive());

            Assert.AreEqual(CyberRushRules.OverdriveTimeScale, CyberRushRules.TimeScale(overdriveActive: true, hitstop: false));
            Assert.AreEqual(CyberRushRules.HitstopTimeScale, CyberRushRules.TimeScale(overdriveActive: true, hitstop: true));
            Assert.AreEqual(1f, CyberRushRules.TimeScale(overdriveActive: false, hitstop: false));

            session.Tick(CyberRushRules.OverdriveSeconds / 2f);
            Assert.IsTrue(session.OverdriveActive);
            Assert.AreEqual(CyberRushRules.OverdriveMax / 2f, session.Overdrive, 1e-3f);

            // Points are doubled during Overdrive; a combo of 13 is x4.
            Assert.AreEqual(4, CyberRushRules.Multiplier(session.Combo));
            Assert.AreEqual(CyberRushRules.BasePoints(CyberRushTargetKind.Drone) * 4 * CyberRushRules.OverdriveScoreMultiplier,
                session.Hit(CyberRushTargetKind.Drone));

            session.Tick(CyberRushRules.OverdriveSeconds);
            Assert.IsFalse(session.OverdriveActive);
            Assert.AreEqual(0f, session.Overdrive, 1e-3f);

            // The meter fades slowly when it is not being used.
            var idle = new CyberRushSession(CyberRushDifficulty.Normal);
            idle.Hit(CyberRushTargetKind.Drone);
            Assert.AreEqual(8f, idle.Overdrive, 1e-3f);
            idle.Tick(1f);
            Assert.AreEqual(8f - CyberRushRules.OverdriveDecayPerSecond, idle.Overdrive, 1e-3f);
        }

        [Test]
        public void ExplosionsCatchNearbyTargetsOnly()
        {
            var origin = new Vector3(0f, 0f, 2f);
            var positions = new[]
            {
                origin,
                origin + new Vector3(0.5f, 0f, 0f),
                origin + new Vector3(1.2f, 0f, 0f),
                origin + new Vector3(2f, 0f, 0f),
            };
            var caught = CyberRushRules.ChainTargets(origin, positions, 0);
            CollectionAssert.AreEqual(new[] { 1, 2 }, caught);
            Assert.AreEqual(0, CyberRushRules.ChainTargets(origin, positions, 0, 0.4f).Count);
            Assert.AreEqual(0, CyberRushRules.ChainTargets(origin, null).Count);
            Assert.AreEqual(3, CyberRushRules.ChainTargets(origin, positions).Count, "With no source every target in range is caught");
        }
    }
}
