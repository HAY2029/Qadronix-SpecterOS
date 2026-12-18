package com.qadronix.specteros.shell

import android.app.Activity
import android.content.Intent
import android.net.Uri
import android.content.Context
import android.content.BroadcastReceiver
import android.content.IntentFilter
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.drawable.Drawable
import android.widget.ImageView
import java.io.File
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.gestures.animateScrollBy
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.Image
import androidx.compose.material.icons.filled.Close
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.OpenInNew
import androidx.compose.material.icons.filled.Apps
import androidx.compose.material.icons.filled.CenterFocusStrong
import androidx.compose.material.icons.filled.Movie
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.Sensors
import androidx.compose.material.icons.filled.Tune
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.Send
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.MutableFloatState
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.foundation.rememberScrollState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.setValue
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInWindow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import com.qadronix.specteros.voice.SpecterAction
import com.qadronix.specteros.voice.SpecterActionExecutor
import com.qadronix.specteros.voice.SpecterVoiceEngine
import com.qadronix.specteros.guard.SecureSettings
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.CancellationException
import java.util.Calendar
import androidx.media3.common.MediaItem
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.ui.PlayerView
import com.qadronix.specteros.tracking.HandSkeletonPoint
import kotlin.math.sin
import com.qadronix.specteros.spatial.DualEyeSpatialActivity

private data class SpatialWindow(
    val id: String,
    val title: String,
    val kind: WindowKind,
    val offsetX: Float = 0f,
    val offsetY: Float = 0f,
    val scale: Float = 1f,
    val scrollOffset: Int = 0
)
private enum class WindowKind { ASSISTANT, BROWSER, TELEMETRY, CINEMA, APPS, SETTINGS }
private data class InstalledApp(
    val packageName: String,
    val label: String,
    val icon: ImageBitmap
)

private data class PinchClickTarget(
    val bounds: Rect,
    val permitsWindowGesture: Boolean,
    val onClick: () -> Unit
)

private val LocalPinchClickTargets = staticCompositionLocalOf<MutableMap<String, PinchClickTarget>> {
    error("Pinch click targets are only available inside SpatialDesktop")
}

private fun Modifier.pinchClickTarget(
    id: String,
    permitsWindowGesture: Boolean = false,
    onClick: () -> Unit
): Modifier = composed {
    val targets = LocalPinchClickTargets.current
    val currentOnClick by rememberUpdatedState(onClick)
    DisposableEffect(targets, id) {
        onDispose { targets.remove(id) }
    }
    onGloballyPositioned { coordinates ->
        val position = coordinates.positionInWindow()
        targets[id] = PinchClickTarget(
            bounds = Rect(
                position.x,
                position.y,
                position.x + coordinates.size.width,
                position.y + coordinates.size.height
            ),
            permitsWindowGesture = permitsWindowGesture,
            onClick = { currentOnClick() }
        )
    }
}

