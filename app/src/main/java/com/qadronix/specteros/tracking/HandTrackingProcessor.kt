package com.qadronix.specteros.tracking

import android.content.Context
import android.graphics.Bitmap
import com.qadronix.specteros.core.SpecterGestureEvent
import com.qadronix.specteros.core.SpecterRustCore
import com.google.mediapipe.framework.image.BitmapImageBuilder
import com.google.mediapipe.tasks.core.BaseOptions
import com.google.mediapipe.tasks.core.Delegate
import com.google.mediapipe.tasks.vision.core.RunningMode
import com.google.mediapipe.tasks.vision.handlandmarker.HandLandmarker
import com.google.mediapipe.tasks.vision.handlandmarker.HandLandmarkerResult
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.File
import java.io.IOException
import java.nio.ByteBuffer
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.TimeUnit
import kotlin.math.hypot
import kotlin.math.max

data class HandSkeletonPoint(val x: Float, val y: Float)

/** Maps normalized points in an ImageAnalysis buffer into PreviewView's FILL_CENTER viewport. */
data class HandScreenTransform(
    val imageWidth: Int,
    val imageHeight: Int,
    val rotationDegrees: Int,
    val viewWidth: Int,
    val viewHeight: Int
) {
    fun map(x: Float, y: Float): HandSkeletonPoint {
        if (!x.isFinite() || !y.isFinite()) {
            return HandSkeletonPoint(0.5f, 0.5f)
        }
        if (imageWidth <= 0 || imageHeight <= 0 || viewWidth <= 0 || viewHeight <= 0) {
            return HandSkeletonPoint(x, y)
        }

        var rotatedX = x
        var rotatedY = y
        val rotatedWidth: Float
        val rotatedHeight: Float
        when (((rotationDegrees % 360) + 360) % 360) {
            90 -> {
                rotatedX = 1f - y
                rotatedY = x
                rotatedWidth = imageHeight.toFloat()
                rotatedHeight = imageWidth.toFloat()
            }
            180 -> {
                rotatedX = 1f - x
                rotatedY = 1f - y
                rotatedWidth = imageWidth.toFloat()
                rotatedHeight = imageHeight.toFloat()
            }
            270 -> {
                rotatedX = y
                rotatedY = 1f - x
                rotatedWidth = imageHeight.toFloat()
                rotatedHeight = imageWidth.toFloat()
            }
            else -> {
                rotatedWidth = imageWidth.toFloat()
                rotatedHeight = imageHeight.toFloat()
            }
        }
        val scale = max(viewWidth / rotatedWidth, viewHeight / rotatedHeight)
        val renderedWidth = rotatedWidth * scale
        val renderedHeight = rotatedHeight * scale
        val screenX = rotatedX * renderedWidth - (renderedWidth - viewWidth) * 0.5f
        val screenY = rotatedY * renderedHeight - (renderedHeight - viewHeight) * 0.5f
        return HandSkeletonPoint(screenX / viewWidth, screenY / viewHeight)
    }
}

interface HandGestureListener {
    fun onHandPosition(x: Float, y: Float, handCount: Int) = Unit
    fun onTwoHandDistance(distance: Float) = Unit
    fun onPinch(x: Float, y: Float, isPressed: Boolean)
    fun onPinchHold(x: Float, y: Float, held: Boolean) = Unit
    fun onOpenPalm(x: Float, y: Float)
    fun onHandSkeleton(points: List<HandSkeletonPoint>, isPinching: Boolean) = Unit
}

