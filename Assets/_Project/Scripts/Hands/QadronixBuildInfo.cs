using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// The build's branch and commit, plus the public releases repository, read from a small
    /// Resources text file the editor build writes for that build only (StereoBuilder.InjectBuildInfo).
    /// Local editor runs and tests fall back to "local" and "dev".
    /// </summary>
    public static class QadronixBuildInfo
    {
        public const string ResourceName = "QadronixBuildInfo";
        public const string UnknownBranch = "local";
        public const string UnknownCommit = "dev";

        static bool s_Loaded;
        static string s_Branch;
        static string s_Commit;
        static string s_ReleasesRepo;

        public static string Branch
        {
            get
            {
                Load();
                return string.IsNullOrWhiteSpace(s_Branch) ? UnknownBranch : s_Branch;
            }
        }

        public static string Commit
        {
            get
            {
                Load();
                return string.IsNullOrWhiteSpace(s_Commit) ? UnknownCommit : s_Commit;
            }
        }

        public static string ReleasesRepo
        {
            get
            {
                Load();
                return string.IsNullOrWhiteSpace(s_ReleasesRepo) ? string.Empty : s_ReleasesRepo.Trim();
            }
        }

        public static string Version => Application.version;

        /// <summary>Forgets the loaded resource, so a test or a build can read it again.</summary>
        public static void Reload()
        {
            s_Loaded = false;
            s_Branch = null;
            s_Commit = null;
            s_ReleasesRepo = null;
            Load();
        }

        static void Load()
        {
            if (s_Loaded)
                return;
            s_Loaded = true;
            var asset = Resources.Load<TextAsset>(ResourceName);
            if (asset == null)
                return;
            Parse(asset.text, out s_Branch, out s_Commit, out s_ReleasesRepo);
        }

        /// <summary>Parses "key=value" lines: branch, commit and releasesRepo. Pure.</summary>
        public static void Parse(string content, out string branch, out string commit, out string releasesRepo)
        {
            branch = string.Empty;
            commit = string.Empty;
            releasesRepo = string.Empty;
            if (string.IsNullOrEmpty(content))
                return;
            var lines = content.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0)
                    continue;
                var split = line.IndexOf('=');
                if (split <= 0)
                    continue;
                var key = line.Substring(0, split).Trim();
                var value = line.Substring(split + 1).Trim();
                switch (key)
                {
                    case "branch":
                        branch = value;
                        break;
                    case "commit":
                        commit = value;
                        break;
                    case "releasesRepo":
                        releasesRepo = value;
                        break;
                }
            }
        }

        public static string ManifestUrl(string repo) =>
            string.IsNullOrWhiteSpace(repo)
                ? string.Empty
                : $"https://raw.githubusercontent.com/{repo.Trim()}/main/version.json";

        public static string ApkUrl(string repo) =>
            string.IsNullOrWhiteSpace(repo)
                ? string.Empty
                : $"https://github.com/{repo.Trim()}/raw/main/Qadronix-SpecterOS.apk";

        public static string PageUrl(string repo) =>
            string.IsNullOrWhiteSpace(repo) ? string.Empty : $"https://github.com/{repo.Trim()}";
    }
}