@Composable
fun SpatialDesktop(
    modifier: Modifier = Modifier,
    ipd: MutableFloatState,
    environment: MutableState<String>,
    voiceEngine: SpecterVoiceEngine,
    secureSettings: SecureSettings,
    worldEnvironment: MutableState<String>,
    stereoMode: MutableState<Boolean>,
    lensWarp: MutableState<Boolean>,
    gyroRotation: MutableState<androidx.compose.ui.geometry.Offset>,
    handCursor: MutableState<androidx.compose.ui.geometry.Offset?>,
    handSkeleton: List<HandSkeletonPoint>,
    pinchActive: MutableState<Boolean>,
    pinchHeld: MutableState<Boolean>,
    handCount: MutableState<Int>,
    twoHandDistance: Float,
    openPalmSignal: Float,
    analysisFps: Float,
    onRecenter: () -> Unit
) {
    val context = LocalContext.current
    val rootView = LocalView.current
    val assistantStatus = remember { mutableStateOf("Ready") }
    val groqKey = remember { mutableStateOf(secureSettings.groqApiKey) }
    val deepSeekKey = remember { mutableStateOf(secureSettings.deepSeekApiKey) }
    var aiProvider by remember { mutableStateOf(secureSettings.aiProvider) }
    val windows = remember { mutableStateOf(listOf(
        SpatialWindow("assistant", "Specter AI", WindowKind.ASSISTANT),
        SpatialWindow("browser", "Spatial Browser", WindowKind.BROWSER),
        SpatialWindow("telemetry", "System Telemetry", WindowKind.TELEMETRY)
    )) }
    val pinchClickTargets = remember { mutableMapOf<String, PinchClickTarget>() }
    val gazeTargets = remember { mutableStateOf<Set<String>>(emptySet()) }
    var active by remember { mutableStateOf<WindowKind?>(WindowKind.ASSISTANT) }
    var browserQuery by remember { mutableStateOf("") }
    var previousCursor by remember { mutableStateOf<androidx.compose.ui.geometry.Offset?>(null) }
    var dragWindowId by remember { mutableStateOf<String?>(null) }
    var resizeStartDistance by remember { mutableStateOf<Float?>(null) }
    var dragWasHeld by remember { mutableStateOf(false) }
    var dockVisible by remember { mutableStateOf(true) }
    var lastOpenPalmSignal by remember { mutableStateOf(openPalmSignal) }
    var previousPinchActive by remember { mutableStateOf(false) }
    var pinchCapturedByControl by remember { mutableStateOf(false) }
    val installedAppsState = remember { mutableStateOf<List<InstalledApp>>(emptyList()) }
    val appMessageState = remember { mutableStateOf<String?>(null) }
    var appsLoading by remember { mutableStateOf(false) }
    var appsError by remember { mutableStateOf<String?>(null) }
    var refreshAppsToken by remember { mutableStateOf(0) }
    val recenterWorkspace = {
        windows.value = windows.value.map { it.copy(offsetX = 0f, offsetY = 0f) }
        onRecenter()
    }
    val changeWorld: (String) -> Unit = { world ->
        worldEnvironment.value = world
        secureSettings.worldEnvironment = world
    }

    DisposableEffect(voiceEngine) {
        voiceEngine.onStatusChanged = { assistantStatus.value = it }
        onDispose {
            voiceEngine.stopBargeInMonitoring()
            voiceEngine.release()
            voiceEngine.onStatusChanged = {}
        }
    }

    LaunchedEffect(refreshAppsToken) {
        appsLoading = true
        appsError = null
        try {
            installedAppsState.value = loadInstalledApps(context)
            appMessageState.value = null
        } catch (error: CancellationException) {
            throw error
        } catch (error: Exception) {
            appsError = error.message ?: "Package Manager could not load launcher apps"
        } finally {
            appsLoading = false
        }
    }

    fun launchAppByName(appName: String): String {
        val app = installedAppsState.value.firstOrNull { it.label.equals(appName, ignoreCase = true) }
            ?: installedAppsState.value.firstOrNull { it.label.contains(appName, ignoreCase = true) }
        if (app == null) {
            openWindow(windows, WindowKind.APPS)
            active = WindowKind.APPS
            val message = if (appsLoading) {
                "Installed apps are still loading; try again shortly"
            } else if (appsError != null) {
                "Installed apps could not be loaded: ${appsError}"
            } else {
                "No installed app matched \"$appName\"; App Launcher opened"
            }
            appMessageState.value = message
            return message
        }

        return try {
            val result = (context as DualEyeSpatialActivity).launchInstalledApp(app.packageName, app.label)
            appMessageState.value = result
            result
        } catch (error: android.content.ActivityNotFoundException) {
            val message = "Could not launch ${app.label}: ${error.message ?: "launch activity is unavailable"}"
            appMessageState.value = message
            message
        } catch (error: SecurityException) {
            val message = "Could not launch ${app.label}: ${error.message ?: "launch permission was denied"}"
            appMessageState.value = message
            message
        }
    }

    val executor = remember {
        SpecterActionExecutor { action ->
            withContext(Dispatchers.Main) {
                when (action) {
                    is SpecterAction.OpenWindow -> {
                        val kind = when (action.appName.lowercase()) {
                            "browser", "specter browser", "search" -> WindowKind.BROWSER
                            "cinema", "media", "gallery", "video" -> WindowKind.CINEMA
                            "apps", "launcher", "app launcher" -> WindowKind.APPS
                            "settings", "system settings" -> WindowKind.SETTINGS
                            else -> null
                        }
                        if (kind == null) launchAppByName(action.appName)
                        else {
                            openWindow(windows, kind)
                            active = kind
                            "Opened ${action.appName}"
                        }
                    }
                    is SpecterAction.LaunchApp -> launchAppByName(action.appName)
                    is SpecterAction.CloseWindow -> {
                        if (action.target.equals("all", true)) windows.value = emptyList()
                        else windows.value = windows.value.filterNot { it.title.contains(action.target, true) }
                        "Closed ${action.target}"
                    }
                    is SpecterAction.SearchWeb -> {
                        openWindow(windows, WindowKind.BROWSER)
                        active = WindowKind.BROWSER
                        browserQuery = action.query
                        "Opened browser search for ${action.query}"
                    }
                    is SpecterAction.SetEnvironment -> {
                        val world = when (action.mode.lowercase().replace('-', '_')) {
                            "ar", "passthrough", "ar_passthrough" -> SecureSettings.WORLD_AR_PASSTHROUGH
                            "nebula", "nebula_space" -> "NEBULA_SPACE"
                            "cyber_grid" -> "CYBER_GRID"
                            "zen_horizon" -> "ZEN_HORIZON"
                            else -> error("Unknown world environment: ${action.mode}")
                        }
                        changeWorld(world)
                        environment.value = "passthrough"
                        "Environment set to $world"
                    }
                    is SpecterAction.AdjustIpd -> {
                        ipd.floatValue = (ipd.floatValue + action.delta).coerceIn(54f, 74f)
                        "IPD adjusted to ${ipd.floatValue.toInt()} millimetres"
                    }
                    SpecterAction.RecenterWorkspace -> {
                        recenterWorkspace()
                        "Workspace recentered"
                    }
                    is SpecterAction.SetBrightness -> {
                        val brightness = action.value.coerceIn(0, 255)
                        if (!android.provider.Settings.System.canWrite(context)) {
                            context.startActivity(Intent(android.provider.Settings.ACTION_MANAGE_WRITE_SETTINGS, Uri.parse("package:${context.packageName}")).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
                            "Grant display write permission to adjust brightness"
                        } else {
                            android.provider.Settings.System.putInt(context.contentResolver, android.provider.Settings.System.SCREEN_BRIGHTNESS, brightness)
                            "Brightness set to $brightness"
                        }
                    }
                    is SpecterAction.SetViewMode -> {
                        stereoMode.value = action.mode.equals("stereo", true)
                        "View mode set to ${if (stereoMode.value) "Headset Stereo" else "Handheld AR"}"
                    }
                }
            }
        }
    }

    LaunchedEffect(assistantStatus.value) {
        if (assistantStatus.value == "Speaking...") {
            voiceEngine.startBargeIn {
                CoroutineScope(Dispatchers.Main).launch {
                    runCatching { voiceEngine.listenAndRespond(executor) }
                        .onSuccess { voiceEngine.speak(it.response) }
                }
            }
        } else voiceEngine.stopBargeInMonitoring()
    }

    LaunchedEffect(handCursor.value, pinchActive.value, pinchHeld.value, twoHandDistance, openPalmSignal) {
        if (openPalmSignal != lastOpenPalmSignal) {
            lastOpenPalmSignal = openPalmSignal
            dockVisible = !dockVisible
            if (!dockVisible) recenterWorkspace()
        }
        val cursor = handCursor.value
        val pinchStarted = pinchActive.value && !previousPinchActive
        if (pinchStarted && cursor != null) {
            val screenPoint = Offset(cursor.x * rootView.width, cursor.y * rootView.height)
            val target = pinchClickTargets.values
                .asSequence()
                .filter { it.bounds.contains(screenPoint) }
                .minByOrNull { it.bounds.width * it.bounds.height }
            if (target != null) {
                target.onClick()
                pinchCapturedByControl = !target.permitsWindowGesture
            } else {
                pinchCapturedByControl = false
            }
        }
        previousPinchActive = pinchActive.value
        if (!pinchActive.value) pinchCapturedByControl = false
        if (!pinchActive.value && cursor != null && cursor.y in 0.05f..0.86f && windows.value.isNotEmpty()) {
            val hoveredIndex = ((cursor.x - 0.1f) / 0.8f * windows.value.size).toInt().coerceIn(0, windows.value.lastIndex)
            active = windows.value[hoveredIndex].kind
        }
        if (pinchActive.value && cursor != null && !pinchCapturedByControl) {
            if (dragWindowId == null && windows.value.isNotEmpty()) {
                val index = ((cursor.x - 0.1f) / 0.8f * windows.value.size).toInt().coerceIn(0, windows.value.lastIndex)
                val target = windows.value[index]
                active = target.kind
                dragWindowId = target.id
                previousCursor = cursor
                dragWasHeld = false
                val localX = (cursor.x - 0.1f) / 0.8f * windows.value.size - index
                if (localX > 0.84f && cursor.y < 0.2f) {
                    windows.value = windows.value.filterNot { it.id == target.id }
                    dragWindowId = null
                }
            } else if (pinchHeld.value) {
                dragWasHeld = true
                val old = previousCursor
                val targetId = dragWindowId
                if (old != null && targetId != null) {
                    val dx = (cursor.x - old.x) * 650f
                    val dy = (cursor.y - old.y) * 440f
                    windows.value = windows.value.map { window ->
                        if (window.id != targetId) window
                        else if (old.y >= 0.25f) window.copy(scrollOffset = window.scrollOffset + (dy * 1.8f).toInt())
                        else window.copy(
                            offsetX = (((window.offsetX + dx) / 24f).toInt() * 24f).coerceIn(-300f, 300f),
                            offsetY = (((window.offsetY + dy) / 24f).toInt() * 24f).coerceIn(-160f, 160f)
                        )
                    }
                    previousCursor = cursor
                }
            } else previousCursor = cursor
        } else if (!pinchActive.value) {
            val targetIndex = windows.value.indexOfFirst { it.id == dragWindowId }
            val localX = if (targetIndex >= 0 && cursor != null) (cursor.x - 0.1f) / 0.8f * windows.value.size - targetIndex else 0f
            if (dragWindowId != null && !dragWasHeld && cursor != null && localX > 0.84f && cursor.y < 0.2f) {
                val targetId = dragWindowId
                windows.value = windows.value.filterNot { it.id == targetId }
            }
            dragWindowId = null
            dragWasHeld = false
            previousCursor = cursor
        }
        if (twoHandDistance > 0f && active != null) {
            val base = resizeStartDistance ?: twoHandDistance.also { resizeStartDistance = it }
            val scale = (1f + (twoHandDistance - base) * 1.4f).coerceIn(0.75f, 1.3f)
            windows.value = windows.value.map { if (it.kind == active) it.copy(scale = scale) else it }
        } else resizeStartDistance = null
    }

    CompositionLocalProvider(LocalPinchClickTargets provides pinchClickTargets) {
    Box(modifier = modifier.fillMaxSize().background(Color.Transparent)) {
        if (worldEnvironment.value != SecureSettings.WORLD_AR_PASSTHROUGH) {
            if (environment.value == "cinema_dark") {
                Box(Modifier.fillMaxSize().background(Color(0xFF020506)))
            } else {
                ImmersiveWorldBackground(worldEnvironment.value, gyroRotation.value)
            }
        }
        Box(Modifier.fillMaxSize().offset(x = (gyroRotation.value.x * 72f).dp, y = (gyroRotation.value.y * 52f).dp)) {
            WindowRow(
                windows.value,
                active,
                stereoMode = stereoMode.value,
                gazeCursor = handCursor.value,
                onGazeHover = { id, hovered ->
                    gazeTargets.value = if (hovered) gazeTargets.value + id else gazeTargets.value - id
                },
                installedApps = installedAppsState.value,
                appsLoading = appsLoading,
                appsError = appsError,
                appMessage = appMessageState.value,
                analysisFps = analysisFps,
                browserQuery = browserQuery,
                secureSettings = secureSettings,
                worldEnvironment = worldEnvironment,
                onWorldChange = changeWorld,
                groqKey = groqKey,
                deepSeekKey = deepSeekKey,
                aiProvider = aiProvider,
                onProviderChange = { aiProvider = it; secureSettings.aiProvider = it },
                onRefreshApps = { refreshAppsToken++ },
                onAppMessage = { appMessageState.value = it },
                onActive = { kind -> active = kind },
                onClose = { window -> windows.value = windows.value.filterNot { it.id == window.id } },
                onMove = { window, dx, dy ->
                    windows.value = windows.value.map { if (it.id == window.id) it.copy(offsetX = (it.offsetX + dx).coerceIn(-300f, 300f), offsetY = (it.offsetY + dy).coerceIn(-160f, 160f)) else it }
                }
            )
        }
        val gazeCursor = handCursor.value
        val gazeHovering = gazeTargets.value.isNotEmpty() ||
            (gazeCursor != null && gazeCursor.y in 0.86f..1f)
        GazeReticle(
            stereoMode = stereoMode.value,
            hovered = gazeHovering,
            pinching = pinchActive.value
        )
        gazeCursor?.let { HandRay(it, stereoMode.value, pinchActive.value) }
        if (handSkeleton.size == 21) {
            Canvas(Modifier.fillMaxSize()) {
                val views = if (stereoMode.value) 2 else 1
                val connections = listOf(
                    0 to 1, 1 to 2, 2 to 3, 3 to 4,
                    0 to 5, 5 to 6, 6 to 7, 7 to 8,
                    0 to 9, 9 to 10, 10 to 11, 11 to 12,
                    0 to 13, 13 to 14, 14 to 15, 15 to 16,
                    0 to 17, 17 to 18, 18 to 19, 19 to 20,
                    5 to 9, 9 to 13, 13 to 17, 17 to 5
                )
                repeat(views) { view ->
                    val left = if (views == 2 && view == 1) size.width * 0.5f else 0f
                    val width = if (views == 2) size.width * 0.5f else size.width
                    val joints = handSkeleton.map { point -> Offset(left + point.x * width, point.y * size.height) }
                    connections.forEach { (start, end) ->
                        val pinchLink = pinchActive.value && start in 1..8 && end in 1..8
                        val color = if (pinchLink) Color(0xFFFFD166) else Color(0xFF5CEEFF)
                        drawLine(color.copy(alpha = 0.18f), joints[start], joints[end], strokeWidth = 5.dp.toPx(), cap = StrokeCap.Round)
                        drawLine(color.copy(alpha = 0.9f), joints[start], joints[end], strokeWidth = 2.dp.toPx(), cap = StrokeCap.Round)
                    }
                    joints.forEachIndexed { index, joint ->
                        val fingertip = index in setOf(4, 8, 12, 16, 20)
                        val highlighted = pinchActive.value && index in setOf(4, 8)
                        val color = if (highlighted) Color(0xFFFFD166) else Color(0xFF8AF6FF)
                        drawCircle(color.copy(alpha = 0.2f), if (fingertip) 8.dp.toPx() else 6.dp.toPx(), joint)
                        drawCircle(color, if (fingertip) 4.5.dp.toPx() else 3.dp.toPx(), joint)
                    }
                }
            }
        }
        if (!secureSettings.hasAiKey) {
            Surface(
                onClick = { openWindow(windows, WindowKind.SETTINGS); active = WindowKind.SETTINGS },
                modifier = Modifier.align(Alignment.TopCenter).padding(top = 18.dp),
                color = Color(0xE60B161A),
                shape = RoundedCornerShape(8.dp)
            ) {
                Text("Add an AI API key", color = Color(0xFF5CEEFF), modifier = Modifier.padding(horizontal = 16.dp, vertical = 10.dp))
            }
        }
        if (dockVisible) ControlDock(
            modifier = Modifier.align(Alignment.BottomCenter),
            ipd = ipd,
            environment = environment,
            stereoMode = stereoMode,
            lensWarp = lensWarp,
            handCount = handCount.value,
            analysisFps = analysisFps,
            assistantStatus = assistantStatus.value,
            hasAiKey = secureSettings.hasAiKey,
            onRecenter = recenterWorkspace,
            onOpen = { kind -> openWindow(windows, kind); active = kind },
            onVoice = {
                voiceEngine.stopSpeaking()
                CoroutineScope(Dispatchers.Main).launch {
                    runCatching { voiceEngine.listenAndRespond(executor) }.onSuccess { result ->
                        voiceEngine.speak(result.response)
                    }.onFailure { assistantStatus.value = it.message ?: "Microphone is unavailable" }
                }
            },
            onTextCommand = { command ->
                CoroutineScope(Dispatchers.Main).launch {
                    val normalized = command.trim().lowercase()
                    val directAction = when {
                        "recenter" in normalized || "رجّع النوافذ" in normalized -> SpecterAction.RecenterWorkspace
                        "close all" in normalized || "سكر كل شيء" in normalized -> SpecterAction.CloseWindow("all")
                        "settings" in normalized -> SpecterAction.OpenWindow("settings", "center")
                        "stereo" in normalized -> SpecterAction.SetViewMode("stereo")
                        "handheld" in normalized || "handheld ar" in normalized -> SpecterAction.SetViewMode("handheld")
                        normalized.startsWith("search ") -> SpecterAction.SearchWeb(command.trim().substringAfter(' '))
                        else -> null
                    }
                    runCatching {
                        if (directAction != null) executor.execute(directAction)
                        else voiceEngine.textAndRespond(command, executor).response
                    }.onSuccess { voiceEngine.speak(it) }
                        .onFailure { assistantStatus.value = it.message ?: "Assistant request failed" }
                }
            }
        )
    }
}
}

@Composable
private fun GazeReticle(stereoMode: Boolean, hovered: Boolean, pinching: Boolean) {
    val growth by animateFloatAsState(
        targetValue = when {
            pinching -> -0.45f
            hovered -> 1f
            else -> 0f
        },
        animationSpec = tween(durationMillis = 140),
        label = "gaze-reticle-growth"
    )
    val pinchFill by animateFloatAsState(
        targetValue = if (pinching) 1f else 0f,
        animationSpec = tween(durationMillis = 110),
        label = "gaze-reticle-pinch-fill"
    )
    Canvas(Modifier.fillMaxSize()) {
        val cyan = Color(0xFF5CEEFF)
        val centerX = size.width * 0.5f
        if (stereoMode) {
            drawLine(
                Color(0x3349DDEB),
                Offset(centerX, 0f),
                Offset(centerX, size.height),
                strokeWidth = 1.dp.toPx()
            )
        }
        val centers = if (stereoMode) {
            listOf(Offset(size.width * 0.25f, size.height * 0.5f), Offset(size.width * 0.75f, size.height * 0.5f))
        } else {
            listOf(Offset(centerX, size.height * 0.5f))
        }
        centers.forEach { center ->
            val radius = (7f + growth * 3f).dp.toPx()
            val color = if (hovered || pinching) cyan else Color(0xFFEAF5F5)
            if (hovered) drawCircle(cyan.copy(alpha = 0.13f), radius + 5.dp.toPx(), center)
            drawCircle(color.copy(alpha = 0.78f), radius, center, style = Stroke(width = 1.5.dp.toPx()))
            val fillRadius = if (pinching) radius * pinchFill else 1.5.dp.toPx()
            drawCircle(if (pinching) cyan else color, fillRadius, center)
        }
    }
}

@Composable
private fun HandRay(cursor: Offset, stereoMode: Boolean, pinching: Boolean) {
    Canvas(Modifier.fillMaxSize()) {
        val halfWidth = size.width * 0.5f
        val pointers = if (stereoMode) {
            listOf(
                Offset(cursor.x * halfWidth, cursor.y * size.height),
                Offset(halfWidth + cursor.x * halfWidth, cursor.y * size.height)
            )
        } else {
            listOf(Offset(cursor.x * size.width, cursor.y * size.height))
        }
        val origins = if (stereoMode) {
            listOf(Offset(halfWidth * 0.5f, size.height * 0.5f), Offset(halfWidth * 1.5f, size.height * 0.5f))
        } else {
            listOf(Offset(halfWidth, size.height * 0.5f))
        }
        val tint = if (pinching) Color(0xFFFFD166) else Color(0xFF5CEEFF)
        pointers.forEachIndexed { index, pointer ->
            drawLine(tint.copy(alpha = 0.12f), origins[index], pointer, strokeWidth = 4.dp.toPx(), cap = StrokeCap.Round)
            drawLine(tint.copy(alpha = 0.42f), origins[index], pointer, strokeWidth = 1.dp.toPx(), cap = StrokeCap.Round)
            drawCircle(tint.copy(alpha = 0.18f), 9.dp.toPx(), pointer)
            drawCircle(tint, 3.dp.toPx(), pointer)
        }
    }
}

@Composable
private fun WindowRow(
    windows: List<SpatialWindow>,
    active: WindowKind?,
    stereoMode: Boolean,
    gazeCursor: Offset?,
    onGazeHover: (String, Boolean) -> Unit,
    installedApps: List<InstalledApp>,
    appsLoading: Boolean,
    appsError: String?,
    appMessage: String?,
    analysisFps: Float,
    browserQuery: String,
    secureSettings: SecureSettings,
    worldEnvironment: MutableState<String>,
    onWorldChange: (String) -> Unit,
    groqKey: MutableState<String>,
    deepSeekKey: MutableState<String>,
    aiProvider: String,
    onProviderChange: (String) -> Unit,
    onRefreshApps: () -> Unit,
    onAppMessage: (String?) -> Unit,
    onActive: (WindowKind) -> Unit,
    onClose: (SpatialWindow) -> Unit,
    onMove: (SpatialWindow, Float, Float) -> Unit
) {
    if (windows.isEmpty()) return
    Row(
        modifier = Modifier.fillMaxSize().padding(
            bottom = 112.dp,
            start = if (stereoMode) 42.dp else 70.dp,
            end = if (stereoMode) 42.dp else 70.dp,
            top = 18.dp
        ),
        horizontalArrangement = Arrangement.spacedBy(12.dp)
    ) {
        windows.take(3).forEachIndexed { index, window ->
            if (stereoMode && index == 1) Spacer(Modifier.width(18.dp))
            SpatialWindowView(
                window = window,
                modifier = Modifier.weight(window.scale).fillMaxHeight(),
                selected = active == window.kind,
                gazeCursor = gazeCursor,
                onGazeHover = { hovered -> onGazeHover(window.id, hovered) },
                installedApps = installedApps,
                appsLoading = appsLoading,
                appsError = appsError,
                appMessage = appMessage,
                analysisFps = analysisFps,
                scrollOffset = window.scrollOffset,
                browserQuery = browserQuery,
                secureSettings = secureSettings,
                worldEnvironment = worldEnvironment,
                onWorldChange = onWorldChange,
                groqKey = groqKey,
                deepSeekKey = deepSeekKey,
                aiProvider = aiProvider,
                onProviderChange = onProviderChange,
                onRefreshApps = onRefreshApps,
                onAppMessage = onAppMessage,
                onClick = { onActive(window.kind) },
                onClose = { onClose(window) },
                onMove = { dx, dy -> onMove(window, dx, dy) }
            )
        }
    }
}

@Composable
private fun SpatialWindowView(
    window: SpatialWindow,
    modifier: Modifier,
    selected: Boolean,
    gazeCursor: Offset?,
    onGazeHover: (Boolean) -> Unit,
    installedApps: List<InstalledApp>,
    appsLoading: Boolean,
    appsError: String?,
    appMessage: String?,
    analysisFps: Float,
    scrollOffset: Int,
    browserQuery: String,
    secureSettings: SecureSettings,
    worldEnvironment: MutableState<String>,
    onWorldChange: (String) -> Unit,
    groqKey: MutableState<String>,
    deepSeekKey: MutableState<String>,
    aiProvider: String,
    onProviderChange: (String) -> Unit,
    onRefreshApps: () -> Unit,
    onAppMessage: (String?) -> Unit,
    onClick: () -> Unit,
    onClose: () -> Unit,
    onMove: (Float, Float) -> Unit
) {
    val context = LocalContext.current
    val rootView = LocalView.current
    var windowBounds by remember(window.id) { mutableStateOf<Rect?>(null) }
    val gazePoint = gazeCursor?.let {
        Offset(it.x * rootView.width, it.y * rootView.height)
    }
    val gazeHovered = gazePoint != null && windowBounds?.contains(gazePoint) == true
    val highlighted = selected || gazeHovered
    LaunchedEffect(gazeHovered) { onGazeHover(gazeHovered) }
    DisposableEffect(window.id) {
        onDispose { onGazeHover(false) }
    }
    Surface(
        modifier = modifier.offset(window.offsetX.dp, window.offsetY.dp)
            .pinchClickTarget("window:${window.id}", permitsWindowGesture = true, onClick = onClick)
            .onGloballyPositioned { coordinates ->
            val position = coordinates.positionInWindow()
            windowBounds = Rect(
                position.x,
                position.y,
                position.x + coordinates.size.width,
                position.y + coordinates.size.height
            )
        }.shadow(
            if (highlighted) 12.dp else 4.dp,
            RoundedCornerShape(12.dp)
        ).border(
            1.dp,
            if (highlighted) Color(0xFFF0FDFF) else Color(0xAA49DDEB),
            RoundedCornerShape(12.dp)
        ).pointerInput(window.id) {
            detectDragGestures { _, drag -> onMove(drag.x, drag.y) }
        },
        color = if (highlighted) Color(0xEB17272D) else Color(0xE8111C22),
        shape = RoundedCornerShape(12.dp),
        onClick = onClick
    ) {
        Column(Modifier.fillMaxSize()) {
            Row(Modifier.fillMaxWidth().height(44.dp).padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(window.title, color = Color(0xFFEAF5F5), fontSize = 14.sp, modifier = Modifier.weight(1f))
                Text("LIVE", color = Color(0xFF65D7A5), fontSize = 9.sp)
                IconButton(
                    onClick = onClose,
                    modifier = Modifier.size(32.dp).pinchClickTarget("window-close:${window.id}", onClick = onClose)
                ) { Icon(Icons.Default.Close, contentDescription = "Close window", tint = Color(0xFF9BB0B5)) }
            }
            when (window.kind) {
                WindowKind.ASSISTANT -> Column(Modifier.fillMaxSize().padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text("SPECTER AI", color = Color(0xFF5CEEFF), fontSize = 12.sp)
                    Text("Ready for voice or text commands", color = Color(0xFFEAF5F5), fontSize = 18.sp)
                    Text("Spatial actions are available from the command dock.", color = Color(0xFF91A7AA), fontSize = 12.sp)
                }
                WindowKind.BROWSER -> BrowserView(browserQuery, scrollOffset)
                WindowKind.TELEMETRY -> Column(Modifier.fillMaxSize().padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                    Text("LIVE TELEMETRY", color = Color(0xFF5CEEFF), fontSize = 12.sp)
                    Text(Calendar.getInstance().let { String.format("%02d:%02d", it.get(Calendar.HOUR_OF_DAY), it.get(Calendar.MINUTE)) }, color = Color(0xFFEAF5F5), fontSize = 28.sp)
                    Text("ANALYSIS ${analysisFps.toInt()} FPS · ${if (analysisFps > 0f) "CAMERA LIVE" else "STARTING"}", color = Color(0xFF91A7AA), fontSize = 11.sp)
                }
                WindowKind.CINEMA -> CinemaView(context as Activity)
                WindowKind.APPS -> AppLauncher(
                    apps = installedApps,
                    appsLoading = appsLoading,
                    appsError = appsError,
                    appMessage = appMessage,
                    scrollOffset = scrollOffset,
                    gazeCursor = gazeCursor,
                    onRefresh = onRefreshApps,
                    onLaunch = { app ->
                        try {
                            onAppMessage((context as DualEyeSpatialActivity)
                                .launchInstalledApp(app.packageName, app.label)
                            )
                        } catch (error: android.content.ActivityNotFoundException) {
                            onAppMessage("Could not launch ${app.label}: ${error.message ?: "launch activity is unavailable"}")
                        } catch (error: SecurityException) {
                            onAppMessage("Could not launch ${app.label}: ${error.message ?: "launch permission was denied"}")
                        }
                    }
                )
                WindowKind.SETTINGS -> SurfaceSettings(secureSettings, groqKey, deepSeekKey, aiProvider, onProviderChange, scrollOffset, worldEnvironment, onWorldChange)
            }
        }
    }
}

@Composable
private fun BrowserView(query: String, scrollOffset: Int) {
    var url by remember(query) {
        mutableStateOf(if (query.isBlank()) "https://www.google.com" else "https://www.google.com/search?q=${Uri.encode(query)}")
    }
    var address by remember { mutableStateOf(url) }
    var webView by remember { mutableStateOf<WebView?>(null) }
    var appliedScrollOffset by remember { mutableStateOf(0) }
    LaunchedEffect(scrollOffset) {
        val delta = scrollOffset - appliedScrollOffset
        if (delta != 0) webView?.scrollBy(0, delta)
        appliedScrollOffset = scrollOffset
    }
    LaunchedEffect(url) { address = url }
    Column(Modifier.fillMaxSize()) {
        Row(Modifier.fillMaxWidth().padding(horizontal = 8.dp), verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = { webView?.goBack() }, modifier = Modifier.size(38.dp)) { Icon(Icons.AutoMirrored.Filled.ArrowBack, null, tint = Color(0xFFB6C8CA)) }
            OutlinedTextField(address, { address = it }, modifier = Modifier.weight(1f).height(44.dp), singleLine = true)
            IconButton(onClick = { url = normalizeUrl(address) }, modifier = Modifier.size(38.dp)) { Icon(Icons.Default.Search, null, tint = Color(0xFF66E5E8)) }
        }
        AndroidView(
            factory = { ctx ->
                WebView(ctx).apply {
                    webViewClient = WebViewClient()
                    settings.javaScriptEnabled = true
                    settings.domStorageEnabled = true
                    settings.cacheMode = WebSettings.LOAD_DEFAULT
                    loadUrl(url)
                    webView = this
                }
            },
            update = { view ->
                if (view.url != url) view.loadUrl(url)
                webView = view
            },
            modifier = Modifier.fillMaxSize()
        )
    }
}

