package com.qadronix.recorder;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.Service;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.hardware.display.DisplayManager;
import android.hardware.display.VirtualDisplay;
import android.media.MediaRecorder;
import android.media.projection.MediaProjection;
import android.media.projection.MediaProjectionManager;
import android.os.Environment;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.util.DisplayMetrics;
import android.util.Log;
import android.view.WindowManager;

import java.io.File;
import java.io.IOException;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

/**
 * Foreground service (type mediaProjection) that records the screen to an MP4 with MediaProjection
 * and MediaRecorder. Video only: no audio source is set, so the microphone is never recorded.
 * The file is written first to Android/data/<app>/files/Movies/QadronixRecordings/
 * qadronix-YYYYMMDD-HHmmss.mp4. Recording stops when Unity asks (QadronixRecorder.stop), when the
 * system ends the projection, or after EXTRA_MAX_SECONDS (at most 120 seconds).
 */
public class ScreenRecordService extends Service {
    private static final String TAG = "QadronixRecorder";
    static final String EXTRA_RESULT_CODE = "resultCode";
    static final String EXTRA_RESULT_DATA = "resultData";
    static final String EXTRA_MAX_SECONDS = "maxSeconds";
    private static final String CHANNEL_ID = "qadronix_recorder";
    private static final int NOTIFICATION_ID = 4781;
    private static final int MAX_EDGE = 1280;
    private static final int BIT_RATE = 4_000_000;
    private static final int FRAME_RATE = 30;
    private static final String FOLDER_NAME = "QadronixRecordings";
    private static volatile ScreenRecordService sInstance;

    private final Handler mHandler = new Handler(Looper.getMainLooper());
    private MediaProjection mProjection;
    private MediaRecorder mRecorder;
    private VirtualDisplay mDisplay;
    private File mOutput;
    private boolean mRecording;
    private int mMaxSeconds = QadronixRecorder.MAX_SECONDS;

    private final MediaProjection.Callback mCallback = new MediaProjection.Callback() {
        @Override
        public void onStop() {
            Log.i(TAG, "Screen projection ended by the system");
            stopRecording();
        }
    };

    private final Runnable mStopRunnable = new Runnable() {
        @Override
        public void run() {
            if (mRecording) {
                Log.i(TAG, "Maximum recording time reached");
                stopRecording();
            }
        }
    };

    /** Called from QadronixRecorder.stop() on any thread; runs on the main thread. */
    static void requestStop() {
        final ScreenRecordService service = sInstance;
        if (service == null) {
            return;
        }
        service.mHandler.post(new Runnable() {
            @Override
            public void run() {
                service.stopRecording();
            }
        });
    }

    @Override
    public void onCreate() {
        super.onCreate();
        sInstance = this;
        NotificationManager manager = (NotificationManager) getSystemService(Context.NOTIFICATION_SERVICE);
        if (manager != null) {
            manager.createNotificationChannel(
                    new NotificationChannel(CHANNEL_ID, "Qadronix recording", NotificationManager.IMPORTANCE_LOW));
        }
    }

