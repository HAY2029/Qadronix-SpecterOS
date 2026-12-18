package com.qadronix.specteros.voice

import android.content.Context
import android.media.AudioFormat
import android.media.AudioRecord
import android.media.MediaPlayer
import android.media.MediaRecorder
import android.speech.tts.TextToSpeech
import android.speech.tts.UtteranceProgressListener
import java.util.Locale
import androidx.core.content.ContextCompat
import com.qadronix.specteros.guard.SecureSettings
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.asRequestBody
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.UUID
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.Executors

sealed interface SpecterAction {
    data class OpenWindow(val appName: String, val position: String) : SpecterAction
    data class LaunchApp(val appName: String) : SpecterAction
    data class CloseWindow(val target: String) : SpecterAction
    data class SearchWeb(val query: String) : SpecterAction
    data class SetEnvironment(val mode: String) : SpecterAction
    data class AdjustIpd(val delta: Float) : SpecterAction
    data object RecenterWorkspace : SpecterAction
    data class SetBrightness(val value: Int) : SpecterAction
    data class SetViewMode(val mode: String) : SpecterAction
}

fun interface SpecterActionExecutor {
    suspend fun execute(action: SpecterAction): String
}

data class VoiceResponse(val transcript: String, val response: String, val actionResult: String?)

