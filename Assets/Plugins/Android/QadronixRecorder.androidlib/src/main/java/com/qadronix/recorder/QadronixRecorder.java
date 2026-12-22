package com.qadronix.recorder;

import android.app.Activity;
import android.content.Intent;

/**
 * Entry points called from Unity (Assets/_Project/Scripts/Hands/ScreenRecorder.cs), plus the
 * state the Unity side polls. Kept in this process: the service and the consent activity run in
 * the same app process, so these static fields are shared with them.
 *
 * start(activity, maxSeconds): shows the system's screen-capture consent dialog through
 * ScreenCaptureActivity. stop(): stops a running recording; the MP4 is finished and saved by
 * ScreenRecordService. No microphone is ever recorded: the recorder has no audio source.
 */
public final class QadronixRecorder {
    public static final String STATE_IDLE = "idle";
    public static final String STATE_REQUESTING = "requesting";
    public static final String STATE_RECORDING = "recording";
    public static final String STATE_SAVED = "saved";
    public static final String STATE_ERROR = "error";

    /** Hard upper limit for one recording, in seconds (two minutes). */
    static final int MAX_SECONDS = 120;

    private static volatile String sState = STATE_IDLE;
    private static volatile String sLastPath = "";
    private static volatile String sLastError = "";
    private static volatile boolean sStopRequested = false;

    private QadronixRecorder() {
    }

    /** Called from Unity with the current Activity: asks for consent, then records. */
    public static synchronized void start(Activity activity, int maxSeconds) {
        if (activity == null) {
            return;
        }
        if (STATE_REQUESTING.equals(sState) || STATE_RECORDING.equals(sState)) {
            return;
        }
        sLastPath = "";
        sLastError = "";
        sStopRequested = false;
        sState = STATE_REQUESTING;
        Intent intent = new Intent(activity, ScreenCaptureActivity.class);
        intent.putExtra(ScreenCaptureActivity.EXTRA_MAX_SECONDS, Math.max(1, Math.min(maxSeconds, MAX_SECONDS)));
        activity.startActivity(intent);
    }

    /** Called from Unity: stops a running recording (or cancels one waiting for consent). */
    public static void stop() {
        sStopRequested = true;
        ScreenRecordService.requestStop();
    }

    /** One of the STATE_ constants. Unity polls this. */
    public static String state() {
        return sState;
    }

    /** Path of the last saved MP4 on the phone ("" before the first save). */
    public static String lastPath() {
        return sLastPath;
    }

    /** Why the last attempt failed ("" when it did not). */
    public static String lastError() {
        return sLastError;
    }

    static void setState(String state) {
        sState = state;
    }

    static void setSaved(String path) {
        sLastPath = path == null ? "" : path;
        sLastError = "";
        sState = STATE_SAVED;
    }

    static void setError(String error) {
        sLastError = error == null ? "" : error;
        sState = STATE_ERROR;
    }

    static boolean isStopRequested() {
        return sStopRequested;
    }
}
