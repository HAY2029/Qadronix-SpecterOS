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
import java.util.concurrent.TimeUnit
import kotlin.math.hypot
import kotlin.math.max

interface HandGestureListener {
    fun onHandPosition(x: Float, y: Float, handCount: Int) = Unit
    fun onTwoHandDistance(distance: Float) = Unit
    fun onPinch(x: Float, y: Float, isPressed: Boolean)
    fun onPinchHold(x: Float, y: Float, held: Boolean) = Unit
    fun onOpenPalm(x: Float, y: Float)
}

class HandTrackingProcessor(
    context: Context,
    private val listener: HandGestureListener,
    private val palmHoldMillis: Long = 1_000L
) : AutoCloseable {
    private var pinchActive = false
    private var palmStartedAt = 0L
    private var palmSent = false
    private var lastTimestamp = 0L
    private var pinchCandidate: Boolean? = null
    private var pinchCandidateAt = 0L
    private val xFilter = OneEuroFilter()
    private val yFilter = OneEuroFilter()
    private var pinchHoldStartedAt = 0L
    private var pinchReleased = true

    private val landmarker: HandLandmarker? = createLandmarker(context) { result, input -> onResult(result, input) }

    @Synchronized
    fun process(bitmap: Bitmap, timestampMillis: Long = System.currentTimeMillis()) {
        val tracker = landmarker ?: return
        val timestamp = maxOf(timestampMillis, lastTimestamp + 1)
        lastTimestamp = timestamp
        val image = BitmapImageBuilder(bitmap).build()
        tracker.detectAsync(image, timestamp)
    }

    private fun onResult(result: HandLandmarkerResult, input: com.google.mediapipe.framework.image.MPImage) {
        try {
            handleResult(result)
        } finally {
            input.close()
        }
    }

    private fun handleResult(result: HandLandmarkerResult) {
        if (result.landmarks().isEmpty()) {
            if (pinchActive) {
                listener.onPinch(0f, 0f, false)
                listener.onPinchHold(0f, 0f, false)
            }
            listener.onHandPosition(0f, 0f, 0)
            listener.onTwoHandDistance(0f)
            pinchActive = false
            pinchReleased = true
            pinchHoldStartedAt = 0L
            pinchCandidate = null
            palmStartedAt = 0L
            palmSent = false
            return
        }
        val points = result.landmarks().first()
        if (points.size < 21) return
        val hands = result.landmarks()
        val twoHandPinchDistance = if (hands.size > 1 && hands.all(::isPinching)) {
            hypot(hands[0][9].x() - hands[1][9].x(), hands[0][9].y() - hands[1][9].y())
        } else 0f
        listener.onTwoHandDistance(twoHandPinchDistance)
        val thumb = points[4]
        val index = points[8]
        val palmScale = max(0.04f, hypot(points[0].x() - points[9].x(), points[0].y() - points[9].y()))
        val normalizedPinch = hypot(thumb.x() - index.x(), thumb.y() - index.y()) / palmScale
        val pinchTarget = if (pinchActive) normalizedPinch < 0.44f else normalizedPinch < 0.32f
        val nowPinch = System.currentTimeMillis()
        if (pinchTarget != pinchActive) {
            if (pinchCandidate != pinchTarget) {
                pinchCandidate = pinchTarget
                pinchCandidateAt = nowPinch
            } else if (nowPinch - pinchCandidateAt >= 100L) {
                pinchActive = pinchTarget
                pinchCandidate = null
                listener.onPinch(
                    if (pinchActive) (thumb.x() + index.x()) * 0.5f else index.x(),
                    if (pinchActive) (thumb.y() + index.y()) * 0.5f else index.y(),
                    pinchActive
                )
            }
        } else {
            pinchCandidate = null
        }
        val timestamp = System.currentTimeMillis()
        val filteredIndexX = xFilter.filter(index.x(), timestamp).coerceIn(0f, 1f)
        val filteredIndexY = yFilter.filter(index.y(), timestamp).coerceIn(0f, 1f)
        val centerX = if (pinchActive) (thumb.x() + filteredIndexX) * 0.5f else filteredIndexX
        val centerY = if (pinchActive) (thumb.y() + filteredIndexY) * 0.5f else filteredIndexY
        listener.onHandPosition(centerX, centerY, result.landmarks().size)

        if (pinchActive) {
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
        val openPalm = extendedTips >= 3 && !pinchActive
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

    private fun isPinching(points: List<com.google.mediapipe.tasks.components.containers.NormalizedLandmark>): Boolean {
        if (points.size < 21) return false
        val palmScale = max(0.04f, distance(points[0].x(), points[0].y(), points[9].x(), points[9].y()))
        return distance(points[4].x(), points[4].y(), points[8].x(), points[8].y()) / palmScale < 0.44f
    }

    private class OneEuroFilter(
        private val minCutoff: Float = 1.2f,
        private val beta: Float = 0.035f,
        private val derivativeCutoff: Float = 1f
    ) {
        private var value = 0f
        private var derivative = 0f
        private var previousTime = 0L
        private var initialized = false

        fun filter(input: Float, timeMillis: Long): Float {
            if (!initialized) {
                initialized = true
                value = input
                previousTime = timeMillis
                return input
            }
            val delta = ((timeMillis - previousTime).coerceAtLeast(1L) / 1000f).coerceAtMost(0.2f)
            val rawDerivative = (input - value) / delta
            derivative += smoothingAlpha(delta, derivativeCutoff) * (rawDerivative - derivative)
            val cutoff = minCutoff + beta * kotlin.math.abs(derivative)
            value += smoothingAlpha(delta, cutoff) * (input - value)
            previousTime = timeMillis
            return value
        }

        private fun smoothingAlpha(delta: Float, cutoff: Float): Float {
            val tau = 1f / (2f * Math.PI.toFloat() * cutoff)
            return 1f / (1f + tau / delta)
        }
    }

    private companion object {
        const val MODEL_URL = "https://storage.googleapis.com/mediapipe-models/hand_landmarker/hand_landmarker/float16/1/hand_landmarker.task"

        fun createLandmarker(
            context: Context,
            resultCallback: (HandLandmarkerResult, com.google.mediapipe.framework.image.MPImage) -> Unit
        ): HandLandmarker? {
            for (delegate in listOf(Delegate.GPU, Delegate.CPU)) {
                val result = runCatching {
                    HandLandmarker.createFromOptions(
                        context,
                        HandLandmarker.HandLandmarkerOptions.builder()
                            .setBaseOptions(createBaseOptions(context, delegate))
                            .setRunningMode(RunningMode.LIVE_STREAM)
                            .setNumHands(2)
                            .setMinHandDetectionConfidence(0.55f)
                            .setMinHandPresenceConfidence(0.5f)
                            .setMinTrackingConfidence(0.5f)
                            .setResultListener { result, input -> resultCallback(result, input) }
                            .setErrorListener { error -> android.util.Log.w("SpecterHandTracking", "MediaPipe error", error) }
                            .build()
                    )
                }
                if (result.isSuccess) return result.getOrNull()
                android.util.Log.w("SpecterHandTracking", "$delegate hand tracking initialization failed", result.exceptionOrNull())
            }
            return null
        }

        fun createBaseOptions(context: Context, delegate: Delegate): BaseOptions {
            val modelFile = File(context.filesDir, "hand_landmarker.task")
            if (!modelFile.exists() || modelFile.length() < 1_000_000) {
                runCatching {
                    OkHttpClient.Builder()
                        .connectTimeout(5, TimeUnit.SECONDS)
                        .readTimeout(10, TimeUnit.SECONDS)
                        .callTimeout(15, TimeUnit.SECONDS)
                        .build()
                        .newCall(Request.Builder().url(MODEL_URL).build()).execute().use { response ->
                        check(response.isSuccessful)
                        modelFile.writeBytes(requireNotNull(response.body).bytes())
                    }
                }
            }
            val builder = BaseOptions.builder()
            val assetModel = runCatching { context.assets.open("hand_landmarker.task").use { it.readBytes() } }.getOrNull()
            val cachedModel = if (modelFile.exists() && modelFile.length() >= 1_000_000) modelFile.readBytes() else null
            val model = assetModel?.takeIf { it.isNotEmpty() } ?: cachedModel
            if (model != null) {
                builder.setModelAssetBuffer(ByteBuffer.wrap(model))
            } else {
                builder.setModelAssetPath("hand_landmarker.task")
            }
            return builder.setDelegate(delegate).build()
        }
    }

    override fun close() {
        landmarker?.close()
    }
}