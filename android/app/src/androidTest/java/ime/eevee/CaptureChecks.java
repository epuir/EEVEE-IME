package ime.eevee;

import android.content.ClipData;
import android.content.Context;
import android.content.ContextWrapper;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.net.Uri;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.provider.MediaStore;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.Arrays;
import java.util.Collections;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;

final class CaptureChecks {
    private static void pickerReturn() throws InterruptedException {
        if (!ScreenConsentActivity.pickerIntent(4, true).getBooleanExtra(Intent.EXTRA_ALLOW_MULTIPLE, false)
                || ScreenConsentActivity.pickerIntent(1, true).getBooleanExtra(Intent.EXTRA_ALLOW_MULTIPLE, false)) {
            throw new AssertionError("Document picker ignored available slots");
        }
        if (Build.VERSION.SDK_INT >= 33) {
            Intent batch = ScreenConsentActivity.pickerIntent(4, false);
            Intent single = ScreenConsentActivity.pickerIntent(1, false);
            if (batch.getIntExtra(MediaStore.EXTRA_PICK_IMAGES_MAX, 0) != 4
                    || single.hasExtra(MediaStore.EXTRA_PICK_IMAGES_MAX)
                    || (Build.VERSION.SDK_INT >= 35 && !batch.getBooleanExtra(MediaStore.EXTRA_PICK_IMAGES_IN_ORDER, false))) {
                throw new AssertionError("Invalid photo picker selection mode");
            }
        }
        Uri photo = Uri.parse("content://gallery/selected");
        Uri extra = Uri.parse("content://gallery/extra");
        Intent result = new Intent().setData(photo);
        if (!Collections.singletonList(photo).equals(ScreenConsentActivity.selectedUris(result))) {
            throw new AssertionError("Missing photo URI");
        }
        result.setData(null);
        ClipData clip = ClipData.newRawUri("photo", photo);
        result.setClipData(clip);
        if (!Collections.singletonList(photo).equals(ScreenConsentActivity.selectedUris(result))) {
            throw new AssertionError("Missing gallery clip");
        }
        clip.addItem(new ClipData.Item(extra));
        clip.addItem(new ClipData.Item(photo));
        result.setData(extra);
        if (!Arrays.asList(photo, extra).equals(ScreenConsentActivity.selectedUris(result))) {
            throw new AssertionError("Gallery order or duplicate handling changed");
        }
        clip.addItem(new ClipData.Item(Uri.parse("file:///private/photo.jpg")));
        if (!ScreenConsentActivity.selectedUris(result).isEmpty() || !ScreenConsentActivity.selectedUris(null).isEmpty()) {
            throw new AssertionError("Accepted unsafe or canceled picker result");
        }
        ClipData overflow = ClipData.newRawUri("photo", photo);
        for (int i = 0; i < KeyboardImages.MAX; i++) {
            overflow.addItem(new ClipData.Item(Uri.parse("content://gallery/" + i)));
        }
        result.setClipData(overflow);
        if (ScreenConsentActivity.selectedUris(result).size() <= KeyboardImages.MAX) {
            throw new AssertionError("Excess selection silently truncated before validation");
        }

        // Simulate a return later than both the old fixed handoff and the automatic show attempts.
        Handler timer = new Handler(Looper.getMainLooper());
        CountDownLatch done = new CountDownLatch(1);
        boolean[] visible = {false};
        int[] shows = {0}, reminders = {0}, deliveries = {0};
        timer.post(() -> {
            EditorReturn pending = new EditorReturn(null, timer, () -> visible[0], () -> shows[0]++,
                    () -> {
                        deliveries[0]++;
                        timer.removeCallbacksAndMessages(null);
                        done.countDown();
                    }, () -> reminders[0]++);
            pending.editorChanged();
            timer.postDelayed(() -> {
                // A late onStartInputView / onWindowShown pair should wake the waiting result.
                visible[0] = true;
                pending.editorChanged();
                pending.editorChanged();
            }, 2400);
        });
        try {
            if (!done.await(5, TimeUnit.SECONDS) || !visible[0] || deliveries[0] != 1
                    || shows[0] > 3 || shows[0] == 0 || reminders[0] != 1) {
                throw new AssertionError("Picker handoff must wait for a visible editor and limit retries");
            }
        } finally {
            timer.removeCallbacksAndMessages(null);
        }
    }

