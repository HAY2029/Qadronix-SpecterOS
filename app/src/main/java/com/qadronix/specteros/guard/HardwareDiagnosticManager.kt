package com.qadronix.specteros.guard

import android.app.Activity
import android.app.ActivityManager
import android.content.Context
import android.hardware.Sensor
import android.hardware.SensorManager
import android.os.Build
import android.os.PowerManager
import android.provider.Settings
import androidx.core.content.ContextCompat
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import com.google.ar.core.ArCoreApk

enum class DiagnosticState { READY, OPTIONAL, REQUIRED }

data class DiagnosticItem(
    val id: String,
    val title: String,
    val detail: String,
    val state: DiagnosticState,
    val action: String? = null
)

data class DeviceProfile(
    val soc: String,
    val memoryGb: Int,
    val availableRamGb: Int,
    val targetFps: Int,
    val thermalStatus: String,
    val gyroMaxRateHz: Int,
    val accelMaxRateHz: Int,
    val magnetometerAvailable: Boolean
)

class HardwareDiagnosticManager(private val context: Context) {
    private val sensors = context.getSystemService(Context.SENSOR_SERVICE) as SensorManager

    fun inspect(): List<DiagnosticItem> {
        val cameraGranted = granted(android.Manifest.permission.CAMERA)
        val microphoneGranted = granted(android.Manifest.permission.RECORD_AUDIO)
        val mediaGranted = if (Build.VERSION.SDK_INT >= 33) {
            granted(android.Manifest.permission.READ_MEDIA_IMAGES) &&
                granted(android.Manifest.permission.READ_MEDIA_VIDEO)
        } else {
            granted(android.Manifest.permission.READ_EXTERNAL_STORAGE)
        }
        val arState = runCatching { ArCoreApk.getInstance().checkAvailability(context) }.getOrNull()
        val arReady = arState == ArCoreApk.Availability.SUPPORTED_INSTALLED
        val arInstallable = arState == ArCoreApk.Availability.SUPPORTED_NOT_INSTALLED ||
            arState == ArCoreApk.Availability.SUPPORTED_APK_TOO_OLD
        val profile = deviceProfile()
        val thermalState = if (profile.thermalStatus == "Normal" || profile.thermalStatus == "Light") {
            DiagnosticState.READY
        } else DiagnosticState.OPTIONAL

        return listOf(
            DiagnosticItem("gyro", "Gyroscope", if (sensors.getDefaultSensor(Sensor.TYPE_GYROSCOPE) != null) "Available for head tracking" else "Unavailable; head tracking will be limited", if (sensors.getDefaultSensor(Sensor.TYPE_GYROSCOPE) != null) DiagnosticState.READY else DiagnosticState.REQUIRED),
            DiagnosticItem("accelerometer", "Accelerometer", if (sensors.getDefaultSensor(Sensor.TYPE_ACCELEROMETER) != null) "Available for orientation stabilization" else "Unavailable; spatial stabilization disabled", if (sensors.getDefaultSensor(Sensor.TYPE_ACCELEROMETER) != null) DiagnosticState.READY else DiagnosticState.OPTIONAL),
            DiagnosticItem("arcore", "ARCore", when {
                arReady -> "Installed; world tracking available"
                arInstallable -> "Supported, but Google Play Services for AR needs installation/update"
                arState == ArCoreApk.Availability.UNSUPPORTED_DEVICE_NOT_CAPABLE -> "Not supported; 3-DoF VR mode will be used"
                else -> "Checking availability; 3-DoF mode remains available"
            }, when {
                arReady -> DiagnosticState.READY
                arInstallable -> DiagnosticState.OPTIONAL
                else -> DiagnosticState.OPTIONAL
            }, if (arInstallable) "Install" else null),
            DiagnosticItem("camera", "Camera access", if (cameraGranted) "Granted" else "Required for passthrough and hand tracking", if (cameraGranted) DiagnosticState.READY else DiagnosticState.REQUIRED, if (cameraGranted) null else "Grant"),
            DiagnosticItem("audio", "Microphone access", if (microphoneGranted) "Granted" else "Required for voice interaction", if (microphoneGranted) DiagnosticState.READY else DiagnosticState.REQUIRED, if (microphoneGranted) null else "Grant"),
            DiagnosticItem("media", "Media access", if (mediaGranted) "Granted" else "Optional; Android's file picker can still provide selected media", if (mediaGranted) DiagnosticState.READY else DiagnosticState.OPTIONAL, if (mediaGranted) null else "Grant"),
            DiagnosticItem("overlay", "Floating app access", if (Settings.canDrawOverlays(context)) "Granted" else "Optional; only needed for external app overlays", if (Settings.canDrawOverlays(context)) DiagnosticState.READY else DiagnosticState.OPTIONAL, if (Settings.canDrawOverlays(context)) null else "Fix"),
            DiagnosticItem("settings", "Display settings access", if (Settings.System.canWrite(context)) "Granted" else "Optional; brightness can be adjusted manually", if (Settings.System.canWrite(context)) DiagnosticState.READY else DiagnosticState.OPTIONAL, if (Settings.System.canWrite(context)) null else "Fix"),
            DiagnosticItem("device", "Device profile", "${profile.soc} · ${profile.memoryGb} GB RAM · target ${profile.targetFps} Hz", DiagnosticState.READY),
            DiagnosticItem("thermal", "Thermal state", "${profile.thermalStatus}; frame pacing will adapt to device thermal headroom", thermalState)
        )
    }

