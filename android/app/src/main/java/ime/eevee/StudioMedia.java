package ime.eevee;

import android.Manifest;
import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.res.AssetFileDescriptor;
import android.net.Uri;
import android.os.CancellationSignal;
import android.os.Handler;
import android.os.Looper;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.io.RandomAccessFile;
import java.nio.channels.Channels;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.Locale;
import java.util.Map;

/** Native consent and I/O for a single foreground work. No file names, URIs or PCM cross into JS. */
final class StudioMedia {
    private static int nextRequest = 0x5000;
    private static final int MAX_IMPORT = 64 * 1024 * 1024;
    private final Page ui;
    private final String workId;
    private final Runnable changed;
    private final StudioFiles files;
    private final Handler main = new Handler(Looper.getMainLooper());
    private volatile Map<String, StudioSample> samples = Collections.emptyMap();
    private String message = "";
    private Thread loading;
    private Job pending;
    private boolean closed;

    StudioMedia(Page ui, String workId, Runnable changed) {
        this.ui = ui;
        this.workId = workId;
        this.changed = changed;
        files = new StudioFiles(ui, workId);
        if (workId == null) return; // Previews export inline sounds and never open a private slot.
        loading = new Thread(() -> {
            Map<String, StudioSample> loaded = files.load();
            main.post(() -> {
                if (closed) return;
                loading = null;
                samples = loaded;
                update("");
            });
        }, "EEVEE-Studio-Load");
        loading.start();
    }

    Map<String, StudioSample> samples() { return samples; }
    String message() { return message; }

    JSONArray metadata() { return metadata(samples); }

    static JSONArray metadata(Map<String, StudioSample> samples) {
        JSONArray list = new JSONArray();
        try {
            for (var entry : samples.entrySet()) {
                String slot = entry.getKey();
                list.put(new JSONObject().put("id", slot).put("name", "采样 " + slot.toUpperCase(Locale.ROOT))
                        .put("seconds", Math.round(StudioFiles.seconds(entry.getValue()) * 1000) / 1000.0));
            }
        } catch (JSONException impossible) { throw new AssertionError(impossible); }
        return list;
    }

    static void deleteWork(Context context, String workId) { StudioFiles.deleteWork(context, workId); }

    private boolean live() { return !closed && !ui.isDestroyed() && !ui.isFinishing(); }

    private void update(String text) {
        message = text;
        if (live()) changed.run();
    }

    void action(String action, String slot, StudioScore score) {
        if (!live() || pending != null) return;
        if (loading != null) { update("正在载入采样，请稍后再试"); return; }
        if ("export".equals(action)) {
            if (score == null) { update("请先载入编曲"); return; }
            String missing = score.missing(samples);
            if (!missing.isEmpty()) { update("缺少采样 " + missing); return; }
        } else {
            if (workId == null) { update("请先保存作品再添加采样"); return; }
            if (!StudioFiles.valid(slot)) { update("请选择 s1 到 s8 之间的采样槽"); return; }
        }
        pending = new Job(slot);
        pending.start(action, score);
    }

    boolean picking() { return pending != null && pending.request != 0; }

    boolean permission(int request, int[] grants) {
        if (!picking() || !pending.permission || request != pending.request) return false;
        Job job = pending;
        job.request = 0;
        job.permission = false;
        if (!live() || grants.length == 0 || grants[0] != PackageManager.PERMISSION_GRANTED) {
            job.finish("未获得麦克风权限");
        } else {
            // Never open the microphone from a permission callback. Require a visible start button.
            job.recordPrompt();
        }
        return true;
    }

    boolean result(int request, int result, Intent data) {
        if (!picking() || pending.permission || request != pending.request) return false;
        Job job = pending;
        job.request = 0;
        Uri uri = data == null ? null : data.getData();
        if (!live() || result != Activity.RESULT_OK || uri == null) job.finish("已取消选择");
        else if (!LocalOpen.granted(ui, uri, job.exporting
                ? Intent.FLAG_GRANT_WRITE_URI_PERMISSION : Intent.FLAG_GRANT_READ_URI_PERMISSION))
            job.finish("没有获得所选文件的访问权限");
        else job.transfer(uri);
        return true;
    }

    void pause() {
        if (pending != null && !picking() && !pending.committing) pending.finish("离开前台，已取消操作");
    }

    void close() {
        closed = true;
        if (loading != null) loading.interrupt();
        if (pending != null) pending.finish("");
        samples = Collections.emptyMap();
    }

