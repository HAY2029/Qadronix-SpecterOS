package com.qadronix.specteros

import android.content.Intent
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.ui.graphics.Color
import android.Manifest
import android.content.pm.PackageManager
import androidx.core.content.ContextCompat
import com.qadronix.specteros.config.SpecterConfig
import com.qadronix.specteros.guard.DiagnosticState
import com.qadronix.specteros.guard.HardwareDiagnosticManager
import com.qadronix.specteros.guard.SecureSettings
import com.qadronix.specteros.guard.SystemGuardScreen
import com.qadronix.specteros.spatial.DualEyeSpatialActivity

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.statusBarColor = android.graphics.Color.TRANSPARENT
        window.navigationBarColor = android.graphics.Color.TRANSPARENT

        val secureSettings = SecureSettings(this)
        val requiredPermissionsReady = ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED
        val noRequiredDiagnostics = HardwareDiagnosticManager(this).inspect()
            .none { it.state == DiagnosticState.REQUIRED }

        if (SpecterConfig.AUTO_SKIP_GUARD_IF_READY && secureSettings.hasGroqKey && requiredPermissionsReady && noRequiredDiagnostics) {
            startActivity(Intent(this, DualEyeSpatialActivity::class.java))
            finish()
            return
        }

        setContent {
            MaterialTheme(colorScheme = darkColorScheme(
                primary = Color(0xFF66E5E8),
                secondary = Color(0xFFB7D7DC),
                background = Color(0xFF071115),
                surface = Color(0xFF101D22)
            )) {
                SystemGuardScreen {
                    startActivity(Intent(this, DualEyeSpatialActivity::class.java))
                }
            }
        }
    }
}