    suspend fun inspectAsync(): List<DiagnosticItem> = withContext(Dispatchers.IO) {
        inspect()
    }

    fun deviceProfile(): DeviceProfile {
        val manager = context.getSystemService(Context.ACTIVITY_SERVICE) as ActivityManager
        val memory = ActivityManager.MemoryInfo().also(manager::getMemoryInfo)
        val memoryGb = (memory.totalMem / (1024L * 1024L * 1024L)).toInt()
        val availableRamGb = (memory.availMem / (1024L * 1024L * 1024L)).toInt()
        val soc = if (Build.VERSION.SDK_INT >= 31) Build.SOC_MODEL else Build.HARDWARE
        val flagship = soc.contains("SM8650", ignoreCase = true) ||
            soc.contains("8 Gen 3", ignoreCase = true) || soc.contains("Snapdragon 8 Gen 3", ignoreCase = true)
        val thermal = if (Build.VERSION.SDK_INT >= 29) {
            val power = context.getSystemService(Context.POWER_SERVICE) as PowerManager
            when (power.currentThermalStatus) {
                PowerManager.THERMAL_STATUS_NONE -> "None"
                PowerManager.THERMAL_STATUS_LIGHT -> "Light"
                PowerManager.THERMAL_STATUS_MODERATE -> "Moderate"
                PowerManager.THERMAL_STATUS_SEVERE -> "Severe"
                PowerManager.THERMAL_STATUS_CRITICAL -> "Critical"
                PowerManager.THERMAL_STATUS_EMERGENCY -> "Emergency"
                PowerManager.THERMAL_STATUS_SHUTDOWN -> "Shutdown"
                else -> "Unknown"
            }
        } else "Unknown"
        val gyroRate = sensors.getDefaultSensor(Sensor.TYPE_GYROSCOPE)?.maxDelay
            ?.let { if (it > 0) (1_000_000 / it).coerceAtMost(1000) else 0 } ?: 0
        val accelRate = sensors.getDefaultSensor(Sensor.TYPE_ACCELEROMETER)?.maxDelay
            ?.let { if (it > 0) (1_000_000 / it).coerceAtMost(1000) else 0 } ?: 0
        val magnetometer = sensors.getDefaultSensor(Sensor.TYPE_MAGNETIC_FIELD) != null
        val targetFps = if (thermal in listOf("Severe", "Critical", "Emergency", "Shutdown")) 60
            else if (flagship && memoryGb >= 8) 120 else 60
        return DeviceProfile(
            soc.ifBlank { "Unknown SoC" }, memoryGb, availableRamGb, targetFps,
            thermal, gyroRate, accelRate, magnetometer
        )
    }

    fun requestArCoreInstall(activity: Activity, userRequested: Boolean): Boolean =
        runCatching { ArCoreApk.getInstance().requestInstall(activity, !userRequested) == ArCoreApk.InstallStatus.INSTALL_REQUESTED }
            .getOrDefault(false)

    private fun granted(permission: String): Boolean =
        ContextCompat.checkSelfPermission(context, permission) == android.content.pm.PackageManager.PERMISSION_GRANTED
}