    @SuppressWarnings("deprecation")
    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        if (intent == null || mRecording) {
            stopSelf();
            return START_NOT_STICKY;
        }
        try {
            startForeground(NOTIFICATION_ID, buildNotification(), ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION);
        } catch (RuntimeException e) {
            Log.e(TAG, "Could not enter the foreground", e);
            QadronixRecorder.setError("تعذر بدء خدمة التسجيل");
            stopSelf();
            return START_NOT_STICKY;
        }
        mMaxSeconds = Math.max(1,
                Math.min(intent.getIntExtra(EXTRA_MAX_SECONDS, QadronixRecorder.MAX_SECONDS), QadronixRecorder.MAX_SECONDS));
        int resultCode = intent.getIntExtra(EXTRA_RESULT_CODE, 0);
        Intent data = intent.getParcelableExtra(EXTRA_RESULT_DATA);
        if (QadronixRecorder.isStopRequested() || data == null) {
            QadronixRecorder.setState(QadronixRecorder.STATE_IDLE);
            stopRecording();
            return START_NOT_STICKY;
        }
        try {
            MediaProjectionManager manager = (MediaProjectionManager) getSystemService(Context.MEDIA_PROJECTION_SERVICE);
            if (manager == null) {
                throw new IllegalStateException("Screen capture service unavailable");
            }
            mProjection = manager.getMediaProjection(resultCode, data);
            if (mProjection == null) {
                throw new IllegalStateException("Screen capture permission unavailable");
            }
            mProjection.registerCallback(mCallback, mHandler);
            int[] size = captureSize();
            prepareRecorder(size[0], size[1]);
            mDisplay = mProjection.createVirtualDisplay("QadronixRecorder", size[0], size[1], size[2],
                    DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR, mRecorder.getSurface(), null, null);
            mRecorder.start();
            mRecording = true;
            QadronixRecorder.setState(QadronixRecorder.STATE_RECORDING);
            mHandler.postDelayed(mStopRunnable, mMaxSeconds * 1000L);
            Log.i(TAG, "Recording " + size[0] + "x" + size[1] + " for at most " + mMaxSeconds + " s");
        } catch (Exception e) {
            Log.e(TAG, "Could not start recording", e);
            QadronixRecorder.setError(e.getMessage() == null ? "تعذر بدء التسجيل" : e.getMessage());
            stopRecording();
        }
        return START_NOT_STICKY;
    }

    @Override
    public void onDestroy() {
        if (mRecording) {
            stopRecording();
        }
        if (sInstance == this) {
            sInstance = null;
        }
        super.onDestroy();
    }

    @Override
    public IBinder onBind(Intent intent) {
        return null;
    }

    private Notification buildNotification() {
        return new Notification.Builder(this, CHANNEL_ID)
                .setContentTitle("Qadronix")
                .setContentText("Recording the screen")
                .setSmallIcon(android.R.drawable.ic_menu_camera)
                .setOngoing(true)
                .build();
    }

    // Screen size in pixels (longest edge at most MAX_EDGE, both edges even) and density.
    @SuppressWarnings("deprecation")
    private int[] captureSize() {
        DisplayMetrics metrics = new DisplayMetrics();
        WindowManager windowManager = (WindowManager) getSystemService(Context.WINDOW_SERVICE);
        if (windowManager != null && windowManager.getDefaultDisplay() != null) {
            windowManager.getDefaultDisplay().getRealMetrics(metrics);
        } else {
            metrics = getResources().getDisplayMetrics();
        }
        int width = Math.max(2, metrics.widthPixels);
        int height = Math.max(2, metrics.heightPixels);
        int density = Math.max(1, metrics.densityDpi);
        int maxEdge = Math.max(width, height);
        if (maxEdge > MAX_EDGE) {
            float scale = (float) MAX_EDGE / (float) maxEdge;
            width = Math.round(width * scale);
            height = Math.round(height * scale);
        }
        width &= ~1;
        height &= ~1;
        return new int[] { Math.max(2, width), Math.max(2, height), density };
    }

    @SuppressWarnings("deprecation")
    private void prepareRecorder(int width, int height) throws IOException {
        File base = getExternalFilesDir(Environment.DIRECTORY_MOVIES);
        if (base == null) {
            base = getFilesDir();
        }
        File folder = new File(base, FOLDER_NAME);
        if (!folder.exists() && !folder.mkdirs()) {
            throw new IOException("Cannot create the recordings folder");
        }
        String name = "qadronix-" + new SimpleDateFormat("yyyyMMdd-HHmmss", Locale.US).format(new Date()) + ".mp4";
        mOutput = new File(folder, name);
        mRecorder = new MediaRecorder();
        // Video only: no setAudioSource call, so the microphone is never recorded.
        mRecorder.setVideoSource(MediaRecorder.VideoSource.SURFACE);
        mRecorder.setOutputFormat(MediaRecorder.OutputFormat.MPEG_4);
        mRecorder.setVideoEncoder(MediaRecorder.VideoEncoder.H264);
        mRecorder.setVideoSize(width, height);
        mRecorder.setVideoFrameRate(FRAME_RATE);
        mRecorder.setVideoEncodingBitRate(BIT_RATE);
        mRecorder.setOutputFile(mOutput.getAbsolutePath());
        mRecorder.prepare();
    }

    /**
     * Stops the recording, releases the projection and the display, saves the MP4 (when frames
     * arrived) and reports the result to QadronixRecorder. Safe to call more than once.
     */
    private void stopRecording() {
        boolean wasRecording = mRecording;
        mRecording = false;
        mHandler.removeCallbacks(mStopRunnable);
        if (mDisplay != null) {
            mDisplay.release();
            mDisplay = null;
        }
        boolean saved = false;
        if (mRecorder != null) {
            if (wasRecording) {
                try {
                    mRecorder.stop();
                    saved = true;
                } catch (RuntimeException e) {
                    Log.e(TAG, "Finishing the video failed", e);
                }
            }
            try {
                mRecorder.reset();
            } catch (RuntimeException ignored) {
                // Already in an error state.
            }
            try {
                mRecorder.release();
            } catch (RuntimeException ignored) {
                // Already released.
            }
            mRecorder = null;
        }
        if (mProjection != null) {
            try {
                mProjection.unregisterCallback(mCallback);
            } catch (RuntimeException ignored) {
                // Callback was never registered.
            }
            try {
                mProjection.stop();
            } catch (RuntimeException ignored) {
                // Already stopped by the system.
            }
            mProjection = null;
        }
        if (wasRecording) {
            if (saved && mOutput != null && mOutput.length() > 0) {
                QadronixRecorder.setSaved(mOutput.getAbsolutePath());
                Log.i(TAG, "Recording saved (" + mOutput.length() + " bytes)");
            } else {
                if (mOutput != null) {
                    mOutput.delete();
                }
                QadronixRecorder.setError("فشل حفظ التسجيل");
                Log.w(TAG, "Recording was not saved");
            }
        }
        try {
            stopForeground(STOP_FOREGROUND_REMOVE);
        } catch (RuntimeException ignored) {
            // Not in the foreground.
        }
        stopSelf();
    }
}
