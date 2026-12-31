package ime.eevee;

import android.app.Activity;
import android.content.ActivityNotFoundException;
import android.content.ClipData;
import android.content.ContentResolver;
import android.content.Intent;
import android.graphics.Bitmap;
import android.media.projection.MediaProjectionConfig;
import android.media.projection.MediaProjectionManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.MediaStore;
import android.view.WindowManager;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/** Brokers a system dialog. A manual selection never starts a media projection. */
public final class ScreenConsentActivity extends Activity {
    private static final int CONSENT = 9;
    private static final int PICK = 10;
    private long id;
    private int existing, remaining, usedPixels;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                | WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE);
        id = getIntent().getLongExtra("id", 0);
        if (!ScreenCaptureService.expects(id)) {
            finish();
            return;
        }
        boolean pick = getIntent().getBooleanExtra("pick", false);
        if (pick) {
            existing = Math.max(0, getIntent().getIntExtra("existing", 0));
            usedPixels = Math.max(0, getIntent().getIntExtra("usedPixels", 0));
            remaining = Math.min(KeyboardImages.MAX - existing, getIntent().getIntExtra("remaining", KeyboardImages.MAX));
            if (remaining <= 0) {
                ScreenCaptureService.reject(id, "最多可添加 " + KeyboardImages.MAX + " 张图片");
                finish();
                return;
            }
        }
        if (state != null) return;
        ScreenCaptureService.awaitingConsent(id, pick);
        try {
            if (pick) {
                openPicker();
                return;
            }
            MediaProjectionManager manager = getSystemService(MediaProjectionManager.class);
            // The IME crop is in display coordinates, not an arbitrary shared app's coordinates.
            Intent dialog = Build.VERSION.SDK_INT >= 34
                    ? manager.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay())
                    : manager.createScreenCaptureIntent();
            startActivityForResult(dialog, CONSENT);
        } catch (RuntimeException e) {
            ScreenCaptureService.reject(id, pick ? "无法打开系统选图窗口" : "系统未能打开截屏授权");
            finish();
        }
    }

    private void openPicker() {
        if (Build.VERSION.SDK_INT >= 33) {
            try {
                startActivityForResult(pickerIntent(remaining, false), PICK);
                return;
            } catch (ActivityNotFoundException unavailable) {
                // Some devices only ship a document picker.
            }
        }
        startActivityForResult(pickerIntent(remaining, true), PICK);
    }

    static Intent pickerIntent(int remaining, boolean documents) {
        if (!documents && Build.VERSION.SDK_INT >= 33) {
            Intent picker = new Intent(MediaStore.ACTION_PICK_IMAGES).setType("image/*");
            // EXTRA_PICK_IMAGES_MAX is invalid for a single selection.
            if (remaining > 1) {
                picker.putExtra(MediaStore.EXTRA_PICK_IMAGES_MAX, Math.min(remaining, MediaStore.getPickImagesMaxLimit()));
                if (Build.VERSION.SDK_INT >= 35) picker.putExtra(MediaStore.EXTRA_PICK_IMAGES_IN_ORDER, true);
            }
            return picker;
        }
        return new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                .setType("image/*").putExtra(Intent.EXTRA_ALLOW_MULTIPLE, remaining > 1);
    }

    private void readSelected(List<Uri> uris) {
        // Decode one at a time while temporary URI grants are valid. Never publish a partial batch.
        new Thread(() -> {
            List<Bitmap> images = new ArrayList<>(uris.size());
            try {
                for (Uri uri : uris) {
                    images.add(SelectedImage.read(getContentResolver(), uri, existing + uris.size(), existing, usedPixels));
                }
            } catch (IOException | RuntimeException | OutOfMemoryError failed) {
                KeyboardImages.discardUnpublished(images);
                String message = failed instanceof OutOfMemoryError ? "内存不足，请减少本次选图数量"
                        : "第 " + (images.size() + 1) + " 张图读取失败，本次未添加图片";
                runOnUiThread(() -> {
                    ScreenCaptureService.reject(id, message);
                    finish();
                });
                return;
            }
            runOnUiThread(() -> {
                ScreenCaptureService.returnToEditor(id, images, null);
                finish();
            });
        }, "eevee-image").start();
    }

    static List<Uri> selectedUris(Intent data) {
        if (data == null) return Collections.emptyList();
        List<Uri> selected = new ArrayList<>();
        // ClipData carries the picker order. Some galleries also set data to one of those items.
        ClipData clip = data.getClipData();
        if (clip != null) {
            for (int i = 0; i < clip.getItemCount(); i++) {
                Uri uri = clip.getItemAt(i).getUri();
                if (uri == null || !ContentResolver.SCHEME_CONTENT.equals(uri.getScheme())) return Collections.emptyList();
                if (!selected.contains(uri)) selected.add(uri);
                if (selected.size() > KeyboardImages.MAX) return selected; // Reject before decoding.
            }
        }
        Uri uri = data.getData();
        if (uri != null && !selected.contains(uri)) {
            if (!ContentResolver.SCHEME_CONTENT.equals(uri.getScheme())) return Collections.emptyList();
            selected.add(uri);
        }
        return selected;
    }

    @Override protected void onActivityResult(int code, int result, Intent data) {
        super.onActivityResult(code, result, data);
        if (code == PICK && ScreenCaptureService.expects(id)) {
            List<Uri> uris = result == RESULT_OK ? selectedUris(data) : Collections.emptyList();
            if (uris.size() > remaining) {
                ScreenCaptureService.reject(id, "本次最多可选 " + remaining + " 张，请重新选图");
                finish();
            } else if (!uris.isEmpty()) {
                readSelected(uris);
            } else {
                ScreenCaptureService.reject(id, result == RESULT_OK
                        ? "相册未返回可读取的图片，请重新选图" : "已取消选图，未发送指令");
                finish();
            }
            return;
        }
        try {
            if (code != CONSENT || !ScreenCaptureService.expects(id)) return;
            if (result != RESULT_OK || data == null) {
                ScreenCaptureService.reject(id, "已取消截图，未发送指令");
                return;
            }
            startForegroundService(new Intent(this, ScreenCaptureService.class)
                    .putExtra("id", id).putExtra("consent", data));
        } catch (RuntimeException e) {
            ScreenCaptureService.reject(id, "无法启动截图，请重试");
        } finally {
            finish();
        }
    }
}
