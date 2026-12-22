package com.qadronix.recorder;

import android.app.Activity;
import android.content.Intent;
import android.media.projection.MediaProjectionManager;
import android.os.Bundle;

/**
 * Invisible activity that asks for the system's screen-capture consent (MediaProjectionManager's
 * createScreenCaptureIntent) and passes the result to ScreenRecordService, which records in a
 * foreground service. Declined consent or an error sets the recorder's state to error.
 */
public class ScreenCaptureActivity extends Activity {
    static final String EXTRA_MAX_SECONDS = "maxSeconds";
    private static final int REQUEST_CAPTURE = 4781;
    private int mMaxSeconds = QadronixRecorder.MAX_SECONDS;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        mMaxSeconds = getIntent().getIntExtra(EXTRA_MAX_SECONDS, QadronixRecorder.MAX_SECONDS);
        MediaProjectionManager manager = (MediaProjectionManager) getSystemService(MEDIA_PROJECTION_SERVICE);
        if (manager == null) {
            QadronixRecorder.setError("خدمة تسجيل الشاشة غير متاحة على هذا الجهاز");
            finish();
            return;
        }
        try {
            startActivityForResult(manager.createScreenCaptureIntent(), REQUEST_CAPTURE);
        } catch (RuntimeException e) {
            QadronixRecorder.setError(e.getMessage() == null ? "تعذر طلب إذن التسجيل" : e.getMessage());
            finish();
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode != REQUEST_CAPTURE) {
            finish();
            return;
        }
        if (resultCode != RESULT_OK || data == null) {
            QadronixRecorder.setError("تم رفض إذن تسجيل الشاشة");
            finish();
            return;
        }
        if (QadronixRecorder.isStopRequested()) {
            QadronixRecorder.setState(QadronixRecorder.STATE_IDLE);
            finish();
            return;
        }
        Intent service = new Intent(this, ScreenRecordService.class);
        service.putExtra(ScreenRecordService.EXTRA_RESULT_CODE, resultCode);
        service.putExtra(ScreenRecordService.EXTRA_RESULT_DATA, data);
        service.putExtra(ScreenRecordService.EXTRA_MAX_SECONDS, mMaxSeconds);
        try {
            startForegroundService(service);
        } catch (RuntimeException e) {
            QadronixRecorder.setError(e.getMessage() == null ? "تعذر بدء خدمة التسجيل" : e.getMessage());
        }
        finish();
    }
}