@Composable
private fun CinemaView(activity: Activity) {
    val mediaUri = remember { mutableStateOf<Uri?>(null) }
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) {
            runCatching {
                activity.contentResolver.takePersistableUriPermission(
                uri,
                    android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION
                )
            }
            mediaUri.value = uri
        }
    }

    if (mediaUri.value == null) {
        Box(Modifier.fillMaxSize().background(Color(0xFF030708)), contentAlignment = Alignment.Center) {
            Surface(onClick = { picker.launch(arrayOf("video/*", "image/*")) }, color = Color(0xFF142428), shape = RoundedCornerShape(8.dp)) {
                Column(Modifier.padding(24.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                    Icon(Icons.Default.Movie, null, tint = Color(0xFF66E5E8), modifier = Modifier.size(42.dp))
                    Spacer(Modifier.height(8.dp))
                    Text("Choose local media", color = Color(0xFFEAF5F5))
                    Text("Video or image with system file picker", color = Color(0xFF91A7AA), fontSize = 12.sp)
                }
            }
        }
    } else {
        val mime = activity.contentResolver.getType(mediaUri.value!!).orEmpty()
        if (mime.startsWith("image/")) {
            AndroidView(
                factory = { ctx -> ImageView(ctx).apply { scaleType = ImageView.ScaleType.FIT_CENTER } },
                update = { view -> view.setImageURI(mediaUri.value) },
                modifier = Modifier.fillMaxSize()
            )
        } else {
            AndroidView(
                factory = { ctx ->
                    val player = ExoPlayer.Builder(ctx).build().apply {
                        setMediaItem(MediaItem.fromUri(mediaUri.value!!))
                        prepare()
                        playWhenReady = true
                    }
                    PlayerView(ctx).apply { this.player = player }
                },
                onRelease = { view -> view.player?.release(); view.player = null },
                modifier = Modifier.fillMaxSize()
            )
        }
    }
}

