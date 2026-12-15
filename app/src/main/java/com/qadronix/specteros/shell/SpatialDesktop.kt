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
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.gestures.detectDragGestures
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
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Slider
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.MutableFloatState
import androidx.compose.runtime.MutableState
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.getValue
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import com.qadronix.specteros.voice.SpecterAction
import com.qadronix.specteros.voice.SpecterActionExecutor
import com.qadronix.specteros.voice.SpecterVoiceEngine
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.CancellationException
import java.util.Calendar
import androidx.media3.common.MediaItem
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.ui.PlayerView
import com.qadronix.specteros.spatial.DualEyeSpatialActivity

private data class SpatialWindow(
    val id: String,
    val title: String,
    val kind: WindowKind,
    val offsetX: Float = 0f,
    val offsetY: Float = 0f
)
private enum class WindowKind { BROWSER, CINEMA, APPS, SETTINGS }
private data class InstalledApp(
    val packageName: String,
    val label: String,
    val icon: ImageBitmap
)

@Composable
fun SpatialDesktop(
    modifier: Modifier = Modifier,
    ipd: MutableFloatState,
    environment: MutableState<String>,
    voiceEngine: SpecterVoiceEngine,
    arAvailable: Boolean,
    onHandMode: () -> Unit
) {
    val context = LocalContext.current
    val windows = remember { mutableStateOf(listOf<SpatialWindow>()) }
    var active by remember { mutableStateOf<WindowKind?>(null) }
    var orbitOffset by remember { mutableStateOf(0f) }
    val installedAppsState = remember { mutableStateOf<List<InstalledApp>>(emptyList()) }
    val appMessageState = remember { mutableStateOf<String?>(null) }
    var appsLoading by remember { mutableStateOf(false) }
    var appsError by remember { mutableStateOf<String?>(null) }
    var refreshAppsToken by remember { mutableStateOf(0) }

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
                        "Opened browser search for ${action.query}"
                    }
                    is SpecterAction.SetEnvironment -> {
                        environment.value = action.mode
                        "Environment set to ${action.mode}"
                    }
                    is SpecterAction.AdjustIpd -> {
                        ipd.floatValue = (ipd.floatValue + action.delta).coerceIn(54f, 74f)
                        "IPD adjusted to ${ipd.floatValue.toInt()} millimetres"
                    }
                }
            }
        }
    }

    Box(modifier = modifier.fillMaxSize()) {
        WindowRow(
            windows.value,
            active,
            installedApps = installedAppsState.value,
            appsLoading = appsLoading,
            appsError = appsError,
            appMessage = appMessageState.value,
            onRefreshApps = { refreshAppsToken++ },
            onAppMessage = { appMessageState.value = it },
            onActive = { kind -> active = kind },
            onClose = { window -> windows.value = windows.value.filterNot { it.id == window.id } },
            onMove = { window, dx, dy ->
                windows.value = windows.value.map { if (it.id == window.id) it.copy(offsetX = (it.offsetX + dx).coerceIn(-300f, 300f), offsetY = (it.offsetY + dy).coerceIn(-160f, 160f)) else it }
            }
        )
        ControlDock(
            modifier = Modifier.align(Alignment.BottomCenter),
            ipd = ipd,
            environment = environment,
            arAvailable = arAvailable,
            orbitOffset = orbitOffset,
            onOrbit = { orbitOffset += it },
            onOpen = { kind -> openWindow(windows, kind); active = kind },
            onVoice = {
                CoroutineScope(Dispatchers.Main).launch {
                    runCatching { voiceEngine.listenAndRespond(executor) }.onSuccess { result ->
                        voiceEngine.speak(result.response)
                    }.onFailure { voiceEngine.speak(it.message ?: "Microphone is unavailable") }
                }
            }
        )
    }
}

