package com.qadronix.specteros.config

object SpecterConfig {
    // Keep credentials out of source control; enter them through System Readiness.
    const val DEFAULT_GROQ_API_KEY = ""       // Required for Whisper STT + Groq LLM OS control
    const val DEFAULT_FISH_AUDIO_KEY = ""     // Optional: leave empty to auto-use built-in Neural TTS
    const val AUTO_SKIP_GUARD_IF_READY = true // Automatically enter SpatialOS when permissions & keys are ready

    // Groq Model Configuration (Prevents HTTP 404 when a model is deprecated):
    const val DEFAULT_GROQ_CHAT_MODEL = "llama-3.1-8b-instant"
    val GROQ_FALLBACK_MODELS = listOf(
        "llama-3.1-8b-instant",
        "llama-3.3-70b-versatile",
        "qwen-qwq-32b",
        "gemma2-9b-it"
    )
    const val AUTO_DISCOVER_GROQ_MODEL = true // Automatically queries /openai/v1/models if default returns 404
}