@Composable
@OptIn(ExperimentalFoundationApi::class)
private fun AppLauncher(
    apps: List<InstalledApp>,
    appsLoading: Boolean,
    appsError: String?,
    appMessage: String?,
    scrollOffset: Int,
    gazeCursor: Offset?,
    onRefresh: () -> Unit,
    onLaunch: (InstalledApp) -> Unit
) {
    var search by remember { mutableStateOf("") }
    val gridState = rememberLazyGridState()
    var appliedScrollOffset by remember { mutableStateOf(scrollOffset) }
    LaunchedEffect(scrollOffset) {
        gridState.animateScrollBy((scrollOffset - appliedScrollOffset).toFloat())
        appliedScrollOffset = scrollOffset
    }
    val filteredApps = remember(apps, search) {
        apps.filter { it.label.contains(search, ignoreCase = true) }
    }
    Column(Modifier.fillMaxSize().padding(8.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            OutlinedTextField(
                value = search,
                onValueChange = { search = it },
                modifier = Modifier.weight(1f).height(54.dp),
                singleLine = true,
                label = { Text("Search installed apps", fontSize = 11.sp) }
            )
            Button(onClick = onRefresh, enabled = !appsLoading) {
                Text(if (appsLoading) "Loading..." else "Refresh Apps", fontSize = 10.sp)
            }
        }
        Spacer(Modifier.height(6.dp))
        Surface(color = Color(0xFF142428), shape = RoundedCornerShape(16.dp)) {
            Text(
                "Apps Detected: ${apps.size}",
                color = Color(0xFF66E5E8),
                fontSize = 11.sp,
                modifier = Modifier.padding(horizontal = 10.dp, vertical = 5.dp)
            )
        }
        if (appsError != null) {
            Text("Unable to load installed apps: $appsError", color = Color(0xFFFF8A80), fontSize = 11.sp)
        }
        if (appMessage != null) {
            Text(appMessage, color = Color(0xFF91A7AA), fontSize = 10.sp, maxLines = 2)
        }
        if (appsLoading && apps.isEmpty()) {
            Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.Center) {
                CircularProgressIndicator(color = Color(0xFF66E5E8), modifier = Modifier.size(28.dp))
            }
        } else if (filteredApps.isEmpty()) {
            Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.Center) {
                Text(
                    if (apps.isEmpty()) "No launcher apps were found" else "No apps match \"$search\"",
                    color = Color(0xFF91A7AA),
                    fontSize = 12.sp
                )
            }
        } else {
            LazyVerticalGrid(
                columns = GridCells.Adaptive(minSize = 104.dp),
                state = gridState,
                modifier = Modifier.weight(1f).fillMaxWidth(),
                contentPadding = PaddingValues(horizontal = 4.dp, vertical = 8.dp),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp)
            ) {
                items(filteredApps, key = { it.packageName }) { app ->
                    val view = LocalView.current
                    var tileBounds by remember(app.packageName) { mutableStateOf<Rect?>(null) }
                    val gazePoint = gazeCursor?.let {
                        Offset(it.x * view.width, it.y * view.height)
                    }
                    val gazeHighlighted = gazePoint != null && tileBounds?.contains(gazePoint) == true
                    Surface(
                        onClick = { onLaunch(app) },
                        color = if (gazeHighlighted) Color(0xED24515B) else Color(0xDD172A30),
                        shape = RoundedCornerShape(12.dp),
                        modifier = Modifier.fillMaxWidth().height(112.dp)
                            .shadow(if (gazeHighlighted) 8.dp else 2.dp, RoundedCornerShape(12.dp))
                            .onGloballyPositioned { coordinates ->
                                val position = coordinates.positionInWindow()
                                tileBounds = Rect(
                                    position.x,
                                    position.y,
                                    position.x + coordinates.size.width,
                                    position.y + coordinates.size.height
                                )
                            }
                            .border(
                                1.dp,
                                if (gazeHighlighted) Color(0xFFF0FDFF) else Color(0xAA49DDEB),
                                RoundedCornerShape(12.dp)
                            ).pinchClickTarget("installed-app:${app.packageName}") { onLaunch(app) }
                    ) {
                        Column(
                            Modifier.fillMaxSize().padding(6.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                            verticalArrangement = Arrangement.Center
                        ) {
                            Image(
                                bitmap = app.icon,
                                contentDescription = app.label,
                                modifier = Modifier.size(46.dp)
                            )
                            Spacer(Modifier.height(4.dp))
                            Text(
                                app.label,
                                color = Color(0xFFEAF5F5),
                                fontSize = 12.sp,
                                maxLines = 2,
                                textAlign = androidx.compose.ui.text.style.TextAlign.Center
                            )
                        }
                    }
                }
            }
        }
    }
}

