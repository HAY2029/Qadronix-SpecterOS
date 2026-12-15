package com.qadronix.specteros.spatial

import android.graphics.Bitmap
import android.graphics.Color as AndroidColor
import android.graphics.PixelFormat
import android.graphics.ImageFormat
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.content.Intent
import android.graphics.drawable.GradientDrawable
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.util.Log
import android.view.Gravity
import android.view.WindowManager
import android.widget.TextView
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.google.ar.core.ArCoreApk
import com.qadronix.specteros.guard.SecureSettings
import com.qadronix.specteros.shell.SpatialDesktop
import com.qadronix.specteros.tracking.HandGestureListener
import com.qadronix.specteros.tracking.HandTrackingProcessor
import com.qadronix.specteros.voice.SpecterVoiceEngine
import java.nio.ByteBuffer
import java.util.concurrent.Executors

class DualEyeSpatialActivity : ComponentActivity(), SensorEventListener {
    private val cameraExecutor = Executors.newSingleThreadExecutor()
    private var handTracking: HandTrackingProcessor? = null
    private val gyroRotation = mutableFloatStateOf(0f)
    private var quickReturnBubble: TextView? = null

    private companion object {
        const val TAG = "DualEyeSpatialActivity"
    }

    fun launchInstalledApp(packageName: String, appLabel: String): String {
        val launchIntent = packageManager.getLaunchIntentForPackage(packageName)
            ?: throw android.content.ActivityNotFoundException("No launch activity is available for $packageName")
        val bubbleShown = showQuickReturnBubble()
        try {
            startActivity(launchIntent)
        } catch (error: android.content.ActivityNotFoundException) {
            removeQuickReturnBubble()
            throw error
        } catch (error: SecurityException) {
            removeQuickReturnBubble()
            throw error
        }
        return if (bubbleShown) {
            "Launched $appLabel; use the Specter bubble to return"
        } else {
            "Launched $appLabel; use the system Back button to return (overlay access is unavailable)"
        }
    }

    private fun showQuickReturnBubble(): Boolean {
        if (!Settings.canDrawOverlays(this)) return false
        removeQuickReturnBubble()
        val bubble = TextView(this).apply {
            text = "SPECTER\nRETURN"
            setTextColor(AndroidColor.WHITE)
            textSize = 10f
            gravity = Gravity.CENTER
            setPadding(16, 10, 16, 10)
            background = GradientDrawable().apply {
                shape = GradientDrawable.RECTANGLE
                cornerRadius = 48f
                setColor(AndroidColor.rgb(16, 42, 48))
                setStroke(2, AndroidColor.rgb(102, 229, 232))
            }
            setOnClickListener {
                removeQuickReturnBubble()
                startActivity(Intent(this@DualEyeSpatialActivity, DualEyeSpatialActivity::class.java).apply {
                    addFlags(Intent.FLAG_ACTIVITY_REORDER_TO_FRONT or Intent.FLAG_ACTIVITY_SINGLE_TOP)
                })
            }
        }
        val params = WindowManager.LayoutParams(
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.WRAP_CONTENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN,
            PixelFormat.TRANSLUCENT
        ).apply {
            gravity = Gravity.TOP or Gravity.END
            x = 20
            y = 180
        }
        return try {
            (getSystemService(WINDOW_SERVICE) as WindowManager).addView(bubble, params)
            quickReturnBubble = bubble
            true
        } catch (error: SecurityException) {
            Log.w(TAG, "Overlay permission was revoked before the return bubble could be shown", error)
            false
        } catch (error: WindowManager.BadTokenException) {
            Log.w(TAG, "The return bubble could not be attached to the window manager", error)
            false
        }
    }

