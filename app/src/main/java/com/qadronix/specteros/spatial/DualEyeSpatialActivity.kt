package com.qadronix.specteros.spatial

import android.Manifest
import android.graphics.Bitmap
import android.graphics.Color as AndroidColor
import android.graphics.PixelFormat
import android.util.Size
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.content.Intent
import android.graphics.drawable.GradientDrawable
import android.os.Bundle
import android.provider.Settings
import android.util.Log
import android.view.Gravity
import android.view.WindowManager
import android.widget.TextView
import androidx.activity.ComponentActivity
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.ImageProxy
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.core.resolutionselector.AspectRatioStrategy
import androidx.camera.core.resolutionselector.ResolutionSelector
import androidx.camera.core.resolutionselector.ResolutionStrategy
import androidx.camera.view.PreviewView
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import com.qadronix.specteros.core.SpecterRustCore
import com.qadronix.specteros.guard.SecureSettings
import com.qadronix.specteros.shell.SpatialDesktop
import com.qadronix.specteros.tracking.HandGestureListener
import com.qadronix.specteros.tracking.HandScreenTransform
import com.qadronix.specteros.tracking.HandSkeletonPoint
import com.qadronix.specteros.tracking.HandTrackingProcessor
import com.qadronix.specteros.voice.SpecterVoiceEngine
import java.io.File
import java.util.concurrent.Executors

class DualEyeSpatialActivity : ComponentActivity(), SensorEventListener {
    private val cameraExecutor = Executors.newSingleThreadExecutor()
    @Volatile private var handTracking: HandTrackingProcessor? = null
    private val gyroRotation = mutableStateOf(Offset.Zero)
    private val handCursor = mutableStateOf<Offset?>(null)
    private val handSkeleton = mutableStateOf<List<HandSkeletonPoint>>(emptyList())
    private val pinchActive = mutableStateOf(false)
    private val pinchHeld = mutableStateOf(false)
    private val handCount = mutableStateOf(0)
    private val twoHandDistance = mutableFloatStateOf(0f)
    private val openPalmSignal = mutableFloatStateOf(0f)
    private val analysisFps = mutableFloatStateOf(0f)
    private var anchorYaw = 0f
    private var anchorPitch = 0f
    private var filteredYaw = 0f
    private var filteredPitch = 0f
    private var sensorAnchorInitialized = false
    private var lastAnalysisAt = 0L
    private var fpsWindowStartedAt = 0L
    private var analyzedFrames = 0
    private var lastAnalysisFrameTimeMs = 0f
    private var cachedCpuTemperatureC = 0f
    private var lastCpuTemperatureReadAt = 0L
    @Volatile private var lastHandMoveAt = 0L
    @Volatile private var lastHandX = 0.5f
    @Volatile private var lastHandY = 0.5f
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

        val refreshRate = HardwareProfileProvider.targetRefreshRate(this)
        val windowAttributes = window.attributes
        windowAttributes.preferredRefreshRate = refreshRate.toFloat()
        window.attributes = windowAttributes

        val sensorManager = getSystemService(SENSOR_SERVICE) as SensorManager
        sensorManager.getDefaultSensor(Sensor.TYPE_ROTATION_VECTOR)?.also {
            sensorManager.registerListener(this, it, SensorManager.SENSOR_DELAY_GAME)
        }

