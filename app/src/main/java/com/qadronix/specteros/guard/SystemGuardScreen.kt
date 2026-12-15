package com.qadronix.specteros.guard

import android.Manifest
import android.app.Activity
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.qadronix.specteros.config.SpecterConfig
import com.qadronix.specteros.voice.SpecterVoiceEngine
import kotlinx.coroutines.delay

@Composable
fun SystemGuardScreen(onContinue: () -> Unit) {
    val context = LocalContext.current
    val activity = context as Activity
    val lifecycleOwner = LocalLifecycleOwner.current
    val manager = remember { HardwareDiagnosticManager(context) }
    val secureSettings = remember { SecureSettings(context) }
    var diagnostics by remember { mutableStateOf(manager.inspect()) }
    var groqKey by remember { mutableStateOf(secureSettings.groqApiKey) }
    var fishKey by remember { mutableStateOf(secureSettings.fishAudioApiKey) }
    var installRequested by remember { mutableStateOf(false) }
    var voiceMessage by remember { mutableStateOf("") }
    var countdown by remember { mutableStateOf(3) }
    var countdownPaused by remember { mutableStateOf(false) }
    val permissions = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        diagnostics = manager.inspect()
    }
    val voiceEngine = remember { SpecterVoiceEngine(context, secureSettings) }

    LaunchedEffect(lifecycleOwner) {
        val observer = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_RESUME) diagnostics = manager.inspect()
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        lifecycleOwner.lifecycle.addObserver(object : LifecycleEventObserver {
            override fun onStateChanged(source: androidx.lifecycle.LifecycleOwner, event: Lifecycle.Event) {
                if (event == Lifecycle.Event.ON_DESTROY) lifecycleOwner.lifecycle.removeObserver(observer)
            }
        })
    }

    val readyToEnter = diagnostics.none { it.state == DiagnosticState.REQUIRED } && secureSettings.hasGroqKey

    LaunchedEffect(readyToEnter, countdownPaused) {
        if (SpecterConfig.AUTO_SKIP_GUARD_IF_READY && readyToEnter && !countdownPaused) {
            countdown = 3
            while (countdown > 0) {
                delay(1000)
                countdown -= 1
            }
            onContinue()
        }
    }
    Column(
        modifier = Modifier.fillMaxSize().background(Color(0xFF071115)).padding(horizontal = 24.dp, vertical = 18.dp),
        verticalArrangement = Arrangement.Center
    ) {
        Text("QADRONIX  /  SPECTEROS", color = Color(0xFF66E5E8), fontSize = 12.sp, letterSpacing = 2.sp)
        Spacer(Modifier.height(8.dp))
        Text("System readiness", color = Color(0xFFF2FAFA), fontSize = 30.sp)
        Text("Device diagnostics and access", color = Color(0xFF9BB0B5), fontSize = 14.sp)
        Spacer(Modifier.height(14.dp))
        Card(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(14.dp),
            colors = CardDefaults.cardColors(containerColor = Color(0xD91B2B30))
        ) {
            LazyColumn(modifier = Modifier.fillMaxWidth().padding(10.dp), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                items(diagnostics, key = { it.id }) { item ->
                    DiagnosticRow(item) { action ->
                        when (action) {
                            "Grant" -> permissions.launch(requiredPermissions())
                            "Install" -> {
                                installRequested = manager.requestArCoreInstall(activity, installRequested) || installRequested
                                diagnostics = manager.inspect()
                            }
                            "Overlay" -> activity.startActivity(Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:${context.packageName}")))
                            "Settings" -> activity.startActivity(Intent(Settings.ACTION_MANAGE_WRITE_SETTINGS, Uri.parse("package:${context.packageName}")))
                        }
                    }
                }
            }
        }
        Spacer(Modifier.height(12.dp))
        Text("SPECTER AI CREDENTIALS", color = Color(0xFF66E5E8), fontSize = 11.sp, letterSpacing = 1.5.sp)
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
            OutlinedTextField(
                value = groqKey,
                onValueChange = { groqKey = it; secureSettings.groqApiKey = it },
                modifier = Modifier.weight(1f),
                label = { Text("Groq API key") },
                singleLine = true,
                visualTransformation = PasswordVisualTransformation(),
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password)
            )
            OutlinedTextField(
                value = fishKey,
                onValueChange = { fishKey = it; secureSettings.fishAudioApiKey = it },
                modifier = Modifier.weight(1f),
                label = { Text("Fish Audio key (optional)") },
                singleLine = true,
                visualTransformation = PasswordVisualTransformation(),
                keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Password)
            )
        }
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            TextButton(onClick = {
                voiceMessage = "Testing built-in voice…"
                voiceEngine.speak("Specter systems are ready.") { voiceMessage = "Voice test complete" }
            }) { Text("Test Specter Voice") }
            Text(voiceMessage, color = Color(0xFF9BB0B5), fontSize = 12.sp)
        }
        if (readyToEnter && SpecterConfig.AUTO_SKIP_GUARD_IF_READY) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                Text(if (countdownPaused) "Auto-launch paused" else "Entering Spatial Desktop in $countdown", color = Color(0xFF65D7A5), fontSize = 12.sp)
                TextButton(onClick = { countdownPaused = true }) { Text("Pause / Configure") }
            }
        }
        Spacer(Modifier.height(8.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp), modifier = Modifier.fillMaxWidth()) {
            TextButton(onClick = {
                countdownPaused = true
                permissions.launch(requiredPermissions())
                if (!Settings.canDrawOverlays(context)) {
                    activity.startActivity(Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:${context.packageName}")))
                }
                if (!Settings.System.canWrite(context)) {
                    activity.startActivity(Intent(Settings.ACTION_MANAGE_WRITE_SETTINGS, Uri.parse("package:${context.packageName}")))
                }
            }) { Text("Grant All Permissions") }
        }
        Button(
            onClick = onContinue,
            enabled = readyToEnter,
            modifier = Modifier.fillMaxWidth().height(52.dp),
            colors = ButtonDefaults.buttonColors(containerColor = Color(0xFF66E5E8), contentColor = Color(0xFF071115)),
            shape = RoundedCornerShape(10.dp)
        ) { Text("Enter Spatial Desktop") }
    }
}