    private fun removeQuickReturnBubble() {
        val bubble = quickReturnBubble ?: return
        quickReturnBubble = null
        try {
            (getSystemService(WINDOW_SERVICE) as WindowManager).removeView(bubble)
        } catch (error: IllegalArgumentException) {
            Log.w(TAG, "The return bubble was already detached", error)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        window.addFlags(WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS)
        if (SettingsWrapper.canWrite(this)) {
            runCatching { SettingsWrapper.setBright(this) }
        }

        val arAvailable = runCatching {
            ArCoreApk.getInstance().checkAvailability(this) == ArCoreApk.Availability.SUPPORTED_INSTALLED
        }.getOrDefault(false)

        val refreshRate = HardwareProfileProvider.targetRefreshRate(this)
        val windowAttributes = window.attributes
        windowAttributes.preferredRefreshRate = refreshRate.toFloat()
        window.attributes = windowAttributes

        val sensorManager = getSystemService(SENSOR_SERVICE) as SensorManager
        sensorManager.getDefaultSensor(Sensor.TYPE_ROTATION_VECTOR)?.also {
            sensorManager.registerListener(this, it, SensorManager.SENSOR_DELAY_GAME)
        }

        setContent {
            SpatialShell(arAvailable)
        }
    }

    @Composable
    private fun SpatialShell(arAvailable: Boolean) {
        val context = LocalContext.current
        val lifecycleOwner = LocalLifecycleOwner.current
        val secureSettings = remember { SecureSettings(context) }
        val voiceEngine = remember { SpecterVoiceEngine(context, secureSettings) }
        val ipd = remember { mutableFloatStateOf(64f) }
        val environment = remember { mutableStateOf("passthrough") }
        val pinch = remember { mutableStateOf(false) }

        Box(modifier = Modifier.fillMaxSize().background(if (environment.value == "cinema_dark") Color(0xFF020506) else Color(0xFF081216))) {
            if (environment.value == "passthrough") {
                CameraPassthrough(onFrame = { bitmap, timestamp ->
                    handTracking?.process(bitmap, timestamp)
                })
                DualEyeCyanFrame(ipd.floatValue)
            }

            SpatialDesktop(
                modifier = Modifier.align(Alignment.BottomCenter),
                ipd = ipd,
                environment = environment,
                voiceEngine = voiceEngine,
                arAvailable = arAvailable,
                onHandMode = { handTracking = null }
            )

            if (pinch.value) {
                Box(Modifier.fillMaxSize().padding(18.dp))
            }
        }
    }

    @Composable
    private fun CameraPassthrough(onFrame: (Bitmap, Long) -> Unit) {
        val lifecycleOwner = LocalLifecycleOwner.current
        AndroidView(
            modifier = Modifier.fillMaxSize(),
            factory = { viewContext ->
                val preview = PreviewView(viewContext).apply {
                    implementationMode = PreviewView.ImplementationMode.PERFORMANCE
                    scaleType = PreviewView.ScaleType.FILL_CENTER
                }
                val cameraProviderFuture = ProcessCameraProvider.getInstance(viewContext)
                cameraProviderFuture.addListener({
                    val provider = cameraProviderFuture.get()
                    val previewUseCase = androidx.camera.core.Preview.Builder().build().also {
                        it.setSurfaceProvider(preview.surfaceProvider)
                    }
                    val analysis = ImageAnalysis.Builder()
                        .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                        .setOutputImageFormat(ImageAnalysis.OUTPUT_IMAGE_FORMAT_RGBA_8888)
                        .build()
                        .also { useCase ->
                            useCase.setAnalyzer(cameraExecutor) { imageProxy ->
                                val bitmap = Bitmap.createBitmap(imageProxy.width, imageProxy.height, Bitmap.Config.ARGB_8888)
                                val buffer = imageProxy.planes[0].buffer
                                val pixels = ByteBuffer.allocate(buffer.remaining())
                                pixels.put(buffer)
                                pixels.rewind()
                                bitmap.copyPixelsFromBuffer(pixels)
                                onFrame(bitmap, imageProxy.imageInfo.timestamp / 1_000_000)
                                handTracking ?: run {
                                    handTracking = HandTrackingProcessor(viewContext, object : HandGestureListener {
                                        override fun onPinch(x: Float, y: Float, isPressed: Boolean) = Unit
                                        override fun onOpenPalm(x: Float, y: Float) = Unit
                                    })
                                }
                                imageProxy.close()
                            }
                        }
                    runCatching {
                        provider.unbindAll()
                        provider.bindToLifecycle(lifecycleOwner, CameraSelector.DEFAULT_BACK_CAMERA, previewUseCase, analysis)
                    }
                }, ContextCompat.getMainExecutor(viewContext))
                preview
            }
        )
    }

    @Composable
    private fun DualEyeCyanFrame(ipd: Float) {
        val offsetDp = ((ipd - 64f) * 0.12f).dp
        Canvas(modifier = Modifier.fillMaxSize().offset(x = offsetDp)) {
            val split = size.width / 2f
            drawLine(Color(0x553FE7EA), androidx.compose.ui.geometry.Offset(split, 0f), androidx.compose.ui.geometry.Offset(split, size.height), 1.dp.toPx())
            drawRect(Color(0x2249E3E7), style = Stroke(width = 1.dp.toPx()))
            drawRect(
                Color(0x1900FFFF),
                topLeft = androidx.compose.ui.geometry.Offset(0f, 0f),
                size = androidx.compose.ui.geometry.Size(split, size.height)
            )
            drawRect(
                Color(0x1900FFFF),
                topLeft = androidx.compose.ui.geometry.Offset(split, 0f),
                size = androidx.compose.ui.geometry.Size(split, size.height)
            )
        }
    }

    override fun onSensorChanged(event: SensorEvent) {
        if (event.sensor.type == Sensor.TYPE_ROTATION_VECTOR) {
            gyroRotation.floatValue = sensorYaw(event.values)
        }
    }

    override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) = Unit