private suspend fun loadInstalledApps(context: Context): List<InstalledApp> = withContext(Dispatchers.IO) {
    val packageManager = context.packageManager
    val launcherIntent = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
    packageManager.queryIntentActivities(launcherIntent, 0)
        .asSequence()
        .filter { it.activityInfo.packageName != context.packageName }
        .distinctBy { it.activityInfo.packageName }
        .map { resolveInfo ->
            InstalledApp(
                packageName = resolveInfo.activityInfo.packageName,
                label = resolveInfo.loadLabel(packageManager).toString(),
                icon = resolveInfo.loadIcon(packageManager).toImageBitmap()
            )
        }
        .sortedBy { it.label.lowercase() }
        .toList()
}

private fun Drawable.toImageBitmap(): ImageBitmap {
    val bitmap = Bitmap.createBitmap(96, 96, Bitmap.Config.ARGB_8888)
    val canvas = Canvas(bitmap)
    setBounds(0, 0, canvas.width, canvas.height)
    draw(canvas)
    return bitmap.asImageBitmap()
}

@Composable
@OptIn(ExperimentalFoundationApi::class)
private fun SurfaceSettings(
    secureSettings: SecureSettings,
    groqKey: MutableState<String>,
    deepSeekKey: MutableState<String>,
    aiProvider: String,
    onProviderChange: (String) -> Unit,
    scrollOffset: Int,
    worldEnvironment: MutableState<String>,
    onWorldChange: (String) -> Unit
) {
    val settingsScrollState = rememberScrollState()
    var appliedScrollOffset by remember { mutableStateOf(scrollOffset) }
    LaunchedEffect(scrollOffset) {
        settingsScrollState.animateScrollBy((scrollOffset - appliedScrollOffset).toFloat())
        appliedScrollOffset = scrollOffset
    }
    Column(Modifier.fillMaxSize().verticalScroll(settingsScrollState).padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Text("World Environment", color = Color(0xFFEAF5F5), fontSize = 18.sp)
        val worlds = listOf(
            SecureSettings.WORLD_AR_PASSTHROUGH to "AR Passthrough\nالعالم الحقيقي",
            "NEBULA_SPACE" to "Nebula Space\nالفضاء السديمي",
            "CYBER_GRID" to "Cyber Grid\nالمدينة الرقمية",
            "ZEN_HORIZON" to "Zen Horizon\nأفق الهدوء"
        )
        worlds.chunked(2).forEach { row ->
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
                row.forEach { (id, label) ->
                    Button(
                        onClick = { onWorldChange(id) },
                        modifier = Modifier.weight(1f).heightIn(min = 58.dp)
                            .pinchClickTarget("world:$id") { onWorldChange(id) },
                        colors = ButtonDefaults.buttonColors(
                            containerColor = if (worldEnvironment.value == id) Color(0xFF176D74) else Color(0xFF1A2A30),
                            contentColor = Color(0xFFEAF5F5)
                        )
                    ) { Text(label, maxLines = 2) }
                }
            }
        }
        Text("AI Setup", color = Color(0xFFEAF5F5), fontSize = 18.sp)
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Button(
                onClick = { onProviderChange("groq") },
                modifier = Modifier.pinchClickTarget("provider:groq") { onProviderChange("groq") }
            ) { Text(if (aiProvider == "groq") "Groq · Active" else "Groq") }
            Button(
                onClick = { onProviderChange("deepseek") },
                modifier = Modifier.pinchClickTarget("provider:deepseek") { onProviderChange("deepseek") }
            ) { Text(if (aiProvider == "deepseek") "DeepSeek · Active" else "DeepSeek") }
        }
        OutlinedTextField(
            value = groqKey.value,
            onValueChange = { groqKey.value = it; secureSettings.groqApiKey = it },
            label = { Text("Groq API key") },
            placeholder = { Text("gsk_...") },
            singleLine = true,
            visualTransformation = androidx.compose.ui.text.input.PasswordVisualTransformation(),
            modifier = Modifier.fillMaxWidth()
        )
        OutlinedTextField(
            value = deepSeekKey.value,
            onValueChange = { deepSeekKey.value = it; secureSettings.deepSeekApiKey = it },
            label = { Text("DeepSeek API key") },
            placeholder = { Text("sk-...") },
            singleLine = true,
            visualTransformation = androidx.compose.ui.text.input.PasswordVisualTransformation(),
            modifier = Modifier.fillMaxWidth()
        )
        Text(
            if (secureSettings.hasAiKey) "Keys are stored encrypted on this device." else "Add a provider key to enable text and AI commands. Voice transcription requires Groq.",
            color = Color(0xFF91A7AA),
            fontSize = 12.sp
        )
        Spacer(Modifier.height(8.dp))
        Text("Spatial System", color = Color(0xFFEAF5F5))
        Text("CameraX passthrough with smoothed 3-DoF rotation tracking", color = Color(0xFF91A7AA), fontSize = 12.sp)
    }
}

