package com.qadronix.specteros.tracking

import android.content.Context
import android.graphics.Bitmap
import com.google.mediapipe.framework.image.BitmapImageBuilder
import com.google.mediapipe.tasks.core.BaseOptions
import com.google.mediapipe.tasks.core.Delegate
import com.google.mediapipe.tasks.vision.core.RunningMode
import com.google.mediapipe.tasks.vision.handlandmarker.HandLandmarker
import com.google.mediapipe.tasks.vision.handlandmarker.HandLandmarkerResult
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.File
import java.nio.ByteBuffer
import kotlin.math.hypot

interface HandGestureListener {
    fun onPinch(x: Float, y: Float, isPressed: Boolean)
    fun onPinchHold(x: Float, y: Float, held: Boolean) = Unit
    fun onOpenPalm(x: Float, y: Float)
}

class HandTrackingProcessor(
    context: Context,
    private val listener: HandGestureListener,
    private val pinchThreshold: Float = 0.055f,
    private val palmHoldMillis: Long = 650L
) : AutoCloseable {
    private var pinchActive = false
    private var palmStartedAt = 0L
    private var palmSent = false
    private var lastTimestamp = 0L
    private var smoothedX = 0.5f
    private var smoothedY = 0.5f
    private var pinchHoldStartedAt = 0L
    private var pinchReleased = true

    private val landmarker: HandLandmarker? = runCatching {
        HandLandmarker.createFromOptions(
            context,
            HandLandmarker.HandLandmarkerOptions.builder()
            .setBaseOptions(createBaseOptions(context))
            .setRunningMode(RunningMode.LIVE_STREAM)
            .setNumHands(2)
            .setMinHandDetectionConfidence(0.55f)
            .setMinHandPresenceConfidence(0.5f)
            .setMinTrackingConfidence(0.5f)
            .setResultListener(::onResult)
            .setErrorListener { error -> android.util.Log.w("SpecterHandTracking", "MediaPipe error", error) }
            .build()
        )
    }.onFailure { android.util.Log.w("SpecterHandTracking", "Hand tracking unavailable", it) }.getOrNull()

    @Synchronized
    fun process(bitmap: Bitmap, timestampMillis: Long = System.currentTimeMillis()) {
        val tracker = landmarker ?: return
        val timestamp = maxOf(timestampMillis, lastTimestamp + 1)
        lastTimestamp = timestamp
        val image = BitmapImageBuilder(bitmap).build()
        tracker.detectAsync(image, timestamp)
    }

    private fun onResult(result: HandLandmarkerResult, input: com.google.mediapipe.framework.image.MPImage) {
        if (result.landmarks().isEmpty()) {
            if (pinchActive) listener.onPinch(0f, 0f, false)
            pinchActive = false
            palmStartedAt = 0L
            palmSent = false
            return
        }
        val points = result.landmarks().first()
        if (points.size < 21) return
        val thumb = points[4]
        val index = points[8]
        val pinchDistance = hypot(thumb.x() - index.x(), thumb.y() - index.y())
        val rawPinch = pinchDistance < pinchThreshold
        val pinchNow = if (!pinchActive) rawPinch && pinchDistance < pinchThreshold * 0.92f
            else rawPinch || pinchDistance < pinchThreshold * 1.12f
        val rawX = (thumb.x() + index.x()) * 0.5f
        val rawY = (thumb.y() + index.y()) * 0.5f
        val alpha = if (pinchNow) 0.38f else 0.24f
        smoothedX = smoothedX + alpha * (rawX - smoothedX)
        smoothedY = smoothedY + alpha * (rawY - smoothedY)
        val centerX = smoothedX
        val centerY = smoothedY
        if (pinchNow != pinchActive) listener.onPinch(centerX, centerY, pinchNow)
        pinchActive = pinchNow

        val nowPinch = System.currentTimeMillis()
        if (pinchNow) {
            if (pinchReleased) {
                pinchReleased = false
                pinchHoldStartedAt = nowPinch
            } else if (nowPinch - pinchHoldStartedAt >= 280L) {
                listener.onPinchHold(centerX, centerY, true)
            }
        } else {
            if (!pinchReleased) listener.onPinchHold(centerX, centerY, false)
            pinchReleased = true
            pinchHoldStartedAt = 0L
        }

        val wrist = points[0]
        val extendedTips = listOf(8, 12, 16, 20).count { tip ->
            distance(points[tip].x(), points[tip].y(), wrist.x(), wrist.y()) >
                distance(points[tip - 2].x(), points[tip - 2].y(), wrist.x(), wrist.y())
        }
        val openPalm = extendedTips >= 3 && !pinchNow
        val now = System.currentTimeMillis()
        if (openPalm) {
            if (palmStartedAt == 0L) palmStartedAt = now
            if (!palmSent && now - palmStartedAt >= palmHoldMillis) {
                listener.onOpenPalm(points[9].x(), points[9].y())
                palmSent = true
            }
        } else {
            palmStartedAt = 0L
            palmSent = false
        }
    }

    private fun distance(x1: Float, y1: Float, x2: Float, y2: Float): Float = hypot(x1 - x2, y1 - y2)

    private companion object {
        const val MODEL_URL = "https://storage.googleapis.com/mediapipe-models/hand_landmarker/hand_landmarker/float16/1/hand_landmarker.task"

        fun createBaseOptions(context: Context): BaseOptions {
            val modelFile = File(context.filesDir, "hand_landmarker.task")
            if (!modelFile.exists() || modelFile.length() < 1_000_000) {
                runCatching {
                    OkHttpClient().newCall(Request.Builder().url(MODEL_URL).build()).execute().use { response ->
                        check(response.isSuccessful)
                        modelFile.writeBytes(requireNotNull(response.body).bytes())
                    }
                }
            }
            val builder = BaseOptions.builder().setDelegate(Delegate.GPU)
            val assetModel = runCatching { context.assets.open("hand_landmarker.task").use { it.readBytes() } }.getOrNull()
            val cachedModel = if (modelFile.exists() && modelFile.length() >= 1_000_000) modelFile.readBytes() else null
            val model = assetModel?.takeIf { it.isNotEmpty() } ?: cachedModel
            if (model != null) {
                builder.setModelAssetBuffer(ByteBuffer.wrap(model))
            } else {
                builder.setModelAssetPath("hand_landmarker.task")
            }
            return builder.build()
        }
    }

    override fun close() {
        landmarker?.close()
    }
}