@Composable
private fun WindowRow(
    windows: List<SpatialWindow>,
    active: WindowKind?,
    installedApps: List<InstalledApp>,
    appsLoading: Boolean,
    appsError: String?,
    appMessage: String?,
    onRefreshApps: () -> Unit,
    onAppMessage: (String?) -> Unit,
    onActive: (WindowKind) -> Unit,
    onClose: (SpatialWindow) -> Unit,
    onMove: (SpatialWindow, Float, Float) -> Unit
) {
    if (windows.isEmpty()) return
    Row(
        modifier = Modifier.fillMaxSize().padding(bottom = 112.dp, start = 70.dp, end = 70.dp, top = 18.dp),
        horizontalArrangement = Arrangement.spacedBy(10.dp)
    ) {
        windows.take(3).forEachIndexed { index, window ->
            SpatialWindowView(
                window = window,
                modifier = Modifier.weight(1f).fillMaxHeight(),
                selected = active == window.kind,
                installedApps = installedApps,
                appsLoading = appsLoading,
                appsError = appsError,
                appMessage = appMessage,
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
    installedApps: List<InstalledApp>,
    appsLoading: Boolean,
    appsError: String?,
    appMessage: String?,
    onRefreshApps: () -> Unit,
    onAppMessage: (String?) -> Unit,
    onClick: () -> Unit,
    onClose: () -> Unit,
    onMove: (Float, Float) -> Unit
) {
    val context = LocalContext.current
    Surface(
        modifier = modifier.offset(window.offsetX.dp, window.offsetY.dp).border(1.dp, if (selected) Color(0xFF66E5E8) else Color(0x5546AAB0), RoundedCornerShape(8.dp)).pointerInput(window.id) {
            detectDragGestures { _, drag -> onMove(drag.x, drag.y) }
        },
        color = Color(0xF20C171A),
        shape = RoundedCornerShape(8.dp),
        onClick = onClick
    ) {
        Column(Modifier.fillMaxSize()) {
            Row(Modifier.fillMaxWidth().height(44.dp).padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(window.title, color = Color(0xFFEAF5F5), fontSize = 14.sp, modifier = Modifier.weight(1f))
                Text("LIVE", color = Color(0xFF65D7A5), fontSize = 9.sp)
                IconButton(onClick = onClose, modifier = Modifier.size(32.dp)) { Icon(Icons.Default.Close, contentDescription = "Close window", tint = Color(0xFF9BB0B5)) }
            }
            when (window.kind) {
                WindowKind.BROWSER -> BrowserView()
                WindowKind.CINEMA -> CinemaView(context as Activity)
                WindowKind.APPS -> AppLauncher(
                    apps = installedApps,
                    appsLoading = appsLoading,
                    appsError = appsError,
                    appMessage = appMessage,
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
                WindowKind.SETTINGS -> SurfaceSettings(ipd = null)
            }
        }
    }
}

@Composable
private fun BrowserView() {
    var url by remember { mutableStateOf("https://www.google.com") }
    var address by remember { mutableStateOf(url) }
    var webView by remember { mutableStateOf<WebView?>(null) }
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
            update = { it.loadUrl(url) },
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
private fun AppLauncher(
    apps: List<InstalledApp>,
    appsLoading: Boolean,
    appsError: String?,
    appMessage: String?,
    onRefresh: () -> Unit,
    onLaunch: (InstalledApp) -> Unit
) {
    var search by remember { mutableStateOf("") }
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
                columns = GridCells.Adaptive(minSize = 88.dp),
                modifier = Modifier.weight(1f).fillMaxWidth(),
                contentPadding = PaddingValues(vertical = 6.dp),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp)
            ) {
                items(filteredApps, key = { it.packageName }) { app ->
                    Surface(
                        onClick = { onLaunch(app) },
                        color = Color(0xFF142428),
                        shape = RoundedCornerShape(8.dp),
                        modifier = Modifier.fillMaxWidth().height(100.dp)
                    ) {
                        Column(
                            Modifier.fillMaxSize().padding(6.dp),
                            horizontalAlignment = Alignment.CenterHorizontally,
                            verticalArrangement = Arrangement.Center
                        ) {
                            Image(
                                bitmap = app.icon,
                                contentDescription = app.label,
                                modifier = Modifier.size(42.dp)
                            )
                            Spacer(Modifier.height(4.dp))
                            Text(
                                app.label,
                                color = Color(0xFFEAF5F5),
                                fontSize = 10.sp,
                                maxLines = 2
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
private fun SurfaceSettings(ipd: MutableFloatState?) {
    Column(Modifier.fillMaxSize().padding(16.dp)) {
        Text("Spatial System", color = Color(0xFFEAF5F5))
        Spacer(Modifier.height(12.dp))
        Text("Thermal mode adapts frame rate between 60 and 120 Hz", color = Color(0xFF91A7AA), fontSize = 12.sp)
        Text("ARCore fallbacks automatically to 3-DoF sensor head tracking", color = Color(0xFF91A7AA), fontSize = 12.sp)
    }
}

@Composable
private fun ControlDock(
    modifier: Modifier,
    ipd: MutableFloatState,
    environment: MutableState<String>,
    arAvailable: Boolean,
    orbitOffset: Float,
    onOrbit: (Float) -> Unit,
    onOpen: (WindowKind) -> Unit,
    onVoice: () -> Unit
) {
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
        modifier = modifier.padding(bottom = 18.dp).background(Color(0xD9142529), RoundedCornerShape(12.dp)).border(1.dp, Color(0x775CAFB4), RoundedCornerShape(12.dp)).height(72.dp).padding(horizontal = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(4.dp)
    ) {
        Text(time.value, color = Color(0xFFEAF5F5), fontSize = 16.sp)
        IconButton(onClick = { environment.value = if (environment.value == "passthrough") "cinema_dark" else "passthrough" }) {
            Icon(Icons.Default.CenterFocusStrong, null, tint = if (environment.value == "passthrough") Color(0xFF66E5E8) else Color(0xFFE0EFEF))
        }
        IconButton(onClick = { onOpen(WindowKind.BROWSER) }) { Icon(Icons.Default.Search, null, tint = Color(0xFFB8CFD1)) }
        IconButton(onClick = { onOpen(WindowKind.CINEMA) }) { Icon(Icons.Default.Movie, null, tint = Color(0xFFB8CFD1)) }
        IconButton(onClick = { onOpen(WindowKind.APPS) }) { Icon(Icons.Default.Apps, null, tint = Color(0xFFB8CFD1)) }
        IconButton(onClick = { onOpen(WindowKind.SETTINGS) }) { Icon(Icons.Default.Settings, null, tint = Color(0xFFB8CFD1)) }
        Surface(onClick = onVoice, color = Color(0xFF66E5E8), shape = RoundedCornerShape(50), modifier = Modifier.size(52.dp)) {
            Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) { Text("AI", color = Color(0xFF071115), fontSize = 14.sp) }
        }
        Text(if (arAvailable) "AR" else "3-DOF", color = if (arAvailable) Color(0xFF65D7A5) else Color(0xFFE7B85C), fontSize = 9.sp)
        Text("$batteryPercent% · ${thermal}°C", color = Color(0xFF91A7AA), fontSize = 9.sp)
        Text("MIC ON · FPS ${if (arAvailable) 120 else 60}", color = Color(0xFF65D7A5), fontSize = 9.sp)
        Text("IPD", color = Color(0xFF91A7AA), fontSize = 9.sp)
    }
}

private fun openWindow(windows: MutableState<List<SpatialWindow>>, kind: WindowKind) {
    val title = when (kind) {
        WindowKind.BROWSER -> "Specter Browser"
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