@Composable
private fun DiagnosticRow(item: DiagnosticItem, onAction: (String) -> Unit) {
    val stateColor = when (item.state) {
        DiagnosticState.READY -> Color(0xFF65D7A5)
        DiagnosticState.OPTIONAL -> Color(0xFFE7B85C)
        DiagnosticState.REQUIRED -> Color(0xFFFF7373)
    }
    Row(
        modifier = Modifier.fillMaxWidth().padding(horizontal = 10.dp, vertical = 7.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(10.dp)
    ) {
        Spacer(Modifier.size(8.dp).background(stateColor, RoundedCornerShape(50)))
        Column(Modifier.weight(1f)) {
            Text(item.title, color = Color(0xFFE9F3F4), fontSize = 14.sp)
            Text(item.detail, color = Color(0xFF9BB0B5), fontSize = 11.sp, lineHeight = 14.sp)
        }
        item.action?.let { label ->
            TextButton(onClick = { onAction(when (item.id) { "arcore" -> "Install"; "overlay" -> "Overlay"; "settings" -> "Settings"; else -> label }) }) {
                Text(label, color = stateColor)
            }
        }
    }
}

private fun requiredPermissions(): Array<String> = buildList {
    add(Manifest.permission.CAMERA)
    add(Manifest.permission.RECORD_AUDIO)
    if (Build.VERSION.SDK_INT >= 33) {
        add(Manifest.permission.READ_MEDIA_IMAGES)
        add(Manifest.permission.READ_MEDIA_VIDEO)
    } else add(Manifest.permission.READ_EXTERNAL_STORAGE)
}.toTypedArray()