@Composable
private fun ImmersiveWorldBackground(world: String, gyroRotation: Offset) {
    val animation = rememberInfiniteTransition(label = "world-motion")
    val progress by animation.animateFloat(
        initialValue = 0f,
        targetValue = 1f,
        animationSpec = infiniteRepeatable(tween(18_000, easing = LinearEasing), RepeatMode.Restart),
        label = "world-progress"
    )
    Canvas(Modifier.fillMaxSize()) {
        val yaw = (gyroRotation.x * size.width * 0.035f).coerceIn(-size.width * 0.08f, size.width * 0.08f)
        val pitch = (gyroRotation.y * size.height * 0.035f).coerceIn(-size.height * 0.06f, size.height * 0.06f)
        when (world) {
            "NEBULA_SPACE" -> {
                drawRect(Brush.verticalGradient(listOf(Color(0xFF081322), Color(0xFF26143D), Color(0xFF080D1C))))
                drawCircle(Color(0x223EA9C9), size.minDimension * 0.34f, Offset(size.width * 0.27f + yaw, size.height * 0.36f + pitch))
                drawCircle(Color(0x223C2869), size.minDimension * 0.29f, Offset(size.width * 0.72f + yaw * 0.55f, size.height * 0.59f + pitch))
                repeat(120) { index ->
                    val depth = (index % 9 + 1) / 9f
                    val baseX = ((index * 7919 % 1000) / 1000f) * size.width
                    val x = ((baseX + yaw * depth + size.width * progress * depth * 0.08f) % size.width + size.width) % size.width
                    val y = ((index * 3571 % 1000) / 1000f) * size.height + pitch * depth
                    drawCircle(Color(0xFFBDEEFF).copy(alpha = 0.35f + depth * 0.55f), (0.7f + depth * 1.6f).dp.toPx(), Offset(x, y))
                }
            }
            "CYBER_GRID" -> {
                drawRect(Brush.verticalGradient(listOf(Color(0xFF07111D), Color(0xFF10263A), Color(0xFF061018))))
                val horizon = size.height * 0.38f + pitch
                val centerX = size.width * 0.5f + yaw
                for (line in -12..12) {
                    val bottomX = size.width * (line + 12) / 24f
                    drawLine(Color(0x7751EFFF), Offset(centerX + (bottomX - centerX) * 0.04f, horizon), Offset(bottomX, size.height), strokeWidth = 1.dp.toPx())
                }
                for (line in 0..15) {
                    val depth = line / 15f
                    val y = horizon + depth * depth * size.height * 0.62f + progress * 12f
                    if (y <= size.height) drawLine(Color(0x9951DDE9).copy(alpha = 0.22f + depth * 0.55f), Offset(0f, y), Offset(size.width, y), strokeWidth = 1.dp.toPx())
                }
                drawLine(Color(0xAA55F4FF), Offset(0f, horizon), Offset(size.width, horizon), strokeWidth = 2.dp.toPx())
            }
            "ZEN_HORIZON" -> {
                drawRect(Brush.verticalGradient(listOf(Color(0xFF77B8C6), Color(0xFFB8D7D0), Color(0xFFEBC79E))))
                drawCircle(Color(0x66FFF1C2), size.minDimension * 0.11f, Offset(size.width * 0.72f + yaw * 0.3f, size.height * 0.3f + pitch * 0.2f))
                repeat(4) { cloud ->
                    val x = size.width * (0.12f + cloud * 0.25f) + yaw * (0.25f + cloud * 0.1f) + sin(progress * 6.28f + cloud) * 14f
                    val y = size.height * (0.25f + (cloud % 2) * 0.13f) + pitch * 0.25f
                    drawOval(Color(0x44FFFFFF), topLeft = Offset(x, y), size = androidx.compose.ui.geometry.Size(size.width * 0.15f, size.height * 0.035f))
                    drawOval(Color(0x33FFFFFF), topLeft = Offset(x + 18f, y - 10f), size = androidx.compose.ui.geometry.Size(size.width * 0.08f, size.height * 0.04f))
                }
                val farHills = Path().apply {
                    moveTo(0f, size.height * 0.72f + pitch)
                    cubicTo(size.width * 0.24f + yaw, size.height * 0.56f + pitch, size.width * 0.34f + yaw, size.height * 0.84f, size.width * 0.58f, size.height * 0.68f)
                    cubicTo(size.width * 0.78f, size.height * 0.55f, size.width * 0.86f + yaw, size.height * 0.76f, size.width, size.height * 0.63f + pitch)
                    lineTo(size.width, size.height)
                    lineTo(0f, size.height)
                    close()
                }
                drawPath(farHills, Color(0xFF507D75))
                val nearHills = Path().apply {
                    moveTo(0f, size.height * 0.79f)
                    cubicTo(size.width * 0.22f - yaw, size.height * 0.66f, size.width * 0.43f, size.height * 0.86f, size.width * 0.62f, size.height * 0.75f)
                    cubicTo(size.width * 0.81f, size.height * 0.65f, size.width * 0.9f, size.height * 0.82f, size.width, size.height * 0.73f)
                    lineTo(size.width, size.height)
                    lineTo(0f, size.height)
                    close()
                }
                drawPath(nearHills, Color(0xFF365D5B))
            }
            else -> drawRect(Color(0xFF020506))
        }
    }
}

