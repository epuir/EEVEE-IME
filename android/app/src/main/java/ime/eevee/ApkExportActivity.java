package ime.eevee;

import android.app.AlertDialog;
import android.content.ClipData;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.Editable;
import android.text.InputFilter;
import android.text.TextWatcher;
import android.view.View;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.Switch;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.io.OutputStream;

public final class ApkExportActivity extends Page {
    private static final int SAVE = 87;
    private Job job;
    private EditText name;
    private Button save, share;
    private TextView status;
    private Switch floating;

    static void open(Page page, String id, boolean mini) {
        page.startActivity(new Intent(page, ApkExportActivity.class).putExtra("id", id).putExtra("mini", mini));
    }

    static void openEffect(Page page, TaskBook.Entry task) {
        page.startActivity(new Intent(page, ApkExportActivity.class).putExtra("effect", task.encode()));
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        header("导出独立 APK");
        String id = getIntent().getStringExtra("id");
        boolean mini = getIntent().getBooleanExtra("mini", false);
        job = (Job) getLastNonConfigurationInstance();
        try {
            if (job == null) job = new Job(getIntent().hasExtra("effect")
                    ? WorkApk.effect(TaskBook.Entry.decode(getIntent().getStringExtra("effect")))
                    : WorkApk.load(this, id, mini));
        } catch (IOException unsupported) {
            add(page, text("暂时无法导出", 20, INK, true), 28);
            add(page, text(unsupported.getMessage(), 15, MUTED, false), 10);
            if (mini && MiniStore.load(this, id) != null)
                add(page, button("修改设计", ON_ACCENT, CLAY, v -> MiniStudioActivity.edit(this, id)), 24);
            if (!mini && CodeBook.load(this, id) != null)
                add(page, button("修改程序", ON_ACCENT, CLAY, v -> startActivity(CodeStudioActivity.edit(this, id, ""))), 24);
            return;
        }
        job.screen = this;
        WorkApk work = job.work;
        LinearLayout card = column();
        panel(card);
        card.setPadding(dp(16), dp(18), dp(16), dp(18));
        LinearLayout preview = row();
        ImageView image = new ImageView(this);
        preview.addView(image, dp(62), dp(62));
        LinearLayout info = column();
        add(info, text("应用名称", 14, INK, true), 0);
        name = editor("输入名称", 1, 1, false);
        name.setSingleLine();
        name.setFilters(new InputFilter[]{new InputFilter.LengthFilter(40)});
        name.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override public void afterTextChanged(Editable s) {
                String value = s.toString().trim();
                image.setImageBitmap(work.icon(value.isEmpty() ? "?" : value));
            }
        });
        name.setText(state == null ? work.title : state.getString("name", work.title));
        add(info, name, 7);
        flex(preview, info, 14);
        add(card, preview, 0);
        add(card, text("Android 8.0 及以上 · 离线运行 · 无需安装伊布", 13, CLAY, true), 16);
        add(page, card, 18);

        add(page, text("独立应用功能", 17, INK, true), 22);
        add(page, text(work.isEffect()
                ? "应用内触控 · 动态壁纸\n安装后点「设为壁纸」，在系统预览里确认。"
                : "离线运行 · 独立存档" + (work.kind == WorkApk.Kind.WIDGET ? " · 不含桌面挂件" : ""), 14, MUTED, false), 8);
        if (work.sound) add(page, text("声音合成 · 在作品内手动开启", 14, CLAY, true), 8);
        if (!work.signals.isEmpty()) add(page, text("传感器 · " + work.sensorLabel(), 14, CLAY, true), 8);
        if (work.hasRule()) add(page, text("后台自动化 · " + work.ruleLabel + "\n安装后手动启动，通知栏可停止。", 14, CLAY, true), 8);
        if (work.kind == WorkApk.Kind.CREATIVE) add(page, text("需支持离屏画布的 WebView。独立版不采集麦克风、相机、定位和计步数据。", 13, MUTED, false), 8);
        floating = new Switch(this);
        floating.setText("允许悬浮运行");
        floating.setTextSize(16);
        floating.setTextColor(INK);
        floating.setMinHeight(dp(44));
        floating.setChecked(job.overlay);
        floating.setOnCheckedChangeListener((v, value) -> job.overlay = value);
        add(page, floating, 8);
        add(page, text("勾选后，使用时需授予悬浮窗和通知权限。" + (work.isEffect()
                ? "特效在其他应用上播放，不接管屏幕触摸。" : "小窗可拖动、收起或关闭。"), 13, MUTED, false), 0);
        add(page, button(work.isEffect() ? "检查特效内容" : mini ? "检查作品设计" : "检查作品源码", CLAY, WASH, v -> review()), 12);
        add(page, text("不导出个人存档、授权或 AI 配置。请检查源码和初始值中的隐私信息。覆盖更新需保留本机伊布和原作品。", 13, MUTED, false), 16);
        save = button("选择位置并保存 APK", ON_ACCENT, CLAY, v -> choose());
        save.setFilterTouchesWhenObscured(true);
        add(page, save, 18);
        status = text("", 14, CLAY, true);
        add(page, status, 12);
        share = button("分享已保存的 APK", CLAY, WASH, v -> share());
        share.setFilterTouchesWhenObscured(true);
        add(page, share, 10);
        render();
    }

    private void review() {
        AlertDialog dialog = new AlertDialog.Builder(this).setTitle("导出内容")
                .setMessage(job.work.source).setPositiveButton("关闭", null).create();
        dialog.getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        dialog.show();
    }

    private void render() {
        save.setEnabled(!job.busy);
        name.setEnabled(!job.busy);
        floating.setEnabled(!job.busy);
        save.setText(job.busy ? "正在打包并校验签名…" : "选择位置并保存 APK");
        status.setText(job.message);
        share.setVisibility(job.saved == null ? View.GONE : View.VISIBLE);
        if (job.saved != null) scroll.post(() -> scroll.fullScroll(View.FOCUS_DOWN));
    }

    private void choose() {
        try {
            job.label = WorkApk.name(name.getText().toString());
            startActivityForResult(new Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                    .setType(WorkApk.MIME).putExtra(Intent.EXTRA_TITLE, job.label + ".apk"), SAVE);
        } catch (IOException e) {
            name.setError(e.getMessage());
            name.requestFocus();
        } catch (RuntimeException unavailable) {
            Toast.makeText(this, "无法打开系统文件管理器", Toast.LENGTH_LONG).show();
        }
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request != SAVE || result != RESULT_OK || data == null || job == null || job.busy) return;
        Uri uri = data.getData();
        if (job.label == null || uri == null || !"content".equals(uri.getScheme())) {
            job.message = "保存请求已失效，请重新选择位置。";
            render();
            return;
        }
        job.write(getApplicationContext(), uri);
        render();
    }

    private void share() {
        Intent send = new Intent(Intent.ACTION_SEND).setType(WorkApk.MIME)
                .putExtra(Intent.EXTRA_STREAM, job.saved).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        send.setClipData(ClipData.newRawUri("APK", job.saved));
        try { startActivity(Intent.createChooser(send, "分享 APK")); }
        catch (RuntimeException unavailable) {
            Toast.makeText(this, "无法直接分享，请从保存位置打开文件", Toast.LENGTH_LONG).show();
        }
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        if (name != null) state.putString("name", name.getText().toString());
    }

    @Override public Object onRetainNonConfigurationInstance() { return job; }

    @Override protected void onDestroy() {
        if (job != null) job.screen = null;
        super.onDestroy();
    }

    /** Survives rotation without writing the document twice. No Activity reference on the worker. */
    private static final class Job {
        final WorkApk work;
        ApkExportActivity screen;
        String label, message = "";
        boolean busy, overlay;
        Uri saved;

        Job(WorkApk work) { this.work = work; overlay = work.overlayDefault; }

        void write(Context c, Uri uri) {
            busy = true;
            saved = null;
            message = "";
            new Thread(() -> {
                String error = "无法签名或校验 APK，请检查设备密钥服务和可用空间。";
                try {
                    byte[] apk = work.build(c, label, overlay);
                    error = "写入失败，请检查剩余空间或更换保存位置。";
                    try (OutputStream out = c.getContentResolver().openOutputStream(uri, "wt")) {
                        if (out == null) throw new IOException();
                        out.write(apk);
                    }
                    complete(uri, "已保存「" + label + "」 · " + (apk.length + 1023) / 1024 + " KB");
                } catch (Exception | LinkageError failed) {
                    complete(null, error);
                }
            }, "work-apk").start();
        }

        void complete(Uri uri, String info) {
            new Handler(Looper.getMainLooper()).post(() -> {
                busy = false;
                saved = uri;
                message = info;
                if (screen != null) screen.render();
            });
        }
    }
}