class SpecterVoiceEngine(
    private val context: Context,
    private val secureSettings: SecureSettings,
    private val actionExecutor: SpecterActionExecutor? = null
) {
    private val client = OkHttpClient.Builder()
        .connectTimeout(15, TimeUnit.SECONDS)
        .readTimeout(45, TimeUnit.SECONDS)
        .callTimeout(60, TimeUnit.SECONDS)
        .build()
    @Volatile var onStatusChanged: (String) -> Unit = {}
    private val interrupted = AtomicBoolean(false)
    private var tts: TextToSpeech? = null
    private var ttsReady = false
    private var fishPlayer: MediaPlayer? = null
    private var speakCallback: (() -> Unit)? = null
    private val speechExecutor = Executors.newSingleThreadExecutor()
    private var bargeThread: Thread? = null
    private val bargeRunning = AtomicBoolean(false)
    @Volatile private var cachedGroqKey: String? = null
    @Volatile private var cachedChatModels: List<String> = emptyList()
    @Volatile private var cachedChatModel: String? = null

    init {
        tts = TextToSpeech(context) { status ->
            if (status == TextToSpeech.SUCCESS) {
                ttsReady = true
                tts?.setPitch(0.92f)
                tts?.setLanguage(Locale.ENGLISH)
                tts?.setSpeechRate(1.05f)
                tts?.setOnUtteranceProgressListener(object : UtteranceProgressListener() {
                    override fun onStart(utteranceId: String?) = Unit
                    override fun onDone(utteranceId: String?) {
                        speakCallback?.invoke()
                        speakCallback = null
                        notifyStatus("Ready")
                    }
                    @Deprecated("Deprecated in Java")
                    override fun onError(utteranceId: String?) {
                        speakCallback?.invoke()
                        speakCallback = null
                        notifyStatus("Ready")
                    }
                })
            }
        }
    }

    private fun notifyStatus(status: String) {
        val activity = context as? android.app.Activity
        if (activity != null) activity.runOnUiThread { onStatusChanged(status) } else onStatusChanged(status)
    }

    fun stopSpeaking() {
        interrupted.set(true)
        runCatching { tts?.stop() }
        runCatching { fishPlayer?.stop() }
        runCatching { fishPlayer?.release() }
        fishPlayer = null
        notifyStatus("Ready")
    }

    fun speak(text: String, onComplete: () -> Unit = {}) {
        stopSpeaking()
        interrupted.set(false)
        notifyStatus("Speaking...")
        speakCallback = onComplete
        val locale = if (Regex("[\\u0600-\\u06FF]").containsMatchIn(text)) Locale("ar") else Locale.ENGLISH
        tts?.setLanguage(locale)
        val key = secureSettings.fishAudioApiKey
        if (key.isNotBlank()) {
            speechExecutor.execute {
                val audioFile = runCatching { fetchFishSpeech(key, text) }.getOrNull()
                if (audioFile != null && !interrupted.get()) {
                    (context as? android.app.Activity)?.runOnUiThread { playFishFile(audioFile) }
                } else {
                    audioFile?.delete()
                    (context as? android.app.Activity)?.runOnUiThread { speakLocally(text) }
                }
            }
        } else speakLocally(text)
    }

    suspend fun listenAndRespond(executor: SpecterActionExecutor? = actionExecutor): VoiceResponse = withContext(Dispatchers.IO) {
        if (ContextCompat.checkSelfPermission(context, android.Manifest.permission.RECORD_AUDIO) != android.content.pm.PackageManager.PERMISSION_GRANTED) {
            error("Microphone permission has not been granted")
        }
        stopBargeInMonitoring()
        stopSpeaking()
        try {
            notifyStatus("Listening...")
            val wav = recordVoiceCommand()
            notifyStatus("Thinking...")
            val transcript = transcribe(wav)
            val (response, actionResult) = requestAssistant(transcript, executor)
            VoiceResponse(transcript, response, actionResult)
        } catch (error: Exception) {
            notifyStatus(error.message ?: "Voice request failed")
            throw error
        }
    }

    suspend fun textAndRespond(text: String, executor: SpecterActionExecutor? = actionExecutor): VoiceResponse = withContext(Dispatchers.IO) {
        require(text.isNotBlank()) { "Enter a command first" }
        try {
            notifyStatus("Thinking...")
            val (response, actionResult) = requestAssistant(text.trim(), executor)
            VoiceResponse(text.trim(), response, actionResult)
        } catch (error: Exception) {
            notifyStatus(error.message ?: "Assistant request failed")
            throw error
        }
    }

    fun startBargeIn(onSpeechDetected: () -> Unit) {
        stopBargeInMonitoring()
        if (ContextCompat.checkSelfPermission(context, android.Manifest.permission.RECORD_AUDIO) != android.content.pm.PackageManager.PERMISSION_GRANTED) return
        bargeRunning.set(true)
        bargeThread = Thread {
            val sampleRate = 16_000
            val frameBytes = 640
            val minBuffer = AudioRecord.getMinBufferSize(sampleRate, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT)
            if (minBuffer <= 0) return@Thread
            val recorder = AudioRecord(MediaRecorder.AudioSource.VOICE_RECOGNITION, sampleRate, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT, maxOf(minBuffer, frameBytes * 4))
            val frame = ByteArray(frameBytes)
            var speechDetected = false
            try {
                recorder.startRecording()
                while (bargeRunning.get()) {
                    val read = recorder.read(frame, 0, frame.size, AudioRecord.READ_NON_BLOCKING)
                    if (read <= 0) {
                        Thread.sleep(10)
                        continue
                    }
                    if (rms(frame, read) > 900.0) {
                        bargeRunning.set(false)
                        stopSpeaking()
                        speechDetected = true
                        break
                    }
                }
            } catch (_: Exception) {
                bargeRunning.set(false)
            } finally {
                runCatching { recorder.stop() }
                recorder.release()
            }
            if (speechDetected) (context as? android.app.Activity)?.runOnUiThread(onSpeechDetected)
        }.apply { isDaemon = true; start() }
    }

    fun stopBargeInMonitoring() {
        bargeRunning.set(false)
        runCatching { bargeThread?.interrupt() }
        bargeThread = null
    }

    fun release() {
        stopBargeInMonitoring()
        stopSpeaking()
        tts?.shutdown()
        tts = null
        speechExecutor.shutdownNow()
    }

    private fun speakLocally(text: String) {
        if (!ttsReady) {
            speakCallback?.invoke()
            speakCallback = null
            notifyStatus("Ready")
            return
        }
        tts?.speak(text, TextToSpeech.QUEUE_FLUSH, null, UUID.randomUUID().toString())
    }

    private fun playFishFile(file: File) {
        fishPlayer?.release()
        fishPlayer = MediaPlayer().apply {
            setDataSource(file.absolutePath)
            setOnCompletionListener { player ->
                player.release()
                fishPlayer = null
                file.delete()
                speakCallback?.invoke()
                speakCallback = null
                notifyStatus("Ready")
            }
            setOnErrorListener { player, _, _ ->
                player.release()
                fishPlayer = null
                file.delete()
                speakCallback?.invoke()
                speakCallback = null
                notifyStatus("Ready")
                true
            }
            prepareAsync()
            setOnPreparedListener { it.start() }
        }
    }

    private fun fetchFishSpeech(key: String, text: String): File {
        val payload = JSONObject()
            .put("text", text)
            .put("reference_id", "")
            .put("format", "mp3")
            .toString()
        val request = Request.Builder()
            .url("https://api.fish.audio/v1/tts")
            .header("Authorization", "Bearer $key")
            .header("Content-Type", "application/json")
            .post(payload.toRequestBody("application/json".toMediaType()))
            .build()
        client.newCall(request).execute().use { response ->
            check(response.isSuccessful) { "Fish Audio request failed (${response.code})" }
            val bytes = requireNotNull(response.body).bytes()
            return File.createTempFile("specter-voice-", ".mp3", context.cacheDir).apply { writeBytes(bytes) }
        }
    }

    private fun recordVoiceCommand(): File {
        val sampleRate = 16_000
        val frameSamples = 320
        val frameBytes = frameSamples * 2
        val minBuffer = AudioRecord.getMinBufferSize(sampleRate, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT)
        require(minBuffer > 0) { "Microphone is unavailable" }
        val recorder = AudioRecord(
            MediaRecorder.AudioSource.VOICE_RECOGNITION,
            sampleRate,
            AudioFormat.CHANNEL_IN_MONO,
            AudioFormat.ENCODING_PCM_16BIT,
            maxOf(minBuffer, frameBytes * 4)
        )
        val pcm = ByteArrayOutputStream()
        val frame = ByteArray(frameBytes)
        var started = false
        var quietFrames = 0
        var frames = 0
        var noiseFloor = 180.0
        val silenceFrames = 32
        try {
            recorder.startRecording()
            while (frames < 750) {
                val count = recorder.read(frame, 0, frame.size)
                if (count <= 0) continue
                val level = rms(frame, count)
                if (!started) {
                    noiseFloor = noiseFloor * 0.96 + level * 0.04
                    if (level > maxOf(480.0, noiseFloor * 2.8)) started = true
                } else {
                    pcm.write(frame, 0, count)
                    quietFrames = if (level < maxOf(380.0, noiseFloor * 1.7)) quietFrames + 1 else 0
                    if (quietFrames >= silenceFrames && frames > 35) break
                }
                frames++
            }
        } finally {
            runCatching { recorder.stop() }
            recorder.release()
        }
        check(pcm.size() >= sampleRate / 5) { "No speech detected" }
        val wav = File.createTempFile("specter-capture-", ".wav", context.cacheDir)
        wav.writeBytes(wavBytes(pcm.toByteArray(), sampleRate))
        return wav
    }

    private fun transcribe(file: File): String {
        val key = secureSettings.groqApiKey
        require(key.isNotBlank()) { "Add a Groq API key in System Readiness to use voice commands" }
        val body = MultipartBody.Builder().setType(MultipartBody.FORM)
            .addFormDataPart("model", "whisper-large-v3-turbo")
            .addFormDataPart("response_format", "json")
            .addFormDataPart("file", "specter.wav", file.asRequestBody("audio/wav".toMediaType()))
            .build()
        val request = Request.Builder().url("https://api.groq.com/openai/v1/audio/transcriptions")
            .header("Authorization", "Bearer $key").post(body).build()
        return client.newCall(request).execute().use { response ->
            val payload = requireNotNull(response.body).string()
            check(response.isSuccessful) { "Groq transcription failed (${response.code}): $payload" }
            JSONObject(payload).getString("text").also { file.delete() }
        }
    }

    private suspend fun requestAssistant(transcript: String, executor: SpecterActionExecutor?): Pair<String, String?> {
        val selectedProvider = secureSettings.aiProvider
        val groqKey = secureSettings.groqApiKey
        val deepSeekKey = secureSettings.deepSeekApiKey
        val selectedKey = if (selectedProvider == "deepseek") deepSeekKey else groqKey
        val (provider, key) = when {
            selectedKey.startsWith(if (selectedProvider == "deepseek") "sk-" else "gsk_") -> selectedProvider to selectedKey
            groqKey.startsWith("gsk_") -> "groq" to groqKey
            deepSeekKey.startsWith("sk-") -> "deepseek" to deepSeekKey
            selectedProvider == "deepseek" -> "deepseek" to deepSeekKey
            else -> "groq" to groqKey
        }
        require(key.isNotBlank()) { "Add a ${provider.replaceFirstChar { it.uppercase() }} API key in Settings" }
        val tools = JSONArray().put(tool("open_window", "Open a built-in spatial window or an installed app by name", "{\"app_name\":{\"type\":\"string\"},\"position\":{\"type\":\"string\",\"enum\":[\"left\",\"center\",\"right\"]}}", listOf("app_name", "position")))
            .put(tool("launch_app", "Launch an installed phone app by its name", "{\"app_name\":{\"type\":\"string\"}}", listOf("app_name")))
            .put(tool("close_window", "Close a window or all windows", "{\"target\":{\"type\":\"string\"}}", listOf("target")))
            .put(tool("search_web", "Search the web", "{\"query\":{\"type\":\"string\"}}", listOf("query")))
            .put(tool("set_environment_mode", "Set the world preset", "{\"mode\":{\"type\":\"string\",\"enum\":[\"ar\",\"passthrough\",\"ar_passthrough\",\"nebula\",\"nebula_space\",\"cyber_grid\",\"zen_horizon\"]}}", listOf("mode")))
            .put(tool("adjust_ipd", "Adjust lens separation in millimetres", "{\"delta\":{\"type\":\"number\"}}", listOf("delta")))
            .put(tool("recenter_workspace", "Recenter all spatial windows", "{}", emptyList()))
            .put(tool("set_brightness", "Set screen brightness from 0 to 255", "{\"value\":{\"type\":\"integer\"}}", listOf("value")))
            .put(tool("set_view_mode", "Switch between handheld AR and stereo headset modes", "{\"mode\":{\"type\":\"string\",\"enum\":[\"handheld\",\"stereo\"]}}", listOf("mode")))
        val requestBody = JSONObject()
            .put("messages", JSONArray()
                .put(JSONObject().put("role", "system").put("content", "You are Specter, a concise spatial OS assistant. Use a tool when a device action is requested."))
                .put(JSONObject().put("role", "user").put("content", transcript)))
            .put("tools", tools)
            .put("tool_choice", "auto")
        val responseText = withContext(Dispatchers.IO) {
            fun send(model: String): Pair<Int, String> {
                val body = JSONObject(requestBody.toString()).put("model", model)
                    .toString()
                    .toRequestBody("application/json".toMediaType())
                val endpoint = if (provider == "deepseek") "https://api.deepseek.com/chat/completions" else "https://api.groq.com/openai/v1/chat/completions"
                val request = Request.Builder().url(endpoint)
                    .header("Authorization", "Bearer $key")
                    .post(body).build()
                return client.newCall(request).execute().use { response ->
                    response.code to (response.body?.string().orEmpty())
                }
            }

            if (provider == "groq" && (cachedGroqKey != key || cachedChatModels.isEmpty())) {
                cachedChatModels = discoverChatModels(key)
                cachedGroqKey = key
                cachedChatModel = cachedChatModels.first()
            }

            var model = if (provider == "deepseek") "deepseek-chat" else cachedChatModel ?: cachedChatModels.first()
            var result = send(model)
            if (provider == "groq" && result.first == 404) {
                cachedChatModel = null
                cachedChatModels = discoverChatModels(key)
                cachedGroqKey = key
                val alternatives = cachedChatModels.filterNot { it == model }.ifEmpty { cachedChatModels }
                for (candidate in alternatives) {
                    model = candidate
                    result = send(model)
                    if (result.first != 404) break
                }
                if (result.first == 404) {
                    error("Groq could not access any discovered chat model. Check the models enabled for this API key.")
                }
            }
            check(result.first in 200..299) { "$provider assistant request failed (${result.first}): ${result.second}" }
            cachedChatModel = model
            result.second
        }
        val message = JSONObject(responseText).getJSONArray("choices").getJSONObject(0).getJSONObject("message")
        val calls = message.optJSONArray("tool_calls")
        if (calls == null || calls.length() == 0) return message.optString("content", "I couldn't form a response.") to null
        val call = calls.getJSONObject(0).getJSONObject("function")
        val args = JSONObject(call.getString("arguments"))
        val action = parseAction(call.getString("name"), args)
        val actionResult = executor?.execute(action) ?: "Action is not connected to the active spatial shell"
        return message.optString("content").ifBlank { actionResult } to actionResult
    }

    private fun discoverChatModels(key: String): List<String> {
        val request = Request.Builder()
            .url("https://api.groq.com/openai/v1/models")
            .header("Authorization", "Bearer $key")
            .get()
            .build()
        val models = client.newCall(request).execute().use { response ->
            val payload = response.body?.string().orEmpty()
            check(response.isSuccessful) { "Groq model discovery failed (${response.code}): $payload" }
            val data = JSONObject(payload).optJSONArray("data") ?: JSONArray()
            (0 until data.length()).mapNotNull { index ->
                data.optJSONObject(index)?.optString("id")?.takeIf { it.isNotBlank() }
            }
        }.asSequence()
            .filterNot { model ->
                val id = model.lowercase(Locale.ROOT)
                id.contains("whisper") || id.contains("tts") || id.contains("guard")
            }
            .distinct()
            .sortedWith(compareBy<String> { chatModelPriority(it) }.thenBy { it.lowercase(Locale.ROOT) })
            .toList()
        check(models.isNotEmpty()) { "No active Groq chat models were found for this API key." }
        return models
    }

    private fun chatModelPriority(model: String): Int {
        val id = model.lowercase(Locale.ROOT)
        return when {
            "llama-4" in id -> 0
            "llama-3.3" in id -> 1
            "qwen" in id -> 2
            "deepseek" in id -> 3
            "llama-3.1-70b" in id -> 4
            "llama-3.1-8b-instant" in id -> 5
            else -> 6
        }
    }

    private fun parseAction(name: String, args: JSONObject): SpecterAction = when (name) {
        "open_window" -> SpecterAction.OpenWindow(args.getString("app_name"), args.getString("position"))
        "launch_app" -> SpecterAction.LaunchApp(args.getString("app_name"))
        "close_window" -> SpecterAction.CloseWindow(args.getString("target"))
        "search_web" -> SpecterAction.SearchWeb(args.getString("query"))
        "set_environment_mode" -> SpecterAction.SetEnvironment(args.getString("mode"))
        "adjust_ipd" -> SpecterAction.AdjustIpd(args.getDouble("delta").toFloat())
        "recenter_workspace" -> SpecterAction.RecenterWorkspace
        "set_brightness" -> SpecterAction.SetBrightness(args.getInt("value"))
        "set_view_mode" -> SpecterAction.SetViewMode(args.getString("mode"))
        else -> error("Unknown Specter action: $name")
    }

    private fun tool(name: String, description: String, properties: String, required: List<String>) = JSONObject()
        .put("type", "function")
        .put("function", JSONObject()
            .put("name", name)
            .put("description", description)
            .put("parameters", JSONObject()
                .put("type", "object")
                .put("properties", JSONObject(properties))
                .put("required", JSONArray(required))))

    private fun rms(bytes: ByteArray, length: Int): Double {
        val buffer = ByteBuffer.wrap(bytes, 0, length).order(ByteOrder.LITTLE_ENDIAN).asShortBuffer()
        var total = 0.0
        while (buffer.hasRemaining()) {
            val sample = buffer.get().toDouble()
            total += sample * sample
        }
        return kotlin.math.sqrt(total / maxOf(1, length / 2))
    }

    private fun wavBytes(pcm: ByteArray, sampleRate: Int): ByteArray {
        val header = ByteBuffer.allocate(44).order(ByteOrder.LITTLE_ENDIAN)
        header.put("RIFF".toByteArray()).putInt(36 + pcm.size).put("WAVE".toByteArray())
        header.put("fmt ".toByteArray()).putInt(16).putShort(1).putShort(1)
        header.putInt(sampleRate).putInt(sampleRate * 2).putShort(2).putShort(16)
        header.put("data".toByteArray()).putInt(pcm.size)
        return header.array() + pcm
    }
}
