package com.qadronix.specteros.guard

import android.content.Context
import androidx.security.crypto.EncryptedSharedPreferences
import androidx.security.crypto.MasterKey
import com.qadronix.specteros.config.SpecterConfig

class SecureSettings(context: Context) {
    private val preferences = EncryptedSharedPreferences.create(
        context,
        "specter_secure_settings",
        MasterKey.Builder(context).setKeyScheme(MasterKey.KeyScheme.AES256_GCM).build(),
        EncryptedSharedPreferences.PrefKeyEncryptionScheme.AES256_SIV,
        EncryptedSharedPreferences.PrefValueEncryptionScheme.AES256_GCM
    )

    init {
        if (preferences.getString(KEY_GROQ, "").orEmpty().isBlank() && SpecterConfig.DEFAULT_GROQ_API_KEY.isNotBlank()) {
            preferences.edit().putString(KEY_GROQ, SpecterConfig.DEFAULT_GROQ_API_KEY.trim()).apply()
        }
        if (preferences.getString(KEY_FISH, "").orEmpty().isBlank() && SpecterConfig.DEFAULT_FISH_AUDIO_KEY.isNotBlank()) {
            preferences.edit().putString(KEY_FISH, SpecterConfig.DEFAULT_FISH_AUDIO_KEY.trim()).apply()
        }
    }

    val hasGroqKey: Boolean
        get() = groqApiKey.isNotBlank()

    val hasAiKey: Boolean
        get() = groqApiKey.isNotBlank() || deepSeekApiKey.isNotBlank()

    var groqApiKey: String
        get() = preferences.getString(KEY_GROQ, "").orEmpty()
        set(value) { preferences.edit().putString(KEY_GROQ, value.trim()).apply() }

    var deepSeekApiKey: String
        get() = preferences.getString(KEY_DEEPSEEK, "").orEmpty()
        set(value) { preferences.edit().putString(KEY_DEEPSEEK, value.trim()).apply() }

    var aiProvider: String
        get() = preferences.getString(KEY_AI_PROVIDER, "groq").orEmpty()
        set(value) { preferences.edit().putString(KEY_AI_PROVIDER, value.lowercase().takeIf { it in setOf("groq", "deepseek") } ?: "groq").apply() }

    var worldEnvironment: String
        get() = preferences.getString(KEY_WORLD_ENVIRONMENT, WORLD_AR_PASSTHROUGH).orEmpty()
            .takeIf { it in WORLD_ENVIRONMENTS } ?: WORLD_AR_PASSTHROUGH
        set(value) {
            preferences.edit().putString(
                KEY_WORLD_ENVIRONMENT,
                value.uppercase().takeIf { it in WORLD_ENVIRONMENTS } ?: WORLD_AR_PASSTHROUGH
            ).apply()
        }

    var fishAudioApiKey: String
        get() = preferences.getString(KEY_FISH, "").orEmpty()
        set(value) { preferences.edit().putString(KEY_FISH, value.trim()).apply() }

    companion object {
        const val KEY_GROQ = "groq_api_key"
        const val KEY_DEEPSEEK = "deepseek_api_key"
        const val KEY_AI_PROVIDER = "ai_provider"
        const val KEY_FISH = "fish_audio_api_key"
        const val KEY_WORLD_ENVIRONMENT = "world_environment"
        const val WORLD_AR_PASSTHROUGH = "AR_PASSTHROUGH"
        val WORLD_ENVIRONMENTS = setOf(WORLD_AR_PASSTHROUGH, "NEBULA_SPACE", "CYBER_GRID", "ZEN_HORIZON")
    }
}