class HandTrackingProcessor(
    context: Context,
    private val listener: HandGestureListener,
    private val palmHoldMillis: Long = 1_000L
) : AutoCloseable {
    private var palmStartedAt = 0L
    private var palmSent = false
    private var lastTimestamp = 0L
    private var reportedPinchActive = false
    private val frameTransforms = ConcurrentHashMap<Long, HandScreenTransform>()

    private val landmarker: HandLandmarker? = createLandmarker(context) { result, input -> onResult(result, input) }

    @Synchronized
    fun process(
        bitmap: Bitmap,
        timestampMillis: Long = System.currentTimeMillis(),
        screenTransform: HandScreenTransform? = null
    ) {
        val tracker = landmarker ?: return
        val timestamp = maxOf(timestampMillis, lastTimestamp + 1)
        lastTimestamp = timestamp
        val image = BitmapImageBuilder(bitmap).build()
        if (screenTransform != null) {
            frameTransforms[timestamp] = screenTransform
            if (frameTransforms.size > 8) frameTransforms.keys.minOrNull()?.let(frameTransforms::remove)
        }
        try {
            tracker.detectAsync(image, timestamp)
        } catch (error: Exception) {
            frameTransforms.remove(timestamp)
            image.close()
            throw error
        }
    }

    private fun onResult(result: HandLandmarkerResult, input: com.google.mediapipe.framework.image.MPImage) {
        try {
            handleResult(result, frameTransforms.remove(result.timestampMs()))
        } finally {
            input.close()
        }
    }

    private fun handleResult(result: HandLandmarkerResult, screenTransform: HandScreenTransform?) {
        if (result.landmarks().isEmpty()) {
            listener.onPinch(0f, 0f, false)
            reportedPinchActive = false
            listener.onPinchHold(0f, 0f, false)
            listener.onHandPosition(0f, 0f, 0)
            listener.onHandSkeleton(emptyList(), false)
            listener.onTwoHandDistance(0f)
            SpecterRustCore.resetGesture()
            palmStartedAt = 0L
            palmSent = false
            return
        }
        val points = result.landmarks().first()
        if (points.size < 21) return
        val hands = result.landmarks()
        val twoHandPinchDistance = if (hands.size > 1 && hands.all { it.isPinchingInRust() }) {
            hypot(hands[0][9].x() - hands[1][9].x(), hands[0][9].y() - hands[1][9].y())
        } else 0f
        listener.onTwoHandDistance(twoHandPinchDistance)
        val thumb = points[4]
        val index = points[8]
        val palmScale = palmScale(points)
        // Gesture timers must use a monotonic clock; wall-clock adjustments can
        // otherwise make pinch debounce and hold durations jump backwards.
        val now = android.os.SystemClock.elapsedRealtime()
        val handState = SpecterRustCore.processHand(
            thumb.x(),
            thumb.y(),
            index.x(),
            index.y(),
            palmScale,
            now
        )
        val cursor = screenTransform?.map(handState.cursor.x, handState.cursor.y)
            ?: HandSkeletonPoint(handState.cursor.x, handState.cursor.y)
        val centerX = cursor.x
        val centerY = cursor.y
        if (handState.event == SpecterGestureEvent.PINCH_TAP) {
            reportedPinchActive = true
            listener.onPinch(centerX, centerY, true)
        } else if (handState.event == SpecterGestureEvent.RELEASE || (!handState.isPinching && reportedPinchActive)) {
            reportedPinchActive = false
            val releaseCursor = screenTransform?.map(index.x(), index.y())
                ?: HandSkeletonPoint(index.x(), index.y())
            listener.onPinch(releaseCursor.x, releaseCursor.y, false)
        }
        listener.onHandSkeleton(points.map { landmark ->
            screenTransform?.map(landmark.x(), landmark.y())
                ?: HandSkeletonPoint(landmark.x(), landmark.y())
        }, handState.isPinching)
        listener.onHandPosition(centerX, centerY, result.landmarks().size)
        val held = handState.event == SpecterGestureEvent.DRAG || handState.event == SpecterGestureEvent.SCROLL
        listener.onPinchHold(centerX, centerY, handState.isPinching && held)

        val wrist = points[0]
        val extendedTips = listOf(8, 12, 16, 20).count { tip ->
            distance(points[tip].x(), points[tip].y(), wrist.x(), wrist.y()) >
                distance(points[tip - 2].x(), points[tip - 2].y(), wrist.x(), wrist.y())
        }
        val openPalm = extendedTips >= 3 && !handState.isPinching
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

    private fun palmScale(points: List<com.google.mediapipe.tasks.components.containers.NormalizedLandmark>): Float =
        max(0.04f, distance(points[0].x(), points[0].y(), points[9].x(), points[9].y()))

    private fun List<com.google.mediapipe.tasks.components.containers.NormalizedLandmark>.isPinchingInRust(): Boolean {
        if (size < 21) return false
        val thumb = this[4]
        val index = this[8]
        return SpecterRustCore.isPinching(
            thumb.x(),
            thumb.y(),
            index.x(),
            index.y(),
            palmScale(this)
        )
    }

    private companion object {
        private const val TAG = "SpecterHandTracking"
        private const val MIN_MODEL_BYTES = 1_000_000L
        const val MODEL_URL = "https://storage.googleapis.com/mediapipe-models/hand_landmarker/hand_landmarker/float16/1/hand_landmarker.task"
        private val httpClient by lazy {
            OkHttpClient.Builder()
                .connectTimeout(5, TimeUnit.SECONDS)
                .readTimeout(10, TimeUnit.SECONDS)
                .callTimeout(15, TimeUnit.SECONDS)
                .build()
        }

        fun createLandmarker(
            context: Context,
            resultCallback: (HandLandmarkerResult, com.google.mediapipe.framework.image.MPImage) -> Unit
        ): HandLandmarker? {
            val model = loadModel(context) ?: run {
                android.util.Log.e(TAG, "Hand tracking disabled: model is unavailable in assets, cache, and network download")
                return null
            }
            for (delegate in listOf(Delegate.GPU, Delegate.CPU)) {
                try {
                    HandLandmarker.createFromOptions(
                        context,
                        HandLandmarker.HandLandmarkerOptions.builder()
                            .setBaseOptions(createBaseOptions(model, delegate))
                            .setRunningMode(RunningMode.LIVE_STREAM)
                            .setNumHands(2)
                            .setMinHandDetectionConfidence(0.55f)
                            .setMinHandPresenceConfidence(0.5f)
                            .setMinTrackingConfidence(0.5f)
                            .setResultListener { result, input -> resultCallback(result, input) }
                            .setErrorListener { error -> android.util.Log.w(TAG, "MediaPipe error", error) }
                            .build()
                    )
                        .let { return it }
                } catch (error: Exception) {
                    android.util.Log.w(TAG, "$delegate hand tracking initialization failed", error)
                }
            }
            android.util.Log.e(TAG, "Hand tracking disabled: MediaPipe initialization failed for GPU and CPU")
            return null
        }

        private fun createBaseOptions(model: ByteArray, delegate: Delegate): BaseOptions =
            BaseOptions.builder()
                .setModelAssetBuffer(ByteBuffer.wrap(model))
                .setDelegate(delegate)
                .build()

        private fun loadModel(context: Context): ByteArray? {
            val assetModel = try {
                context.assets.open("hand_landmarker.task").use { it.readBytes() }
            } catch (error: IOException) {
                android.util.Log.i(TAG, "Bundled hand-landmarker model is unavailable; checking the device cache", error)
                null
            }
            assetModel?.takeIf { it.size >= MIN_MODEL_BYTES }?.let { return it }
            if (assetModel != null) {
                android.util.Log.w(TAG, "Ignoring undersized bundled hand-landmarker model (${assetModel.size} bytes)")
            }

            val modelFile = File(context.filesDir, "hand_landmarker.task")
            if (modelFile.isFile && modelFile.length() >= MIN_MODEL_BYTES) {
                val cachedModel = try {
                    modelFile.readBytes()
                } catch (error: IOException) {
                    android.util.Log.w(TAG, "Unable to read cached hand-landmarker model", error)
                    null
                }
                cachedModel?.let { return it }
            }
            if (modelFile.exists() && !modelFile.delete()) {
                android.util.Log.w(TAG, "Could not remove invalid cached hand-landmarker model")
            }

            val temporaryFile = File(context.filesDir, "hand_landmarker.task.download")
            return try {
                httpClient.newCall(Request.Builder().url(MODEL_URL).build()).execute().use { response ->
                    if (!response.isSuccessful) {
                        throw IOException("Model download returned HTTP ${response.code}")
                    }
                    val bytes = requireNotNull(response.body) { "Model download returned an empty response body" }.bytes()
                    if (bytes.size < MIN_MODEL_BYTES) {
                        throw IOException("Downloaded model is too small (${bytes.size} bytes)")
                    }
                    temporaryFile.writeBytes(bytes)
                    if (!temporaryFile.renameTo(modelFile)) {
                        throw IOException("Could not move downloaded model into the device cache")
                    }
                    android.util.Log.i(TAG, "Downloaded and cached hand-landmarker model (${bytes.size} bytes)")
                    bytes
                }
            } catch (error: Exception) {
                temporaryFile.delete()
                android.util.Log.e(TAG, "Hand-landmarker download failed; hand tracking will remain disabled", error)
                null
            }
        }
    }

    @Synchronized
    override fun close() {
        landmarker?.close()
        frameTransforms.clear()
        SpecterRustCore.reset()
    }
}
