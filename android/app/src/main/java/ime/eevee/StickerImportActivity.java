package ime.eevee;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.view.WindowManager;
import android.widget.Toast;

import java.io.IOException;
import java.util.List;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.atomic.AtomicBoolean;

/** A one-shot local picker. It has no access to the previous editor or its input connection. */
public final class StickerImportActivity extends Activity {
    private static final int PICK = 1;
    private static final AtomicBoolean IMPORTED = new AtomicBoolean();
    private CompletableFuture<String> pending;
    private Prompt retry;

    static boolean consumeImported() { return IMPORTED.getAndSet(false); }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                | WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE);
        if (state != null) {
            if (state.getBoolean("reading")) {
                if (getLastNonConfigurationInstance() instanceof CompletableFuture<?> retained) {
                    watch(retained.thenApply(String.class::cast));
                } else done("导入中断，请重新选择图片");
            }
            return; // Otherwise the picker is still returning a result.
        }
        if (Build.VERSION.SDK_INT >= 33) {
            try {
                pick(false);
                return;
            } catch (RuntimeException unavailable) { /* Fall back to DocumentsUI. */ }
        }
        try { pick(true); }
        catch (RuntimeException unavailable) { done("无法打开系统选图窗口"); }
    }

    private void pick(boolean documents) {
        startActivityForResult(ScreenConsentActivity.pickerIntent(1, documents)
                .putExtra(Intent.EXTRA_LOCAL_ONLY, true), PICK);
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request != PICK || result != RESULT_OK) {
            finish();
            return;
        }
        List<Uri> selection = ScreenConsentActivity.selectedUris(data);
        if (selection.size() != 1) {
            done("请一次选择一张图片");
            return;
        }
        Context app = getApplicationContext();
        Uri uri = selection.get(0);
        watch(CompletableFuture.supplyAsync(() -> save(app, uri)));
    }

    private static String save(Context app, Uri uri) {
        try {
            StickerStore.Item image = StickerStore.fromPhoto(app.getContentResolver(), uri);
            if (!new StickerStore(app).saveCustom(image)) return "保存失败，请检查空间或清理自定义表情";
            IMPORTED.set(true);
            return "已存到「自定义」，点键盘笑脸查看";
        } catch (IOException | RuntimeException | OutOfMemoryError failed) {
            return null;
        }
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        state.putBoolean("reading", pending != null);
        super.onSaveInstanceState(state);
    }

    @Override public Object onRetainNonConfigurationInstance() { return pending; }

    private void watch(CompletableFuture<String> job) {
        pending = job;
        job.whenComplete((message, error) -> runOnUiThread(() -> {
            if (isDestroyed() || isFinishing() || isChangingConfigurations()) return;
            if (error == null && message != null) done(message);
            else offerDocumentPicker();
        }));
    }

    // A photo picker can still show a stale entry after a file was replaced or moved.
    private void offerDocumentPicker() {
        getWindow().clearFlags(WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                | WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE);
        retry = new Prompt.Builder(this).setTitle("无法读取这张图片")
                .setMessage("可以从本机文件中重新选择图片。动图支持 4 MB 以内的 GIF。")
                .setNegativeButton("取消", (d, which) -> finish())
                .setOnCancelListener(d -> finish())
                .setPositiveButton("从文件重选", (d, which) -> {
                    pending = null;
                    try { pick(true); }
                    catch (RuntimeException unavailable) { done("无法打开系统文件选择器"); }
                }).show();
    }

    @Override protected void onDestroy() {
        if (retry != null) retry.dismiss();
        super.onDestroy();
    }

    private void done(String message) {
        Toast.makeText(this, message, Toast.LENGTH_SHORT).show();
        finish();
    }
}
