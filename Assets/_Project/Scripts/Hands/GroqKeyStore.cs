using System;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Resolves a user-supplied Groq API key from the environment, device settings or serialized configuration.
    /// Application build resources are deliberately never used as a key source.
    /// SECURITY: PlayerPrefs is NOT secure storage on Android. It is a plain-text SharedPreferences XML
    /// file inside the app's private data (and the registry on Windows desktop). Anyone with device or
    /// backup access can read it. Use it only for a personal or development key, clear it on shared
    /// devices, and never put a real key in the repository, the logs or the session log.
    /// </summary>
    public static class GroqKeyStore
    {
        static string s_SessionKey;
        static bool s_LegacyMigrationDone;
        public const string PrefsKey = "CardboardXR.GroqApiKey";
        public const string VerifiedPrefsKey = "CardboardXR.GroqVerified";
        public const string EnvironmentVariable = "GROQ_API_KEY";
        /// <summary>Build-time flag: true/1/yes means a public publish build, which must never embed the key.</summary>
        public const string PublishEnvironmentVariable = "CARDBOARDXR_PUBLISH";
        /// <summary>Legacy resource filename removed from build workspaces; no key is loaded from it.</summary>
        public const string BuildKeyResource = "GroqBuildKey";

        /// <summary>Where the active key comes from, for the settings status line only.</summary>
        public enum KeySource
        {
            None,
            Input,
        }

        /// <summary>Resolves where the active key comes from. The key itself is never returned.</summary>
        public static KeySource ResolveSource(string serializedKey)
        {
            MigrateLegacyKeyToMemory();
            return ResolveSource(SafeEnvironmentValue(), s_SessionKey, serializedKey, LoadBuildKey());
        }

        /// <summary>Pure source resolution. The buildKey parameter is ignored for compatibility.</summary>
        public static KeySource ResolveSource(string environmentKey, string savedKey, string serializedKey, string buildKey)
        {
            if (!string.IsNullOrWhiteSpace(environmentKey) || !string.IsNullOrWhiteSpace(savedKey) ||
                !string.IsNullOrWhiteSpace(serializedKey))
                return KeySource.Input;
            return KeySource.None;
        }

        /// <summary>The status shown in settings: set from user input, or not set.</summary>
        public static string StatusText(string serializedKey) => StatusText(ResolveSource(serializedKey));

        public static string StatusText(KeySource source) => source switch
        {
            KeySource.Input => "المفتاح مضبوط (من الإدخال)",
            _ => "غير مضبوط",
        };

        /// <summary>Resolves the key to use. Returns an empty string when no key is available.</summary>
        public static string ResolveKey(string serializedKey)
        {
            MigrateLegacyKeyToMemory();
            return ResolveKey(SafeEnvironmentValue(), s_SessionKey, serializedKey, LoadBuildKey());
        }

        /// <summary>Pure resolution order, kept separate so EditMode tests need no PlayerPrefs or environment.</summary>
        public static string ResolveKey(string environmentKey, string savedKey, string serializedKey) =>
            ResolveKey(environmentKey, savedKey, serializedKey, string.Empty);

        /// <summary>Pure resolution order; the legacy buildKey argument is ignored.</summary>
        public static string ResolveKey(string environmentKey, string savedKey, string serializedKey, string buildKey)
        {
            if (!string.IsNullOrWhiteSpace(environmentKey))
                return environmentKey.Trim();
            if (!string.IsNullOrWhiteSpace(savedKey))
                return savedKey.Trim();
            if (!string.IsNullOrWhiteSpace(serializedKey))
                return serializedKey.Trim();
            return string.Empty;
        }

        // Retained as an empty compatibility method for older callers; never loads build resources.
        static string LoadBuildKey()
        {
            // Never read a secret from Resources: assets in APK/IPA packages are extractable.
            return string.Empty;
        }

        /// <summary>Pure parse of the build publish flag. Anything except 1/true/yes is a demo build.</summary>
        public static bool IsPublishValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;
            var trimmed = value.Trim();
            return trimmed == "1" || string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "yes", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>No build may embed an API key. Users enter their own key at runtime.</summary>
        public static bool ShouldInjectBuildKey(bool publishBuild, string key) => false;

        /// <summary>True when the environment, the saved key or the serialized field gives a key.</summary>
        public static bool HasKey(string serializedKey) => !string.IsNullOrWhiteSpace(ResolveKey(serializedKey));

        /// <summary>True when a key is available in this app session. Keys are never persisted in PlayerPrefs.</summary>
        public static bool HasStoredKey
        {
            get
            {
                MigrateLegacyKeyToMemory();
                return !string.IsNullOrWhiteSpace(s_SessionKey);
            }
        }

        /// <summary>True after the Test Connection button succeeded with the current key; the welcome
        /// greeting shows on every launch while it is true. Never stores the key itself here.</summary>
        public static bool IsVerified => HasStoredKey && PlayerPrefs.GetInt(VerifiedPrefsKey, 0) == 1;

        public static void MarkVerified()
        {
            if (IsVerified)
                return;
            PlayerPrefs.SetInt(VerifiedPrefsKey, 1);
            PlayerPrefs.Save();
            Debug.Log("[Key] Groq connection verified");
        }

        public static void ClearVerified()
        {
            if (PlayerPrefs.GetInt(VerifiedPrefsKey, 0) == 0)
                return;
            PlayerPrefs.DeleteKey(VerifiedPrefsKey);
            PlayerPrefs.Save();
        }

        /// <summary>Keeps a trimmed key in memory only. It is cleared when the app process ends.</summary>
        public static void Save(string key)
        {
            MigrateLegacyKeyToMemory();
            var value = key != null ? key.Trim() : string.Empty;
            if (string.IsNullOrEmpty(value))
            {
                Clear();
                return;
            }
            s_SessionKey = value;
            // A new key has not passed Test Connection yet.
            PlayerPrefs.DeleteKey(VerifiedPrefsKey);
            PlayerPrefs.Save();
        }

        public static void Clear()
        {
            s_SessionKey = string.Empty;
            s_LegacyMigrationDone = true;
            PlayerPrefs.DeleteKey(PrefsKey);
            PlayerPrefs.DeleteKey(VerifiedPrefsKey);
            PlayerPrefs.Save();
        }

        // Migrate a legacy plain-text key into memory once, then remove the insecure persisted copy.
        // The key is intentionally not written back: after the next app restart, enter it again.
        static void MigrateLegacyKeyToMemory()
        {
            if (s_LegacyMigrationDone)
                return;
            s_LegacyMigrationDone = true;
            if (!PlayerPrefs.HasKey(PrefsKey))
                return;
            var legacy = PlayerPrefs.GetString(PrefsKey, string.Empty);
            PlayerPrefs.DeleteKey(PrefsKey);
            PlayerPrefs.Save();
            if (!string.IsNullOrWhiteSpace(legacy))
                s_SessionKey = legacy.Trim();
        }

        static string SafeEnvironmentValue()
        {
            try
            {
                return Environment.GetEnvironmentVariable(EnvironmentVariable);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
