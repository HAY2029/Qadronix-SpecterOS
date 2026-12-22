using System;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Finds and stores the Groq API key. The order is: the GROQ_API_KEY environment variable, then the
    /// key saved on the device, then the serialized field on AICommandController, then the key a build
    /// wrote into Resources/GroqBuildKey.txt (when GROQ_API_KEY was set during the build).
    /// SECURITY: PlayerPrefs is NOT secure storage on Android. It is a plain-text SharedPreferences XML
    /// file inside the app's private data (and the registry on Windows desktop). Anyone with device or
    /// backup access can read it. Use it only for a personal or development key, clear it on shared
    /// devices, and never put a real key in the repository, the logs or the session log.
    /// </summary>
    public static class GroqKeyStore
    {
        public const string PrefsKey = "CardboardXR.GroqApiKey";
        public const string VerifiedPrefsKey = "CardboardXR.GroqVerified";
        public const string EnvironmentVariable = "GROQ_API_KEY";
        /// <summary>Resources asset name the build writes the key into; see StereoBuilder.InjectBuildKey.</summary>
        public const string BuildKeyResource = "GroqBuildKey";

        /// <summary>Resolves the key to use. Returns an empty string when no key is available.</summary>
        public static string ResolveKey(string serializedKey) =>
            ResolveKey(SafeEnvironmentValue(), PlayerPrefs.GetString(PrefsKey, string.Empty), serializedKey, LoadBuildKey());

        /// <summary>Pure resolution order, kept separate so EditMode tests need no PlayerPrefs or environment.</summary>
        public static string ResolveKey(string environmentKey, string savedKey, string serializedKey) =>
            ResolveKey(environmentKey, savedKey, serializedKey, string.Empty);

        /// <summary>Pure resolution order with the build-time key as the last fallback.</summary>
        public static string ResolveKey(string environmentKey, string savedKey, string serializedKey, string buildKey)
        {
            if (!string.IsNullOrWhiteSpace(environmentKey))
                return environmentKey.Trim();
            if (!string.IsNullOrWhiteSpace(savedKey))
                return savedKey.Trim();
            if (!string.IsNullOrWhiteSpace(serializedKey))
                return serializedKey.Trim();
            if (!string.IsNullOrWhiteSpace(buildKey))
                return buildKey.Trim();
            return string.Empty;
        }

        // The key written into Resources at build time is readable by anyone who unpacks the APK.
        static string LoadBuildKey()
        {
            var asset = Resources.Load<TextAsset>(BuildKeyResource);
            return asset != null ? asset.text : string.Empty;
        }

        /// <summary>True when the environment, the saved key or the serialized field gives a key.</summary>
        public static bool HasKey(string serializedKey) => !string.IsNullOrWhiteSpace(ResolveKey(serializedKey));

        /// <summary>True when a key is saved on the device in PlayerPrefs.</summary>
        public static bool HasStoredKey => !string.IsNullOrWhiteSpace(PlayerPrefs.GetString(PrefsKey, string.Empty));

        /// <summary>True after the Test Connection button succeeded with the current key; the welcome
        /// greeting shows on every launch while it is true. Never stores the key itself here.</summary>
        public static bool IsVerified => PlayerPrefs.GetInt(VerifiedPrefsKey, 0) == 1;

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

        /// <summary>Saves a trimmed key in PlayerPrefs. An empty or blank key clears the saved key.</summary>
        public static void Save(string key)
        {
            var value = key != null ? key.Trim() : string.Empty;
            if (string.IsNullOrEmpty(value))
            {
                Clear();
                return;
            }
            PlayerPrefs.SetString(PrefsKey, value);
            // A new key has not passed Test Connection yet.
            PlayerPrefs.DeleteKey(VerifiedPrefsKey);
            PlayerPrefs.Save();
        }

        public static void Clear()
        {
            PlayerPrefs.DeleteKey(PrefsKey);
            PlayerPrefs.DeleteKey(VerifiedPrefsKey);
            PlayerPrefs.Save();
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
