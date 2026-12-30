package ime.eevee;

import android.Manifest;
import android.app.Activity;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.os.Bundle;
import android.os.ResultReceiver;
import android.speech.RecognizerIntent;
import android.view.WindowManager;

/** A keyboard cannot request a runtime permission itself. The same bridge supports
 * devices that expose a system dictation dialog but no direct recognition service. */
public final class VoiceDialogActivity extends Activity {
    static final int MIC = 1, DICTATE = 2, UNAVAILABLE = 3, BLOCKED = 4, OPENED = 5;
    private ResultReceiver reply;

    @SuppressWarnings("deprecation")
    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                | WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE);
        reply = getIntent().getParcelableExtra("reply");
        if (reply == null) { finish(); return; }
        if (state != null) return;
        reply.send(OPENED, null);
        try {
            if (getIntent().getBooleanExtra("dictate", false)) {
                startActivityForResult(VoiceInput.request(getIntent().getBooleanExtra("chinese", true), false), DICTATE);
            } else {
                requestPermissions(new String[] { Manifest.permission.RECORD_AUDIO }, MIC);
            }
        } catch (RuntimeException unavailable) { complete(UNAVAILABLE, null); }
    }

    @Override public void onRequestPermissionsResult(int code, String[] permissions, int[] grants) {
        super.onRequestPermissionsResult(code, permissions, grants);
        if (code != MIC) return;
        boolean allowed = checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED;
        complete(allowed || shouldShowRequestPermissionRationale(Manifest.permission.RECORD_AUDIO) ? MIC : BLOCKED, null);
    }

    @Override protected void onActivityResult(int code, int result, Intent data) {
        super.onActivityResult(code, result, data);
        if (code != DICTATE) return;
        Bundle answer = new Bundle();
        if (result == RESULT_OK && data != null) {
            try {
                answer.putString("text", VoiceInput.first(data.getStringArrayListExtra(RecognizerIntent.EXTRA_RESULTS)));
            } catch (RuntimeException malformed) { complete(UNAVAILABLE, null); return; }
        }
        complete(DICTATE, answer);
    }

    private void complete(int code, Bundle answer) {
        if (reply != null) reply.send(code, answer);
        reply = null;
        finish();
    }
}
