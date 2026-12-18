package com.qadronix.specteros.core

import kotlin.math.abs
import kotlin.math.PI
import kotlin.math.roundToInt

enum class SpecterGestureEvent { HOVER, PINCH_TAP, DRAG, SCROLL, RELEASE }

data class SpecterPoint(val x: Float, val y: Float)

object SpecterRustCore {
    @Volatile
    private var nativeAvailable = try {
        System.loadLibrary("specter_core")
        true
    } catch (_: UnsatisfiedLinkError) {
        false
    } catch (_: SecurityException) {
        false
    }

    val isNativeAvailable: Boolean
        get() = nativeAvailable

    private val fallbackX = OneEuroFilter()
    private val fallbackY = OneEuroFilter()
    private val fallbackGesture = GestureState()
    private var fallbackYaw = 0f
    private var fallbackPitch = 0f
    private var fallbackRotationReady = false
    private var fallbackTargetFps = 60f
    private var fallbackThermalUpdatedAt = 0L

    @Synchronized
    fun reset() {
        fallbackX.reset()
        fallbackY.reset()
        fallbackGesture.reset()
        fallbackYaw = 0f
        fallbackPitch = 0f
        fallbackRotationReady = false
        fallbackTargetFps = 60f
        fallbackThermalUpdatedAt = 0L
        if (nativeAvailable) runCatching { nativeReset() }.onFailure { disableNative(it) }
    }

    @Synchronized
    fun resetGesture() {
        fallbackGesture.reset()
        if (nativeAvailable) runCatching { nativeResetGesture() }.onFailure { disableNative(it) }
    }

    @Synchronized
    fun filterPoint(x: Float, y: Float, timestampMillis: Long): SpecterPoint {
        if (nativeAvailable) {
            try {
                val values = nativeFilterPoint(x, y, timestampMillis)
                if (values.size >= 2) return SpecterPoint(values[0], values[1])
            } catch (error: UnsatisfiedLinkError) {
                disableNative(error)
            }
        }
        return SpecterPoint(fallbackX.filter(x, timestampMillis), fallbackY.filter(y, timestampMillis))
    }

    @Synchronized
    fun updateGesture(x: Float, y: Float, pinchRatio: Float, timestampMillis: Long, holdMillis: Long = 280L): SpecterGestureEvent {
        if (nativeAvailable) {
            try {
                return SpecterGestureEvent.valueOf(nativeGesture(x, y, pinchRatio, timestampMillis, holdMillis))
            } catch (error: UnsatisfiedLinkError) {
                disableNative(error)
            } catch (_: IllegalArgumentException) {
                Unit
            }
        }
        return fallbackGesture.update(x, y, pinchRatio, timestampMillis, holdMillis)
    }

    @Synchronized
    fun isPinching(): Boolean {
        if (nativeAvailable) {
            try {
                return (nativeGestureState() and 1) != 0
            } catch (error: UnsatisfiedLinkError) {
                disableNative(error)
            }
        }
        return fallbackGesture.active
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
        android.util.Log.w("SpecterRustCore", "Native core unavailable; using Kotlin fallback", error)
    }

    private external fun nativeReset()
    private external fun nativeResetGesture()
    private external fun nativeFilterPoint(x: Float, y: Float, timestampMillis: Long): FloatArray
    private external fun nativeGesture(x: Float, y: Float, pinchRatio: Float, timestampMillis: Long, holdMillis: Long): String
    private external fun nativeGestureState(): Int
    private external fun nativeSmoothRotation(yawDelta: Float, pitchDelta: Float): FloatArray
    private external fun nativeThermalTargetFps(cpuTemperatureC: Float, frameTimeMillis: Float, timestampMillis: Long): Int

    private class OneEuroFilter {
        private var value = 0f
        private var derivative = 0f
        private var previousTime = 0L
        private var initialized = false

        fun reset() {
            value = 0f
            derivative = 0f
            previousTime = 0L
            initialized = false
        }

        fun filter(input: Float, timeMillis: Long): Float {
            if (!input.isFinite()) return if (initialized) value else 0f
            if (!initialized) {
                initialized = true
                value = input
                previousTime = timeMillis
                return input
            }
            val monotonicTime = maxOf(timeMillis, previousTime)
            val deltaMillis = (monotonicTime.toDouble() - previousTime.toDouble()).coerceIn(1.0, 200.0)
            val delta = (deltaMillis / 1000.0).toFloat()
            val rawDerivative = (input - value) / delta
            if (!rawDerivative.isFinite()) return value
            val nextDerivative = derivative + alpha(delta, 1f) * (rawDerivative - derivative)
            val cutoff = 1.2f + 0.035f * abs(nextDerivative)
            val nextValue = value + alpha(delta, cutoff) * (input - value)
            if (!nextDerivative.isFinite() || !nextValue.isFinite()) return value
            derivative = nextDerivative
            value = nextValue
            previousTime = monotonicTime
            return value
        }

        private fun alpha(delta: Float, cutoff: Float): Float {
            if (!delta.isFinite() || !cutoff.isFinite() || delta <= 0f || cutoff <= 0f) return 0f
            val tau = 1f / (2f * PI.toFloat() * cutoff)
            return 1f / (1f + tau / delta)
        }
    }

    private class GestureState {
        var active = false
            private set
        private var candidate: Pair<Boolean, Long>? = null
        private var startedAt = 0L
        private var previousX = 0f
        private var previousY = 0f

        fun reset() {
            active = false
            candidate = null
            startedAt = 0L
            previousX = 0f
            previousY = 0f
        }

        fun update(x: Float, y: Float, pinchRatio: Float, now: Long, holdMillis: Long): SpecterGestureEvent {
            if (!x.isFinite() || !y.isFinite() || !pinchRatio.isFinite()) return SpecterGestureEvent.HOVER
            val safeHoldMillis = holdMillis.coerceAtLeast(0L)
            val target = if (active) pinchRatio < 0.44f else pinchRatio < 0.32f
            if (target != active) {
                val pending = candidate
                if (pending?.first == target && now.toDouble() - pending.second.toDouble() >= 100.0) {
                    active = target
                    candidate = null
                    if (target) {
                        startedAt = now
                        previousX = x
                        previousY = y
                        return SpecterGestureEvent.PINCH_TAP
                    }
                    return SpecterGestureEvent.RELEASE
                }
                if (pending?.first != target) candidate = target to now
                return SpecterGestureEvent.HOVER
            }
            candidate = null
            if (!active) return SpecterGestureEvent.HOVER
            val deltaX = abs(x - previousX)
            val deltaY = abs(y - previousY)
            previousX = x
            previousY = y
            if (now.toDouble() - startedAt.toDouble() < safeHoldMillis.toDouble()) return SpecterGestureEvent.HOVER
            return if (deltaY > 0.012f && deltaY > deltaX * 1.5f) SpecterGestureEvent.SCROLL else SpecterGestureEvent.DRAG
        }
    }
}