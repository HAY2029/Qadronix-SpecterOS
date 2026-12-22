using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace CardboardXR.Hands
{
    /// <summary>The public version.json published with each APK in the releases repository.</summary>
    [Serializable]
    public class VersionManifest
    {
        public string version;
        public int versionCode;
        public string branch;
        public string commit;
        public string apkUrl;
        public string pageUrl;
        public string publishedAt;
    }

    public enum UpdateState
    {
        UpToDate,
        NewVersion,
        Failed,
    }

    public struct UpdateResult
    {
        public UpdateState State;
        public VersionManifest Manifest;
        public string Message;
        public int LatestVersionCode;
    }

    /// <summary>
    /// Checks the public releases repository's version.json for a newer build. The app holds no
    /// publishing token and no Groq key: it only reads that public file and opens the APK link in
    /// the browser. Pure helpers are tested in EditMode; CheckAsync does the network request.
    /// </summary>
    public static class UpdateChecker
    {
        /// <summary>Used when the build did not record a releases repository.</summary>
        public const string DefaultReleasesRepo = "HAY2029/Qadronix-SpecterOS-Releases";
        public const string ManifestFileName = "version.json";

        public const string MessageIdle = "اضغط للتحقق";
        public const string MessageChecking = "جارٍ التحقق...";
        public const string MessageUpToDate = "محدّث";
        public const string MessageNewVersion = "يوجد إصدار جديد";
        public const string MessageFailed = "تعذر الاتصال";

        public static string ReleasesRepo =>
            string.IsNullOrWhiteSpace(QadronixBuildInfo.ReleasesRepo)
                ? DefaultReleasesRepo
                : QadronixBuildInfo.ReleasesRepo.Trim();

        public static string ManifestUrl => QadronixBuildInfo.ManifestUrl(ReleasesRepo);
        public static string DefaultApkUrl => QadronixBuildInfo.ApkUrl(ReleasesRepo);
        public static string DefaultPageUrl => QadronixBuildInfo.PageUrl(ReleasesRepo);
        public static string CurrentVersion => Application.version;

        public static int CurrentVersionCode()
        {
            var code = PlatformVersionCode();
            if (code > 0)
                return code;
            var parsed = ParseVersionCode(CurrentVersion);
            return parsed > 0 ? parsed : 0;
        }

        /// <summary>major.minor.patch to 10203-style code, matching StereoBuilder.ApplyRelease. -1 if invalid. Pure.</summary>
        public static int ParseVersionCode(string version)
        {
            if (string.IsNullOrWhiteSpace(version))
                return -1;
            var parts = version.Trim().Split('.');
            if (parts.Length < 1 || parts.Length > 3)
                return -1;
            var numbers = new int[3];
            for (var i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i], out numbers[i]) || numbers[i] < 0)
                    return -1;
            }
            if (numbers[1] > 99 || numbers[2] > 99)
                return -1;
            return numbers[0] * 10000 + numbers[1] * 100 + numbers[2];
        }

        /// <summary>True when the published build is newer, by versionCode first and version name second. Pure.</summary>
        public static bool IsNewer(int currentCode, string currentVersion, int latestCode, string latestVersion)
        {
            if (latestCode > 0 && currentCode > 0)
                return latestCode > currentCode;
            var current = ParseVersionCode(currentVersion);
            var latest = ParseVersionCode(latestVersion);
            if (latest > 0 && current > 0)
                return latest > current;
            return false;
        }

        /// <summary>Turns a manifest into the card's state and Arabic message. Pure.</summary>
        public static UpdateResult Resolve(VersionManifest manifest, int currentCode, string currentVersion)
        {
            if (manifest == null || (string.IsNullOrWhiteSpace(manifest.version) && manifest.versionCode <= 0))
            {
                return new UpdateResult
                {
                    State = UpdateState.Failed,
                    Message = MessageFailed,
                    LatestVersionCode = 0,
                };
            }
            var latestCode = manifest.versionCode > 0 ? manifest.versionCode : ParseVersionCode(manifest.version);
            var newer = IsNewer(currentCode, currentVersion, manifest.versionCode, manifest.version);
            return new UpdateResult
            {
                State = newer ? UpdateState.NewVersion : UpdateState.UpToDate,
                Manifest = manifest,
                Message = newer ? MessageNewVersion : MessageUpToDate,
                LatestVersionCode = latestCode,
            };
        }

        /// <summary>Where the Download button goes: the APK on Android, the download page on iOS. Pure.</summary>
        public static string ResolveDownloadUrl(bool isIos, string apkUrl, string pageUrl)
        {
            if (isIos)
                return string.IsNullOrWhiteSpace(pageUrl) ? string.Empty : pageUrl;
            return string.IsNullOrWhiteSpace(apkUrl) ? string.Empty : apkUrl;
        }

        /// <summary>Reads version.json and compares it with this build. Never logs or shows a token.</summary>
        public static async Task<UpdateResult> CheckAsync(string manifestUrl = null, int currentVersionCode = -1,
            string currentVersion = null)
        {
            var url = string.IsNullOrWhiteSpace(manifestUrl) ? ManifestUrl : manifestUrl;
            if (string.IsNullOrWhiteSpace(url))
                return Failed();
            var currentCode = currentVersionCode >= 0 ? currentVersionCode : CurrentVersionCode();
            var version = currentVersion ?? CurrentVersion;
            try
            {
                using var request = UnityWebRequest.Get(url);
                request.timeout = 10;
                request.SetRequestHeader("Cache-Control", "no-cache");
                await request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[Update] Check failed ({request.responseCode})");
                    return Failed();
                }
                var manifest = JsonUtility.FromJson<VersionManifest>(request.downloadHandler.text);
                var result = Resolve(manifest, currentCode, version);
                Debug.Log($"[Update] {result.Message}");
                return result;
            }
            catch (Exception)
            {
                Debug.LogWarning("[Update] Check error");
                return Failed();
            }
        }

        static UpdateResult Failed() => new()
        {
            State = UpdateState.Failed,
            Message = MessageFailed,
            LatestVersionCode = 0,
        };

        static int PlatformVersionCode()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var manager = activity.Call<AndroidJavaObject>("getPackageManager");
                var packageName = activity.Call<string>("getPackageName");
                using var info = manager.Call<AndroidJavaObject>("getPackageInfo", packageName, 0);
                return info.Get<int>("versionCode");
            }
            catch (Exception)
            {
                return -1;
            }
#else
            return -1;
#endif
        }
    }
}