        setContent {
            SpatialShell()
        }
    }

    @Composable
    private fun SpatialShell() {
        val context = LocalContext.current
        val lifecycleOwner = LocalLifecycleOwner.current
        val secureSettings = remember { SecureSettings(context) }
        val worldEnvironment = remember { mutableStateOf(secureSettings.worldEnvironment) }
        val cameraPermissionGranted = remember {
            mutableStateOf(ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == android.content.pm.PackageManager.PERMISSION_GRANTED)
        }
        val cameraPermissionLauncher = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
            cameraPermissionGranted.value = granted
        }
        val voiceEngine = remember { SpecterVoiceEngine(context, secureSettings) }
        val ipd = remember { mutableFloatStateOf(64f) }
        val environment = remember { mutableStateOf("passthrough") }
        val stereoMode = remember { mutableStateOf(false) }
        val lensWarp = remember { mutableStateOf(false) }
        val stereoFrame = remember { mutableStateOf<Bitmap?>(null) }

        LaunchedEffect(Unit) {
            if (!cameraPermissionGranted.value) cameraPermissionLauncher.launch(Manifest.permission.CAMERA)
        }
        DisposableEffect(lifecycleOwner) {
            val observer = LifecycleEventObserver { _, event ->
                if (event == Lifecycle.Event.ON_RESUME) {
                    cameraPermissionGranted.value = ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == android.content.pm.PackageManager.PERMISSION_GRANTED
                }
            }
            lifecycleOwner.lifecycle.addObserver(observer)
            onDispose { lifecycleOwner.lifecycle.removeObserver(observer) }
        }

        Box(modifier = Modifier.fillMaxSize().background(Color.Transparent)) {
            if (cameraPermissionGranted.value) {
                CameraPassthrough(onFrame = { bitmap, timestamp, screenTransform ->
                    stereoFrame.value = bitmap
                    handTracking?.process(bitmap, timestamp, screenTransform)
                })
                if (worldEnvironment.value == SecureSettings.WORLD_AR_PASSTHROUGH && stereoMode.value) {
                    DualEyeCyanFrame(stereoFrame.value, ipd.floatValue, lensWarp.value)
                }
            }

            SpatialDesktop(
                modifier = Modifier.fillMaxSize(),
                ipd = ipd,
                environment = environment,
                voiceEngine = voiceEngine,
                secureSettings = secureSettings,
                worldEnvironment = worldEnvironment,
                stereoMode = stereoMode,
                lensWarp = lensWarp,
                gyroRotation = gyroRotation,
                handCursor = handCursor,
                handSkeleton = handSkeleton.value,
                pinchActive = pinchActive,
                pinchHeld = pinchHeld,
                handCount = handCount,
                twoHandDistance = twoHandDistance.floatValue,
                openPalmSignal = openPalmSignal.floatValue,
                analysisFps = analysisFps.floatValue,
                onRecenter = {
                    anchorYaw = filteredYaw
                    anchorPitch = filteredPitch
                    gyroRotation.value = Offset.Zero
                }
            )
        }
    }

    @Composable
    private fun CameraPassthrough(onFrame: (Bitmap, Long, HandScreenTransform) -> Unit) {
        val context = LocalContext.current
        val lifecycleOwner = LocalLifecycleOwner.current
        val currentOnFrame = rememberUpdatedState(onFrame)
        val preview = remember(context) {
            PreviewView(context).apply {
                // TextureView keeps Compose overlays working in stereo mode.
                implementationMode = PreviewView.ImplementationMode.COMPATIBLE
                scaleType = PreviewView.ScaleType.FILL_CENTER
            }
        }
        val cameraProviderFuture = remember(context) { ProcessCameraProvider.getInstance(context) }
        val previewUseCase = remember {
            androidx.camera.core.Preview.Builder()
                .setResolutionSelector(
                    ResolutionSelector.Builder()
                        .setAspectRatioStrategy(AspectRatioStrategy.RATIO_16_9_FALLBACK_AUTO_STRATEGY)
                        .setResolutionStrategy(
                            ResolutionStrategy(
                                Size(1920, 1080),
                                ResolutionStrategy.FALLBACK_RULE_CLOSEST_HIGHER_THEN_LOWER
                            )
                        )
                        .build()
                )
                .build().also {
                it.setSurfaceProvider(preview.surfaceProvider)
            }
        }
        val analysis = remember {
            ImageAnalysis.Builder()
                .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                .setImageQueueDepth(1)
                .setResolutionSelector(
                    ResolutionSelector.Builder()
                        .setAspectRatioStrategy(AspectRatioStrategy.RATIO_16_9_FALLBACK_AUTO_STRATEGY)
                        .setResolutionStrategy(
                            ResolutionStrategy(
                                Size(640, 360),
                                ResolutionStrategy.FALLBACK_RULE_CLOSEST_HIGHER_THEN_LOWER
                            )
                        )
                        .build()
                )
                .setOutputImageFormat(ImageAnalysis.OUTPUT_IMAGE_FORMAT_RGBA_8888)
                .build()
                .also { useCase ->
                    useCase.setAnalyzer(cameraExecutor) { imageProxy ->
                        try {
                            val now = android.os.SystemClock.elapsedRealtime()
                            val gesturing = pinchActive.value || (handCount.value > 0 && now - lastHandMoveAt < 700L)
                            val governorFps = SpecterRustCore.thermalTargetFps(
                                cpuTemperatureC(now),
                                lastAnalysisFrameTimeMs,
                                now
                            ).coerceIn(1, 60)
                            val activityFps = if (gesturing) 18f else 9f
                            val targetFps = minOf(activityFps, governorFps.toFloat())
                            val minimumInterval = (1000f / targetFps).toLong().coerceAtLeast(1L)
                            if (now - lastAnalysisAt < minimumInterval) return@setAnalyzer

                            lastAnalysisAt = now
                            val analysisStartedAt = now
                            val bitmap = imageProxyToBitmap(imageProxy)
                            if (handTracking == null) handTracking = createHandTrackingProcessor(context)
                            val screenTransform = HandScreenTransform(
                                imageWidth = imageProxy.width,
                                imageHeight = imageProxy.height,
                                rotationDegrees = imageProxy.imageInfo.rotationDegrees,
                                viewWidth = preview.width,
                                viewHeight = preview.height
                            )
                            currentOnFrame.value(
                                bitmap,
                                imageProxy.imageInfo.timestamp / 1_000_000,
                                screenTransform
                            )
                            lastAnalysisFrameTimeMs =
                                (android.os.SystemClock.elapsedRealtime() - analysisStartedAt).toFloat()
                            analyzedFrames++
                            if (fpsWindowStartedAt == 0L) fpsWindowStartedAt = now
                            if (now - fpsWindowStartedAt >= 1_000L) {
                                analysisFps.floatValue = analyzedFrames * 1000f / (now - fpsWindowStartedAt)
                                analyzedFrames = 0
                                fpsWindowStartedAt = now
                            }
                        } catch (error: Exception) {
                            Log.e(TAG, "CameraX frame analysis failed", error)
                        } finally {
                            imageProxy.close()
                        }
                    }
                }
        }

        DisposableEffect(lifecycleOwner, cameraProviderFuture, preview, previewUseCase, analysis) {
            var provider: ProcessCameraProvider? = null
            var disposed = false
            val bindCamera = {
                val cameraProvider = provider
                if (!disposed && cameraProvider != null &&
                    lifecycleOwner.lifecycle.currentState.isAtLeast(Lifecycle.State.STARTED)
                ) {
                    try {
                        cameraProvider.unbind(previewUseCase, analysis)
                        previewUseCase.setSurfaceProvider(preview.surfaceProvider)
                        cameraProvider.bindToLifecycle(
                            lifecycleOwner,
                            CameraSelector.DEFAULT_BACK_CAMERA,
                            previewUseCase,
                            analysis
                        )
                    } catch (error: Exception) {
                        Log.e(TAG, "CameraX preview binding failed; it will retry when the activity resumes", error)
                    }
                }
            }
            val observer = LifecycleEventObserver { _, event ->
                if (event == Lifecycle.Event.ON_START || event == Lifecycle.Event.ON_RESUME) bindCamera()
            }
            lifecycleOwner.lifecycle.addObserver(observer)
            cameraProviderFuture.addListener({
                if (!disposed) {
                    try {
                        provider = cameraProviderFuture.get()
                        bindCamera()
                    } catch (error: Exception) {
                        Log.e(TAG, "CameraX provider initialization failed; it will retry when the activity resumes", error)
                    }
                }
            }, ContextCompat.getMainExecutor(context))
            onDispose {
                disposed = true
                lifecycleOwner.lifecycle.removeObserver(observer)
                provider?.unbind(previewUseCase, analysis)
            }
        }

        AndroidView(
            modifier = Modifier.fillMaxSize(),
            factory = { preview }
        )
    }

    private fun imageProxyToBitmap(imageProxy: ImageProxy): Bitmap {
        require(imageProxy.format == PixelFormat.RGBA_8888) {
            "Expected RGBA_8888 camera frame, got format ${imageProxy.format}"
        }
        val plane = imageProxy.planes.firstOrNull()
            ?: throw IllegalStateException("CameraX returned a frame without image planes")
        val width = imageProxy.width
        val height = imageProxy.height
        val pixelStride = plane.pixelStride
        val rowStride = plane.rowStride
        require(width > 0 && height > 0 && pixelStride >= 4) {
            "Invalid RGBA frame dimensions or pixel stride: ${width}x$height, pixelStride=$pixelStride"
        }
        val minimumRowBytes = (width - 1L) * pixelStride + 4L
        require(rowStride >= minimumRowBytes) {
            "RGBA row stride $rowStride is smaller than the required $minimumRowBytes bytes"
        }

        val buffer = plane.buffer.duplicate()
        val start = buffer.position().toLong()
        val requiredBytes = (height - 1L) * rowStride + minimumRowBytes
        require(requiredBytes <= buffer.remaining()) {
            "RGBA plane buffer is too small: needs $requiredBytes bytes, has ${buffer.remaining()}"
        }
        val pixels = IntArray(width * height)
        for (y in 0 until height) {
            val rowStart = start + y.toLong() * rowStride
            for (x in 0 until width) {
                val pixelStart = (rowStart + x.toLong() * pixelStride).toInt()
                val red = buffer.get(pixelStart).toInt() and 0xFF
                val green = buffer.get(pixelStart + 1).toInt() and 0xFF
                val blue = buffer.get(pixelStart + 2).toInt() and 0xFF
                val alpha = buffer.get(pixelStart + 3).toInt() and 0xFF
                pixels[y * width + x] = (alpha shl 24) or (red shl 16) or (green shl 8) or blue
            }
        }
        return Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888).apply {
            setPixels(pixels, 0, width, 0, 0, width, height)
        }
    }

    @Composable
    private fun DualEyeCyanFrame(bitmap: Bitmap?, ipd: Float, lensWarp: Boolean) {
        val offsetDp = ((ipd - 64f) * 0.18f).dp
        val lensMargin = 12.dp
        Box(Modifier.fillMaxSize().background(Color(0xFF020506))) {
            bitmap?.asImageBitmap()?.let { eyeImage ->
                androidx.compose.foundation.layout.Row(Modifier.fillMaxSize()) {
                    Image(
                        eyeImage,
                        contentDescription = null,
                        modifier = Modifier.weight(1f).fillMaxSize().padding(horizontal = lensMargin).offset(x = -offsetDp),
                        contentScale = ContentScale.Crop
                    )
                    Image(
                        eyeImage,
                        contentDescription = null,
                        modifier = Modifier.weight(1f).fillMaxSize().padding(horizontal = lensMargin).offset(x = offsetDp),
                        contentScale = ContentScale.Crop
                    )
                }
            }
            Canvas(modifier = Modifier.fillMaxSize()) {
                val split = size.width / 2f
                val gutter = 3.dp.toPx()
                drawRect(
                    Color(0xCC020506),
                    topLeft = androidx.compose.ui.geometry.Offset(split - gutter, 0f),
                    size = androidx.compose.ui.geometry.Size(gutter * 2f, size.height)
                )
                drawLine(
                    Color(0x553FE7EA),
                    androidx.compose.ui.geometry.Offset(split, 0f),
                    androidx.compose.ui.geometry.Offset(split, size.height),
                    1.dp.toPx()
                )
                drawRect(Color(0x2249E3E7), style = Stroke(width = 1.dp.toPx()))
                if (lensWarp) {
                    drawCircle(Color(0x1A000000), radius = size.width * 0.28f, center = androidx.compose.ui.geometry.Offset(split * 0.5f, size.height * 0.5f))
                    drawCircle(Color(0x1A000000), radius = size.width * 0.28f, center = androidx.compose.ui.geometry.Offset(split * 1.5f, size.height * 0.5f))
                }
                drawRect(
                    Color(0x1200FFFF),
                    topLeft = androidx.compose.ui.geometry.Offset(0f, 0f),
                    size = androidx.compose.ui.geometry.Size(split - gutter, size.height)
                )
                drawRect(
                    Color(0x1200FFFF),
                    topLeft = androidx.compose.ui.geometry.Offset(split + gutter, 0f),
                    size = androidx.compose.ui.geometry.Size(split - gutter, size.height)
                )
            }
        }
    }

    override fun onSensorChanged(event: SensorEvent) {
        if (event.sensor.type == Sensor.TYPE_ROTATION_VECTOR) {
            val rotation = sensorOrientation(event.values)
            if (!sensorAnchorInitialized) {
                filteredYaw = rotation.first
                filteredPitch = rotation.second
                anchorYaw = filteredYaw
                anchorPitch = filteredPitch
                sensorAnchorInitialized = true
            }
            val smoothedDelta = SpecterRustCore.smoothRotation(
                normalizeAngle(rotation.first - filteredYaw),
                rotation.second - filteredPitch
            )
            filteredYaw += smoothedDelta.x
            filteredPitch += smoothedDelta.y
            gyroRotation.value = Offset(
                normalizeAngle(filteredYaw - anchorYaw),
                (filteredPitch - anchorPitch).coerceIn(-1.2f, 1.2f)
            )
        }
    }

    override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) = Unit

    override fun onDestroy() {
        removeQuickReturnBubble()
        handTracking?.close()
        cameraExecutor.shutdown()
        super.onDestroy()
    }

    private fun sensorOrientation(values: FloatArray): Pair<Float, Float> {
        val matrix = FloatArray(9)
        SensorManager.getRotationMatrixFromVector(matrix, values)
        val orientation = FloatArray(3)
        SensorManager.getOrientation(matrix, orientation)
        return orientation[0] to orientation[1]
    }

    private fun normalizeAngle(angle: Float): Float = ((angle + Math.PI.toFloat()) % (2f * Math.PI.toFloat()) + 2f * Math.PI.toFloat()) % (2f * Math.PI.toFloat()) - Math.PI.toFloat()

    private fun cpuTemperatureC(now: Long): Float {
        if (now - lastCpuTemperatureReadAt < 2_000L) return cachedCpuTemperatureC
        lastCpuTemperatureReadAt = now
        val temperatures = runCatching {
            File("/sys/class/thermal").listFiles()
                .orEmpty()
                .filter { it.name.startsWith("thermal_zone") }
                .mapNotNull { zone -> zone.resolve("temp").takeIf(File::isFile)?.readText()?.trim()?.toFloatOrNull() }
                .map { if (it > 1_000f) it / 1_000f else it }
                .filter { it in 20f..100f }
        }.getOrDefault(emptyList())
        cachedCpuTemperatureC = temperatures.maxOrNull() ?: run {
            if (android.os.Build.VERSION.SDK_INT >= 29) {
                val power = getSystemService(android.os.PowerManager::class.java)
                when (power?.currentThermalStatus) {
                    android.os.PowerManager.THERMAL_STATUS_LIGHT -> 37f
                    android.os.PowerManager.THERMAL_STATUS_MODERATE -> 40f
                    android.os.PowerManager.THERMAL_STATUS_SEVERE -> 43f
                    android.os.PowerManager.THERMAL_STATUS_CRITICAL,
                    android.os.PowerManager.THERMAL_STATUS_EMERGENCY,
                    android.os.PowerManager.THERMAL_STATUS_SHUTDOWN -> 46f
                    else -> 0f
                }
            } else 0f
        }
        return cachedCpuTemperatureC
    }

    override fun onPause() {
        (getSystemService(SENSOR_SERVICE) as SensorManager).unregisterListener(this)
        handTracking?.close()
        handTracking = null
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

    private fun createHandTrackingProcessor(context: android.content.Context) = HandTrackingProcessor(context, object : HandGestureListener {
        override fun onHandPosition(x: Float, y: Float, handCountValue: Int) {
            if (kotlin.math.hypot(x - lastHandX, y - lastHandY) > 0.012f) lastHandMoveAt = android.os.SystemClock.elapsedRealtime()
            lastHandX = x
            lastHandY = y
            handCursor.value = if (handCountValue > 0) Offset(x, y) else null
            handCount.value = handCountValue
        }
        override fun onTwoHandDistance(distance: Float) { twoHandDistance.floatValue = distance }
        override fun onPinch(x: Float, y: Float, isPressed: Boolean) { pinchActive.value = isPressed }
        override fun onPinchHold(x: Float, y: Float, held: Boolean) { pinchHeld.value = held }
        override fun onOpenPalm(x: Float, y: Float) { openPalmSignal.floatValue += 1f }
        override fun onHandSkeleton(points: List<HandSkeletonPoint>, isPinching: Boolean) { handSkeleton.value = points }
    })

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