    static void run(Context target) throws InterruptedException {
        pickerReturn();
        Context isolated = new ContextWrapper(target) {
            @Override public SharedPreferences getSharedPreferences(String name, int mode) {
                return super.getSharedPreferences("capture_checks_" + name, mode);
            }
        };
        SharedPreferences prefs = isolated.getSharedPreferences("keyboard", Context.MODE_PRIVATE);
        prefs.edit().clear().apply();
        try {
            if (ScreenCaptureService.untilLock(isolated) || ScreenCaptureService.direct(isolated)) {
                throw new AssertionError("Capture modes must be opt-in");
            }
            ScreenCaptureService.untilLock(isolated, true);
            if (!ScreenCaptureService.untilLock(isolated) || ScreenCaptureService.sharing()) {
                throw new AssertionError("Changing a preference must not start projection");
            }
            ScreenCaptureService.untilLock(isolated, false);
            if (ScreenCaptureService.untilLock(isolated)) throw new AssertionError("Capture mode did not reset");
            if (android.os.Build.VERSION.SDK_INT >= 30) {
                ScreenCaptureService.untilLock(isolated, true);
                ScreenCaptureService.chooseDirect(isolated);
                if (!ScreenCaptureService.direct(isolated) || ScreenCaptureService.untilLock(isolated)
                        || ScreenCaptureService.sharing()) throw new AssertionError("Direct mode must exclude projection");
            }
        } finally {
            prefs.edit().clear().apply();
        }
        ScreenFrame full = new ScreenFrame(1200, 2670, 440, 90, 1899, 0);
        if (full.height != 2670 || full.width != 1200 || full.top != 90 || full.bottom != 1899) {
            throw new AssertionError("Unexpected native keyboard crop " + full.width + "/" + full.bottom);
        }
        ScreenFrame tablet = new ScreenFrame(4096, 3072, 440, 67, 2000, 0);
        if (tablet.width * tablet.height > 3_600_000 || tablet.width > 3200
                || tablet.top * 3072 < 67 * tablet.height || tablet.bottom * 3072 > 2000 * tablet.height) {
            throw new AssertionError("Unsafe large display crop");
        }
        Bitmap pattern = Bitmap.createBitmap(480, 720, Bitmap.Config.ARGB_8888);
        int[] row = new int[pattern.getWidth()];
        for (int x = 0; x < 480; x++) {
            int level = (int) (127 + 105 * Math.sin(x / 28.0));
            row[x] = Color.rgb(level, level, level);
        }
        for (int y = 0; y < pattern.getHeight(); y++) pattern.setPixels(row, 0, row.length, 0, y, row.length, 1);
        if (ScreenFrame.isBlank(pattern) || !ScreenFrame.lacksDetail(pattern)) {
            throw new AssertionError("Soft, nonblank preview was not flagged");
        }
        android.graphics.Canvas canvas = new android.graphics.Canvas(pattern);
        android.graphics.Paint paint = new android.graphics.Paint();
        paint.setColor(Color.WHITE);
        paint.setTextSize(40);
        canvas.drawText("Preview 你好", 50, 232, paint);
        if (ScreenFrame.lacksDetail(pattern)) throw new AssertionError("Clear letters flagged as blurred");
        pattern.recycle();
        if (full.matches(new ScreenFrame(1200, 2670, 440, 90, 1899, 2)) || full.matches(null)) {
            throw new AssertionError("Rotated or missing editor accepted");
        }
        ScreenFrame frame = new ScreenFrame(3, 6, 160, 1, 4, 0);
        ScreenFrame folded = new ScreenFrame(3, 6, 160, 1, 5, 0);
        if (folded.matches(frame) || !folded.matches(new ScreenFrame(3, 6, 160, 1, 5, 0))) {
            throw new AssertionError("A stale keyboard position must not pass the stable frame check");
        }
        Bitmap raw = Bitmap.createBitmap(3, 6, Bitmap.Config.ARGB_8888);
        raw.eraseColor(Color.BLACK);
        raw.setPixel(0, 1, Color.BLUE);
        raw.setPixel(2, 3, Color.WHITE);
        raw.setPixel(0, 4, Color.MAGENTA);
        raw.setPixel(0, 5, Color.RED);
        Bitmap extended = folded.crop(raw);
        if (extended == null || extended.getHeight() != 4 || extended.getPixel(0, 3) != Color.MAGENTA) {
            throw new AssertionError("Expected the extra content above the folded keyboard, excluding its toolbar");
        }
        extended.recycle();
        Bitmap direct = frame.crop(raw);
        if (direct == null || direct.getWidth() != 3 || direct.getHeight() != 3
                || direct.getPixel(0, 0) != Color.BLUE || direct.getPixel(2, 2) != Color.WHITE
                || full.crop(raw) != null || direct == raw) throw new AssertionError("Unexpected system screenshot crop");
        raw.recycle();
        direct.recycle();
        for (int stride : new int[]{12, 16}) {
            ByteBuffer data = ByteBuffer.allocateDirect(6 * stride).order(ByteOrder.nativeOrder());
            for (int y = 0; y < 6; y++) {
                for (int x = 0; x < stride / 4; x++) {
                    data.putInt(y == 4 && x == 0 ? Color.MAGENTA : y == 0 || y >= 4 || x >= 3 ? Color.BLACK
                            : y == 1 ? Color.WHITE : Color.GREEN);
                }
            }
            data.flip();
            Bitmap shared = folded.crop(data, stride, 4);
            if (shared.getHeight() != 4 || shared.getPixel(0, 3) != Color.MAGENTA) {
                throw new AssertionError("Shared and single-shot captures must keep the same expanded area");
            }
            shared.recycle();
            Bitmap image = frame.crop(data, stride, 4);
            if (image.getWidth() != 3 || image.getHeight() != 3 || ScreenFrame.isBlank(image)
                    || image.getPixel(0, 0) != Color.WHITE || image.getPixel(2, 2) != Color.GREEN) {
                throw new AssertionError("Keyboard, status bar or padding included");
            }
            image.eraseColor(Color.BLACK);
            if (!ScreenFrame.isBlank(image)) throw new AssertionError("Blank frame accepted");
            image.recycle();
        }
    }
}
