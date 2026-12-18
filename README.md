# Qadronix SpecterOS

Native Android mixed-reality spatial desktop for open-back VR headsets.

## Stack

- Rust native core (JNI): hand-coordinate filtering, pinch/drag/scroll gesture state, rotation smoothing, and thermal frame-rate targets
- Kotlin Android integration and fallback path; Jetpack Compose, CameraX, ARCore
- MediaPipe Tasks Vision GPU hand landmarker
- Groq Whisper + Llama 3.3 function calling
- Android Neural TTS and Fish Audio TTS
- Media3 ExoPlayer local media
- EncryptedSharedPreferences credentials

## Build

Open the workspace in Android Studio Ladybug or newer, let Gradle sync, and run on a physical Android 8+ device. A Snapdragon 8 Gen 3 device at 120 Hz is detected automatically; other devices use 60 Hz and ARCore chooses 3-DoF fallback when world tracking is unavailable.

1. Install Android SDK Platform 35 and the Android SDK Build Tools.
2. Add a Groq API key through the first-launch System Readiness screen.
3. Optionally add a Fish Audio API key for cinematic speech; Android Neural TTS remains available without it.
4. Grant camera, microphone, media, overlay, and display-settings permissions as requested.
5. Build with `./gradlew assembleDebug` or use Android Studio.

The native Rust crate lives in `specter_core/`. Run its host-side unit tests with `cargo test --manifest-path specter_core/Cargo.toml`. The Android release workflow cross-compiles the Rust library for `arm64-v8a` before assembling the APK.

## Runtime downloads

The MediaPipe hand-landmarker model is downloaded once from Google's official model storage when GPU initialization runs. It is cached in app-private storage. A network connection is required for the initial model download and external Groq/Fish services.

## Device behavior

- ARCore supported: world-tracking session and anchor-ready MR mode.
- ARCore unsupported or Play Services missing: 3-DoF sensor fallback.
- No camera or microphone permission: startup diagnostic blocks the required capability.
- External app launching uses Android package intents; overlay permission enables external overlay behavior.
- If the native Rust library cannot be loaded, `SpecterRustCore` switches to its Kotlin fallback so the shell can remain usable.

## Security

API keys are stored using AndroidX Security with AES256-GCM encrypted values. The app does not ship credentials or log API payloads.
