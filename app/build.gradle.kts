import java.net.HttpURLConnection
import java.net.URL

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

val handLandmarkerModel = layout.projectDirectory.file("src/main/assets/hand_landmarker.task").asFile

val downloadMediaPipeModel = tasks.register("downloadMediaPipeModel") {
    description = "Downloads the MediaPipe hand-landmarker model into app/src/main/assets"
    group = "specteros setup"

    doLast {
        handLandmarkerModel.parentFile?.mkdirs()
        if (handLandmarkerModel.exists() && handLandmarkerModel.length() > 0L) {
            logger.lifecycle("MediaPipe hand-landmarker model already present")
            return@doLast
        }

        val modelUrl = "https://storage.googleapis.com/mediapipe-models/hand_landmarker/hand_landmarker/float16/1/hand_landmarker.task"
        val tempFile = File(handLandmarkerModel.parentFile, "hand_landmarker.task.download")
        logger.lifecycle("Downloading MediaPipe hand-landmarker model")

        var downloaded = false
        var lastError: Exception? = null
        repeat(3) { attempt ->
            if (downloaded) return@repeat
            var connection: HttpURLConnection? = null
            try {
                connection = URL(modelUrl).openConnection() as HttpURLConnection
                connection.connectTimeout = 15_000
                connection.readTimeout = 30_000
                connection.instanceFollowRedirects = true
                connection.requestMethod = "GET"
                connection.inputStream.use { input ->
                    tempFile.outputStream().use { output -> input.copyTo(output) }
                }
                if (connection.responseCode in 200..299 && tempFile.length() > 1_000_000L) {
                    tempFile.copyTo(handLandmarkerModel, overwrite = true)
                    tempFile.delete()
                    downloaded = true
                } else {
                    throw GradleException("Unexpected model response: HTTP ${connection.responseCode}, ${tempFile.length()} bytes")
                }
            } catch (error: Exception) {
                lastError = error
                tempFile.delete()
                if (attempt < 2) {
                    logger.warn("MediaPipe model download attempt ${attempt + 1} failed; retrying")
                    Thread.sleep(750L * (attempt + 1))
                }
            } finally {
                connection?.disconnect()
            }
        }

        if (!downloaded) {
            tempFile.delete()
            logger.warn("MediaPipe model download failed after 3 attempts: ${lastError?.message}. Offline runtime cache remains available.")
        }
    }
}

tasks.named("preBuild") {
    dependsOn(downloadMediaPipeModel)
}

android {
    namespace = "com.qadronix.specteros"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.qadronix.specteros"
        minSdk = 26
        targetSdk = 35
        versionCode = 1
        versionName = "1.0.0"
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
        ndk {
            abiFilters += listOf("arm64-v8a")
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            signingConfig = signingConfigs.getByName("debug")
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
        }
    }

    buildFeatures { compose = true }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
    packaging { resources.excludes += "/META-INF/{AL2.0,LGPL2.1}" }
}

dependencies {
    val composeBom = platform("androidx.compose:compose-bom:2024.12.01")
    implementation(composeBom)
    androidTestImplementation(composeBom)

    implementation("androidx.core:core-ktx:1.15.0")
    implementation("androidx.activity:activity-compose:1.10.0")
    implementation("androidx.lifecycle:lifecycle-runtime-ktx:2.8.7")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.8.7")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.ui:ui-tooling-preview")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-extended")
    debugImplementation("androidx.compose.ui:ui-tooling")

    implementation("com.google.ar:core:1.48.0")
    implementation("androidx.camera:camera-camera2:1.4.1")
    implementation("androidx.camera:camera-lifecycle:1.4.1")
    implementation("androidx.camera:camera-core:1.4.1")
    implementation("androidx.camera:camera-view:1.4.1")
    implementation("com.google.mediapipe:tasks-vision:0.10.20")

    implementation("com.squareup.okhttp3:okhttp:4.12.0")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.9.0")
    implementation("androidx.security:security-crypto:1.1.0-alpha06")
    implementation("androidx.media3:media3-exoplayer:1.5.1")
    implementation("androidx.media3:media3-ui:1.5.1")
    implementation("com.microsoft.onnxruntime:onnxruntime-android:1.20.0")
    implementation("org.json:json:20240303")

    testImplementation("junit:junit:4.13.2")
    androidTestImplementation("androidx.test.ext:junit:1.2.1")
    androidTestImplementation("androidx.test.espresso:espresso-core:3.6.1")
}