@Composable
private fun ControlDock(
    modifier: Modifier,
    ipd: MutableFloatState,
    environment: MutableState<String>,
    stereoMode: MutableState<Boolean>,
    lensWarp: MutableState<Boolean>,
    handCount: Int,
    analysisFps: Float,
    assistantStatus: String,
    hasAiKey: Boolean,
    onRecenter: () -> Unit,
    onOpen: (WindowKind) -> Unit,
    onVoice: () -> Unit,
    onTextCommand: (String) -> Unit
) {
    var command by remember { mutableStateOf("") }
    val time = remember { mutableStateOf(Calendar.getInstance().let { String.format("%02d:%02d", it.get(Calendar.HOUR_OF_DAY), it.get(Calendar.MINUTE)) }) }
    val context = LocalContext.current
    val batteryPercent = remember {
        val battery = context.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
        val level = battery?.getIntExtra(android.os.BatteryManager.EXTRA_LEVEL, -1) ?: -1
        val scale = battery?.getIntExtra(android.os.BatteryManager.EXTRA_SCALE, -1) ?: -1
        if (level >= 0 && scale > 0) (level * 100 / scale) else -1
    }
    val thermal = remember { readCpuTemperature(context) }
    Row(
        modifier = modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(bottom = 18.dp).background(Color(0xD9142529), RoundedCornerShape(12.dp)).border(1.dp, Color(0x775CAFB4), RoundedCornerShape(12.dp)).height(72.dp).padding(horizontal = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(4.dp)
    ) {
        Text(time.value, color = Color(0xFFEAF5F5), fontSize = 16.sp)
        IconButton(onClick = onRecenter, modifier = Modifier.pinchClickTarget("dock:recenter", onClick = onRecenter)) {
            Icon(Icons.Default.CenterFocusStrong, null, tint = if (environment.value == "passthrough") Color(0xFF66E5E8) else Color(0xFFE0EFEF))
        }
        IconButton(
            onClick = { stereoMode.value = !stereoMode.value },
            modifier = Modifier.pinchClickTarget("dock:stereo") { stereoMode.value = !stereoMode.value }
        ) {
            Icon(Icons.Default.Sensors, contentDescription = if (stereoMode.value) "Switch to Handheld AR Mode" else "Switch to Headset Stereo Mode", tint = if (stereoMode.value) Color(0xFF5CEEFF) else Color(0xFFB8CFD1))
        }
        if (stereoMode.value) IconButton(
            onClick = { lensWarp.value = !lensWarp.value },
            modifier = Modifier.pinchClickTarget("dock:lens") { lensWarp.value = !lensWarp.value }
        ) {
            Icon(Icons.Default.Tune, contentDescription = "Toggle lens warp", tint = if (lensWarp.value) Color(0xFF5CEEFF) else Color(0xFFB8CFD1))
        }
        IconButton(onClick = { onOpen(WindowKind.BROWSER) }, modifier = Modifier.pinchClickTarget("dock:browser") { onOpen(WindowKind.BROWSER) }) { Icon(Icons.Default.Search, null, tint = Color(0xFFB8CFD1)) }
        IconButton(onClick = { onOpen(WindowKind.CINEMA) }, modifier = Modifier.pinchClickTarget("dock:cinema") { onOpen(WindowKind.CINEMA) }) { Icon(Icons.Default.Movie, null, tint = Color(0xFFB8CFD1)) }
        IconButton(onClick = { onOpen(WindowKind.APPS) }, modifier = Modifier.pinchClickTarget("dock:apps") { onOpen(WindowKind.APPS) }) { Icon(Icons.Default.Apps, null, tint = Color(0xFFB8CFD1)) }
        IconButton(onClick = { onOpen(WindowKind.SETTINGS) }, modifier = Modifier.pinchClickTarget("dock:settings") { onOpen(WindowKind.SETTINGS) }) { Icon(Icons.Default.Settings, null, tint = Color(0xFFB8CFD1)) }
        Surface(onClick = onVoice, color = Color(0xFF66E5E8), shape = RoundedCornerShape(50), modifier = Modifier.size(52.dp).pinchClickTarget("dock:voice", onClick = onVoice)) {
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) { Icon(Icons.Default.Mic, contentDescription = "Speak", tint = Color(0xFF071115)) }
        }
        OutlinedTextField(
            value = command,
            onValueChange = { command = it },
            modifier = Modifier.width(150.dp).height(54.dp),
            singleLine = true,
            placeholder = { Text("Text command", fontSize = 10.sp) }
        )
        IconButton(
            onClick = { onTextCommand(command); command = "" },
            enabled = command.isNotBlank(),
            modifier = Modifier.pinchClickTarget("dock:send") { if (command.isNotBlank()) { onTextCommand(command); command = "" } }
        ) {
            Icon(Icons.Default.Send, contentDescription = "Send command", tint = Color(0xFF5CEEFF))
        }
        Text(if (hasAiKey) assistantStatus else "No AI key", color = if (hasAiKey) Color(0xFF91A7AA) else Color(0xFFE7B85C), fontSize = 9.sp, maxLines = 1)
        Text("${if (stereoMode.value) "STEREO" else "HANDHELD"} · ${handCount}H", color = Color(0xFF65D7A5), fontSize = 9.sp)
        Text("$batteryPercent% · ${thermal}°C · ${analysisFps.toInt()} FPS", color = Color(0xFF91A7AA), fontSize = 9.sp)
        if (stereoMode.value) {
            Text("IPD ${ipd.floatValue.toInt()}", color = Color(0xFF91A7AA), fontSize = 9.sp)
            Slider(value = ipd.floatValue, onValueChange = { ipd.floatValue = it }, valueRange = 54f..74f, modifier = Modifier.width(80.dp))
        }
    }
    }
}