    private interface Work { void run() throws IOException; }

    private final class Job {
        final String slot;
        final String label;
        final String replace;
        final int limit;
        final CancellationSignal cancel = new CancellationSignal();
        int request;
        boolean permission, exporting, committing;
        volatile boolean stop;
        Prompt dialog;
        Thread worker;
        volatile AssetFileDescriptor document;
        volatile RandomAccessFile scratch;

        Job(String slot) {
            this.slot = slot;
            label = slot == null ? "" : slot.toUpperCase(Locale.ROOT);
            replace = samples.containsKey(slot) ? "成功后将替换原有采样。" : "";
            limit = (int)StudioFiles.available(samples, slot);
        }

        void start(String op, StudioScore score) {
            if ("export".equals(op)) {
                confirm("导出 WAV", "将完整编曲渲染一次，包含编曲中使用的录音和导入采样。"
                        + "格式为 44.1 kHz、16 位立体声。完成后请选择保存位置。", "开始导出", () -> render(score));
            } else if ("delete".equals(op)) {
                if (!samples.containsKey(slot)) { finish("此采样槽为空"); return; }
                confirm("删除采样 " + label + "？", "使用此采样的轨道将缺少声音。删除后无法恢复。",
                        "删除", () -> commit(null, "已删除采样 " + label));
            } else if (limit < 1) {
                finish("每个作品最多保存 120 秒采样，请先清理其他采样槽");
            } else if ("import".equals(op)) {
                confirm("导入到 " + label, "请选择不超过 64 MiB 的音频。将前 " + limit
                        + " 秒转为单声道，保存在此作品中。" + replace, "选择音频",
                        () -> pick(new Intent(Intent.ACTION_OPEN_DOCUMENT).setType("audio/*")));
            } else if ("record".equals(op)) {
                recordPrompt();
            } else finish("不支持此采样操作");
        }

