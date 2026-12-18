package com.qadronix.specteros.core

import kotlin.math.roundToInt

enum class SpecterGestureEvent { HOVER, PINCH_TAP, DRAG, SCROLL, RELEASE }

data class SpecterPoint(val x: Float, val y: Float)

data class SpecterHandState(
    val cursor: SpecterPoint,
    val event: SpecterGestureEvent,
    val isPinching: Boolean
)

object SpecterRustCore {
    private var nativeFallbackLogged = false

    @Volatile
    private var nativeAvailable = try {
        System.loadLibrary("specter_core")
        true
    } catch (error: UnsatisfiedLinkError) {
        logNativeUnavailable(error)
        false
    } catch (error: SecurityException) {
        logNativeUnavailable(error)
        false
    }

    val isNativeAvailable: Boolean
        get() = nativeAvailable

    private var fallbackYaw = 0f
    private var fallbackPitch = 0f
    private var fallbackRotationReady = false
    private var fallbackTargetFps = 60f
    private var fallbackThermalUpdatedAt = 0L

    @Synchronized
    fun reset() {
        fallbackYaw = 0f
        fallbackPitch = 0f
        fallbackRotationReady = false
        fallbackTargetFps = 60f
        fallbackThermalUpdatedAt = 0L
        if (nativeAvailable) runCatching { nativeReset() }.onFailure { disableNative(it) }
    }

    @Synchronized
    fun resetGesture() {
        if (nativeAvailable) {
            try {
                nativeResetGesture()
            } catch (error: UnsatisfiedLinkError) {
                disableNative(error)
            }
        }
    }

    @Synchronized
    fun processHand(
        thumbX: Float,
        thumbY: Float,
        indexX: Float,
        indexY: Float,
        palmScale: Float,
        timestampMillis: Long,
        holdMillis: Long = 280L
    ): SpecterHandState {
        if (!nativeAvailable) return neutralHandState(indexX, indexY)
        val values = try {
            nativeProcessHand(thumbX, thumbY, indexX, indexY, palmScale, timestampMillis, holdMillis)
        } catch (error: UnsatisfiedLinkError) {
            disableNative(error)
            return neutralHandState(indexX, indexY)
        }
        require(values.size >= 4) { "Rust gesture core returned an incomplete hand state" }
        val event = when (values[2].toInt()) {
            0 -> SpecterGestureEvent.HOVER
            1 -> SpecterGestureEvent.PINCH_TAP
            2 -> SpecterGestureEvent.DRAG
            3 -> SpecterGestureEvent.SCROLL
            4 -> SpecterGestureEvent.RELEASE
            else -> error("Rust gesture core returned an unknown gesture event")
        }
        return SpecterHandState(
            cursor = SpecterPoint(values[0], values[1]),
            event = event,
            isPinching = values[3] >= 0.5f
        )
    }

    @Synchronized
    fun isPinching(thumbX: Float, thumbY: Float, indexX: Float, indexY: Float, palmScale: Float): Boolean {
        if (!nativeAvailable) {
            logNativeUnavailable()
            return false
        }
        return try {
            nativeIsPinching(thumbX, thumbY, indexX, indexY, palmScale) != 0
        } catch (error: UnsatisfiedLinkError) {
            disableNative(error)
            false
        }
    }

    @Synchronized
    fun smoothRotation(yawDelta: Float, pitchDelta: Float): SpecterPoint {
        if (nativeAvailable) {
            try {
                val values = nativeSmoothRotation(yawDelta, pitchDelta)
                if (values.size >= 2) return SpecterPoint(values[0], values[1])
            } catch (error: UnsatisfiedLinkError) {
                disableNative(error)
            }
        }
        if (!yawDelta.isFinite() || !pitchDelta.isFinite()) return SpecterPoint(fallbackYaw, fallbackPitch)
        if (!fallbackRotationReady) {
            fallbackYaw = yawDelta
            fallbackPitch = pitchDelta
            fallbackRotationReady = true
        } else {
            fallbackYaw += 0.12f * (yawDelta - fallbackYaw)
            fallbackPitch += 0.12f * (pitchDelta - fallbackPitch)
        }
        return SpecterPoint(fallbackYaw, fallbackPitch)
    }

    @Synchronized
    fun thermalTargetFps(cpuTemperatureC: Float, frameTimeMillis: Float, timestampMillis: Long): Int {
        if (nativeAvailable) {
            try {
                return nativeThermalTargetFps(cpuTemperatureC, frameTimeMillis, timestampMillis)
            } catch (error: UnsatisfiedLinkError) {
                disableNative(error)
            }
        }
        val cap = when {
            !cpuTemperatureC.isFinite() || !frameTimeMillis.isFinite() -> 24f
            cpuTemperatureC >= 45f || frameTimeMillis >= 35f -> 24f
            cpuTemperatureC >= 42f || frameTimeMillis >= 28f -> 30f
            cpuTemperatureC >= 39f || frameTimeMillis >= 22f -> 40f
            cpuTemperatureC >= 37f || frameTimeMillis >= 18f -> 50f
            else -> 60f
        }
        if (cap < fallbackTargetFps) fallbackTargetFps = cap
        else {
            val elapsed = if (fallbackThermalUpdatedAt == 0L) 0f
                else ((timestampMillis.toDouble() - fallbackThermalUpdatedAt.toDouble()).coerceIn(0.0, 1000.0) / 1000.0).toFloat()
            fallbackTargetFps = (fallbackTargetFps + elapsed * 5f).coerceAtMost(cap)
        }
        fallbackThermalUpdatedAt = timestampMillis
        return fallbackTargetFps.roundToInt()
    }

    private fun disableNative(error: Throwable) {
        nativeAvailable = false
        logNativeUnavailable(error)
    }

    private fun neutralHandState(indexX: Float, indexY: Float): SpecterHandState {
        logNativeUnavailable()
        return SpecterHandState(
            cursor = SpecterPoint(
                if (indexX.isFinite()) indexX.coerceIn(0f, 1f) else 0.5f,
                if (indexY.isFinite()) indexY.coerceIn(0f, 1f) else 0.5f
            ),
            event = SpecterGestureEvent.HOVER,
            isPinching = false
        )
    }

    private fun logNativeUnavailable(error: Throwable? = null) {
        if (nativeFallbackLogged) return
        nativeFallbackLogged = true
        android.util.Log.w(
            "SpecterRustCore",
            "Rust native core unavailable; hand gestures are disabled and a neutral hover cursor is being used",
            error
        )
    }

    private external fun nativeReset()
    private external fun nativeResetGesture()
    private external fun nativeProcessHand(
        thumbX: Float,
        thumbY: Float,
        indexX: Float,
        indexY: Float,
        palmScale: Float,
        timestampMillis: Long,
        holdMillis: Long
    ): FloatArray
    private external fun nativeIsPinching(thumbX: Float, thumbY: Float, indexX: Float, indexY: Float, palmScale: Float): Int
    private external fun nativeSmoothRotation(yawDelta: Float, pitchDelta: Float): FloatArray
    private external fun nativeThermalTargetFps(cpuTemperatureC: Float, frameTimeMillis: Float, timestampMillis: Long): Int
}