private fun openWindow(windows: MutableState<List<SpatialWindow>>, kind: WindowKind) {
    val title = when (kind) {
        WindowKind.ASSISTANT -> "Specter AI"
        WindowKind.BROWSER -> "Specter Browser"
        WindowKind.TELEMETRY -> "System Telemetry"
        WindowKind.CINEMA -> "Media Cinema"
        WindowKind.APPS -> "App Launcher"
        WindowKind.SETTINGS -> "System Settings"
    }
    if (windows.value.none { it.kind == kind }) {
        val current = windows.value
        if (current.size >= 3) windows.value = current.drop(1) + SpatialWindow(kind.name, title, kind)
        else windows.value = current + SpatialWindow(kind.name, title, kind)
    }
}

private fun readCpuTemperature(context: Context): Int {
    return runCatching {
        val candidates = listOf(
            "/sys/class/thermal/thermal_zone0/temp",
            "/sys/class/hwmon/hwmon0/temp1_input",
            "/sys/devices/system/cpu/cpu0/cpufreq/cpu_temp"
        )
        candidates.asSequence().mapNotNull { path ->
            runCatching { java.io.File(path).takeIf { it.canRead() }?.readText()?.trim()?.toIntOrNull() }.getOrNull()
        }.firstOrNull()?.let { if (it > 1000) it / 1000 else it } ?: 0
    }.getOrDefault(0)
}

private fun normalizeUrl(address: String): String {
    val trimmed = address.trim()
    return if (trimmed.startsWith("http://") || trimmed.startsWith("https://")) trimmed
    else if (trimmed.contains(".") && !trimmed.contains(" ")) "https://$trimmed"
    else "https://www.google.com/search?q=${Uri.encode(trimmed)}"
}