        void recordPrompt() {
            boolean granted = ui.checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED;
            confirm("录音到 " + label, "仅在前台使用麦克风，录满 " + limit
                    + " 秒自动保存。录音仅保存在此作品中，可用于播放和导出。离开前台将丢弃本次录音。" + replace,
                    granted ? "开始录音" : "申请权限", () -> {
                        if (granted) record();
                        else {
                            permission = true;
                            request = requestCode();
                            ui.requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO}, request);
                        }
                    });
        }

        void confirm(String title, String text, String button, Runnable accepted) {
            show(new Prompt.Builder(ui).setTitle(title).setMessage(text)
                    .setPositiveButton(button, (d, w) -> {
                        if (pending != this || !live()) return;
                        dismiss();
                        try { accepted.run(); }
                        catch (RuntimeException unavailable) { finish("无法启动操作"); }
                    }));
        }

        void show(Prompt.Builder builder) {
            dialog = builder.setNegativeButton("取消", (d, w) -> finish("已取消"))
                    .setOnCancelListener(d -> finish("已取消")).create();
            MiniService.protect(dialog);
            if (dialog.getButton(Prompt.BUTTON_POSITIVE) != null)
                dialog.getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
            dialog.show();
        }

        void dismiss() {
            if (dialog != null) dialog.dismiss();
            dialog = null;
        }

        void record() {
            show(new Prompt.Builder(ui).setTitle("正在录音 · " + label).setMessage("正在启动麦克风…")
                    .setPositiveButton("停止并保存", (d, w) -> stop = true));
            background("录音失败，请检查麦克风是否可用", () -> {
                StudioSample sample = StudioInput.record(ui, limit, cancel, () -> stop, elapsed ->
                        progress(elapsed / 10 + "." + elapsed % 10 + " / " + limit + " 秒"));
                post(() -> commit(sample, "录音已保存到 " + label));
            });
        }

        void commit(StudioSample sample, String done) {
            dismiss();
            committing = true;
            background("无法更新采样，请检查可用空间", () -> {
                files.replace(slot, sample, cancel);
                post(() -> {
                    Map<String, StudioSample> next = new LinkedHashMap<>(samples);
                    if (sample == null) next.remove(slot);
                    else next.put(slot, sample);
                    samples = Collections.unmodifiableMap(next);
                    StudioSession.publish(workId, samples);
                    finish(done);
                });
            });
        }

        void render(StudioScore score) {
            exporting = true;
            show(new Prompt.Builder(ui).setTitle("正在渲染编曲").setMessage("0%"));
            background("渲染失败，请检查本机可用空间", () -> {
                RandomAccessFile wave = temporary();
                StudioFiles.export(Channels.newOutputStream(wave.getChannel()), score, samples, cancel,
                        n -> progress(n + "%"));
                wave.seek(0);
                post(() -> {
                    dismiss();
                    pick(new Intent(Intent.ACTION_CREATE_DOCUMENT).setType("audio/wav")
                            .putExtra(Intent.EXTRA_TITLE, "EEVEE-" +
                                    new java.text.SimpleDateFormat("yyyyMMdd-HHmmss", Locale.ROOT)
                                            .format(new java.util.Date()) + ".wav"));
                });
            });
        }

        // The scratch inode lives only as long as this descriptor, even on process death.
        RandomAccessFile temporary() throws IOException {
            File file = File.createTempFile("studio-", ".tmp", ui.getCacheDir());
            RandomAccessFile temp = new RandomAccessFile(file, "rw");
            if (!file.delete()) { temp.close(); throw new IOException(); }
            scratch = temp;
            if (cancel.isCanceled()) { temp.close(); throw new IOException(); }
            return temp;
        }

        int requestCode() {
            if (nextRequest >= 0x6000) nextRequest = 0x5000;
            return nextRequest++;
        }

        void pick(Intent intent) {
            request = requestCode();
            try { ui.startActivityForResult(intent.addCategory(Intent.CATEGORY_OPENABLE), request); }
            catch (RuntimeException error) { finish("无法打开系统文件选择器"); }
        }

        void transfer(Uri uri) {
            show(new Prompt.Builder(ui).setTitle(exporting ? "正在保存 WAV" : "正在导入音频")
                    .setMessage(exporting ? "写入期间请保持前台。中途取消可能留下不完整的文件。" : "正在读取并解码…"));
            background(exporting ? "无法保存 WAV，请检查目标位置" : "无法导入，请检查格式或文件大小", () -> {
                try (AssetFileDescriptor fd = ui.getContentResolver()
                        .openAssetFileDescriptor(uri, exporting ? "wt" : "r", cancel)) {
                    if (fd == null) throw new IOException();
                    document = fd;
                    cancel.throwIfCanceled();
                    if (exporting) {
                        try (OutputStream out = fd.createOutputStream()) {
                            copy(Channels.newInputStream(scratch.getChannel()), out, Integer.MAX_VALUE);
                        }
                    } else {
                        if (fd.getLength() > MAX_IMPORT) throw new IOException();
                        try (InputStream in = fd.createInputStream()) {
                            RandomAccessFile input = temporary();
                            copy(in, Channels.newOutputStream(input.getChannel()), MAX_IMPORT);
                            input.seek(0);
                        }
                    }
                } finally {
                    document = null;
                }
                cancel.throwIfCanceled();
                if (exporting) post(() -> finish("已导出立体声 WAV"));
                else {
                    StudioSample sample = StudioInput.decode(scratch.getFD(), limit, cancel);
                    post(() -> commit(sample, "音频已导入 " + label));
                }
            });
        }

        void copy(InputStream in, OutputStream out, int remaining) throws IOException {
            byte[] buffer = new byte[65536];
            for (int n; (n = in.read(buffer)) >= 0;) {
                cancel.throwIfCanceled();
                if (n > remaining) throw new IOException();
                remaining -= n;
                out.write(buffer, 0, n);
            }
        }

        void background(String error, Work work) {
            worker = new Thread(() -> {
                try {
                    cancel.throwIfCanceled();
                    work.run();
                } catch (IOException | RuntimeException failed) {
                    post(() -> finish(error));
                }
            }, "EEVEE-Studio-Media");
            worker.start();
        }

        void post(Runnable task) {
            main.post(() -> {
                if (pending != this) return;
                if (live()) task.run();
                else finish("");
            });
        }

        void progress(String text) { post(() -> { if (dialog != null) dialog.setMessage(text); }); }

        void finish(String text) {
            if (pending != this) return;
            pending = null;
            dismiss();
            cancel.cancel();
            if (worker != null) worker.interrupt();
            AssetFileDescriptor fd = document;
            RandomAccessFile temp = scratch;
            try { if (fd != null) fd.close(); } catch (IOException ignored) {}
            try { if (temp != null) temp.close(); } catch (IOException ignored) {}
            update(text);
        }
    }
}