    override fun onDestroy() {
        removeQuickReturnBubble()
        handTracking?.close()
        cameraExecutor.shutdown()
        super.onDestroy()
    }

    private fun sensorYaw(values: FloatArray): Float {
        val matrix = FloatArray(9)
        SensorManager.getRotationMatrixFromVector(matrix, values)
        val orientation = FloatArray(3)
        SensorManager.getOrientation(matrix, orientation)
        return orientation[0]
    }

    override fun onPause() {
        (getSystemService(SENSOR_SERVICE) as SensorManager).unregisterListener(this)
        super.onPause()
    }

    override fun onResume() {
        super.onResume()
        removeQuickReturnBubble()
        val sensorManager = getSystemService(SENSOR_SERVICE) as SensorManager
        sensorManager.getDefaultSensor(Sensor.TYPE_ROTATION_VECTOR)?.also {
            sensorManager.registerListener(this, it, SensorManager.SENSOR_DELAY_GAME)
        }
    }

    private object HardwareProfileProvider {
        fun targetRefreshRate(context: android.content.Context): Int {
            val profile = HardwareProfileProvider::class.java
            val soc = if (android.os.Build.VERSION.SDK_INT >= 31) android.os.Build.SOC_MODEL else android.os.Build.HARDWARE
            val memoryGb = (context.getSystemService(android.app.ActivityManager::class.java)?.let { am ->
                android.app.ActivityManager.MemoryInfo().also(am::getMemoryInfo).totalMem
            } ?: 0L) / (1024L * 1024L * 1024L)
            return if (soc.contains("SM8650", true) && memoryGb >= 8) 120 else 60
        }
    }

    private object SettingsWrapper {
        fun canWrite(context: android.content.Context) = android.provider.Settings.System.canWrite(context)
        fun setBright(context: android.content.Context) {
            android.provider.Settings.System.putInt(context.contentResolver, android.provider.Settings.System.SCREEN_BRIGHTNESS_MODE, android.provider.Settings.System.SCREEN_BRIGHTNESS_MODE_MANUAL)
            android.provider.Settings.System.putInt(context.contentResolver, android.provider.Settings.System.SCREEN_BRIGHTNESS, 255)
        }

    }
}
