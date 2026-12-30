package ime.eevee;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ContentResolver;
import android.content.Intent;
import android.content.res.AssetFileDescriptor;
import android.graphics.Typeface;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.CancellationSignal;
import android.view.MotionEvent;
import android.view.View;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.ByteBuffer;
import java.util.function.BiConsumer;
import java.util.function.Consumer;

import static java.nio.charset.StandardCharsets.UTF_8;

/** Main-thread tools for one foreground program. No paths, URIs or shell handles cross into JS. */
final class RuntimeTools {
    private static final int LIMIT = 24000;
    private static int nextPicker = 0x6000;
    private final Activity ui;
    private Job pending;
    private boolean closed;

    RuntimeTools(Activity ui) { this.ui = ui; }

    void request(String op, JSONObject args, BiConsumer<Object, String> done) {
        if (closed || ui.isFinishing() || ui.isDestroyed()) return;
        if (pending != null) { done.accept(null, "请先完成当前操作"); return; }
        if (!ui.hasWindowFocus()) { done.accept(null, "请在程序前台点击操作"); return; }
        Job job = pending = new Job(done);
        try {
            switch (op == null ? "" : op) {
                case "readText" -> job.pick(new Intent(Intent.ACTION_OPEN_DOCUMENT)
                        .addCategory(Intent.CATEGORY_OPENABLE).setType("*/*")
                        .putExtra(Intent.EXTRA_MIME_TYPES, new String[]{"text/*", "application/json"}),
                        uri -> job.document(uri, null));
                case "writeText" -> {
                    String name = text(args, "name"), body = text(args, "text");
                    if (name.isEmpty() || !name.equals(name.trim()) || name.equals(".") || name.equals("..")
                            || name.getBytes(UTF_8).length > 255 || name.matches("(?s).*[\\\\/:*?\"<>|\\p{C}\\p{Zl}\\p{Zp}].*"))
                        throw new IllegalArgumentException("请只提供文件名，例如 结果.txt");
                    job.pick(new Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                            .setType("text/plain").putExtra(Intent.EXTRA_TITLE, name), uri -> job.document(uri, body));
                }
                case "folder" -> {
                    String name = text(args, "name");
                    if (name.length() > 512) throw new IllegalArgumentException("文件夹名称太长");
                    job.pick(LocalOpen.picker(name), uri -> job.finish(true, LocalOpen.viewFile(ui, uri)));
                }
                case "script" -> job.script(args);
                case "dictate" -> job.dictate();
                case "device" -> job.device(text(args, "action"));
                default -> job.finish(null, "不支持的工具");
            }
        } catch (IllegalArgumentException invalid) {
            job.finish(null, invalid.getMessage() == null ? "请检查工具参数" : invalid.getMessage());
        } catch (RuntimeException unavailable) {
            job.finish(null, "无法打开确认窗口或系统文件选择器");
        }
    }

    boolean picking() { return pending != null && pending.selection != null; }

    void pause() {
        if (pending != null && pending.voice != null) {
            pending.voice.close();
            pending.finish(null, "离开前台，已停止听写");
        }
    }

    boolean result(int requestCode, int resultCode, Intent data) {
        Job job = pending;
        if (!picking() || requestCode != job.requestCode) return false;
        Consumer<Uri> selection = job.selection;
        job.selection = null;
        if (ui.isFinishing() || ui.isDestroyed()) { close(); return true; }
        try {
            if (resultCode != Activity.RESULT_OK || data == null) job.finish(null, "已取消选择");
            else selection.accept(data.getData());
        } catch (RuntimeException invalid) {
            job.finish(null, "无法访问所选文件");
        }
        return true;
    }

    void close() {
        closed = true;
        Job job = pending;
        pending = null;
        if (job == null) return;
        if (job.prompt != null) job.prompt.dismiss();
        if (job.voice != null) job.voice.close();
        if (job.runner != null) job.runner.cancel();
        if (job.worker != null) job.worker.interrupt();
        job.cancel.cancel();
        // CancellationSignal only covers opening the document. A provider may then block on a pipe.
        AssetFileDescriptor file = job.openFile;
        if (file != null) {
            try { file.close(); }
            catch (IOException ignored) { /* already closing on the worker */ }
        }
    }

    private final class Job {
        final BiConsumer<Object, String> done;
        final CancellationSignal cancel = new CancellationSignal();
        AlertDialog prompt;
        ScriptRunner runner;
        TerminalDictation voice;
        Thread worker;
        volatile AssetFileDescriptor openFile;
        int requestCode;
        Consumer<Uri> selection;

        Job(BiConsumer<Object, String> done) { this.done = done; }

        void finish(Object value, String error) {
            if (pending != this) return;
            pending = null;
            if (!ui.isFinishing() && !ui.isDestroyed()) done.accept(error == null ? value : null, error);
        }

        void post(Object value, String error) {
            ui.runOnUiThread(() -> finish(value, error));
        }

        void pick(Intent intent, Consumer<Uri> selection) {
            // Use a fresh request code across reloads and configuration changes.
            if (nextPicker > 0x7fff) nextPicker = 0x6000;
            requestCode = nextPicker++;
            this.selection = selection;
            try { ui.startActivityForResult(intent, requestCode); }
            catch (RuntimeException unavailable) { finish(null, "无法打开系统文件选择器"); }
        }

        void document(Uri uri, String body) {
            boolean read = body == null;
            if (!LocalOpen.granted(ui, uri, read ? Intent.FLAG_GRANT_READ_URI_PERMISSION
                    : Intent.FLAG_GRANT_WRITE_URI_PERMISSION)) {
                finish(null, "没有获得文件授权，请重新选择");
                return;
            }
            ContentResolver resolver = ui.getContentResolver();
            background(() -> {
                Object value;
                try (AssetFileDescriptor file = resolver.openAssetFileDescriptor(uri, read ? "r" : "wt", cancel)) {
                    if (file == null) throw new IOException();
                    openFile = file;
                    cancel.throwIfCanceled();
                    if (read) {
                        try (InputStream stream = file.createInputStream()) { value = readText(stream); }
                    } else {
                        try (OutputStream stream = file.createOutputStream()) {
                            cancel.throwIfCanceled();
                            stream.write(body.getBytes(UTF_8));
                        }
                        value = true;
                    }
                } finally {
                    openFile = null;
                }
                post(value, null);
            }, read ? "请选择不超过 24000 字节的 UTF-8 文本" : "无法保存到所选位置");
        }

        void device(String name) {
            DeviceAction action = ToneProvider.readAction(name);
            if (Build.VERSION.SDK_INT < 30) { finish(null, "本机 ADB 需要 Android 11 或更高版本"); return; }
            ContentResolver resolver = ui.getContentResolver();
            Uri bridge = Uri.parse("content://" + ui.getPackageName() + ".tone");
            confirm(new AlertDialog.Builder(ui).setTitle("允许读取" + action.title + "？")
                    .setMessage("仅本次将查询结果交给当前程序。通过已配对的本机 ADB 读取，必要时临时连接，查询后断开临时连接。"),
                    "本次读取", () -> background(() -> {
                        Bundle answer = resolver.call(bridge, ToneProvider.RUNTIME_QUERY, name, null);
                        if (answer == null) throw new IOException();
                        if (answer.getBoolean("ok")) post(answer.getString("text"), null);
                        else post(null, answer.getString("text", "请在「本机 ADB」检查连接"));
                    }, "查询失败，请在「本机 ADB」检查连接"));
        }

        void background(Work work, String error) {
            worker = new Thread(() -> {
                try {
                    cancel.throwIfCanceled();
                    work.run();
                } catch (IOException | RuntimeException unavailable) {
                    post(null, error);
                }
            }, "eevee-runtime-tool");
            worker.start();
        }

        void dictate() {
            if (!(ui instanceof CodeRunActivity page)) throw new IllegalArgumentException("请在独立应用里听写");
            confirm(new AlertDialog.Builder(ui).setTitle("本次使用离线听写？")
                    .setMessage("最多录制 30 秒，SenseVoice 在本机识别。核对后只将文字交给当前作品。"),
                    "开始听写", () -> page.voicePermission(allowed -> {
                        if (pending != this) return;
                        if (!allowed) { finish(null, "尚未允许使用麦克风"); return; }
                        android.widget.EditText transcript = new android.widget.EditText(page);
                        transcript.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
                        String[] error = {"已取消听写"};
                        voice = new TerminalDictation(page, transcript, reason -> error[0] = reason,
                                () -> page.getWindow().getDecorView().post(() -> {
                                    if (pending != this) return;
                                    voice = null;
                                    if (transcript.length() == 0) { finish(null, error[0]); return; }
                                    confirm(new AlertDialog.Builder(ui).setTitle("将文字交给当前作品？")
                                                    .setView(transcript), "使用文字",
                                            () -> finish(transcript.getText().toString(), null));
                                }));
                        voice.start();
                    }));
        }

        void script(JSONObject args) {
            String language = text(args, "language");
            boolean python = "python".equals(language);
            if (!python && !"shell".equals(language)) throw new IllegalArgumentException("仅支持 Python 和 Shell");
            String code = text(args, "code"), input = args.has("stdin") ? text(args, "stdin") : "";
            if (code.trim().isEmpty() || hidden(code) || hidden(input))
                throw new IllegalArgumentException("请检查脚本和输入，不能使用空脚本或隐藏控制符");

            ScrollView review = new ScrollView(ui);
            LinearLayout sections = new LinearLayout(ui);
            sections.setOrientation(LinearLayout.VERTICAL);
            int pad = Math.round(20 * ui.getResources().getDisplayMetrics().density);
            sections.setPadding(pad, pad / 2, pad, pad / 2);
            review.addView(sections);
            section(sections, "请核对脚本和标准输入。脚本在隔离进程运行，最多 30 秒，输出交给当前程序。", false);
            section(sections, "脚本", false);
            section(sections, code, true);
            section(sections, "标准输入" + (input.isEmpty() ? "（空）" : ""), false);
            if (!input.isEmpty()) section(sections, input, true);
            confirm(new AlertDialog.Builder(ui).setTitle("运行 " + (python ? "Python" : "Shell") + "？")
                    .setView(review), "本次运行", () -> {
                runner = new ScriptRunner(ui, python, code, input, (status, output) -> {
                    if (pending != this) return;
                    if (output.getBytes(UTF_8).length > LIMIT) {
                        finish(null, "脚本输出超过 24000 字节，请精简输出");
                        return;
                    }
                    try {
                        finish(new JSONObject().put("code", status).put("output", output), null);
                    } catch (JSONException invalid) {
                        finish(null, "无法返回脚本结果");
                    }
                });
                runner.start();
            });
        }

        // The listener only rejects obscured events. The platform button retains normal click/keyboard handling.
        @android.annotation.SuppressLint("ClickableViewAccessibility")
        void confirm(AlertDialog.Builder dialog, String label, Runnable accepted) {
            prompt = dialog.setNegativeButton("取消", (d, w) -> finish(null, "已取消"))
                    .setOnCancelListener(d -> finish(null, "已取消"))
                    .setPositiveButton(label, null).create();
            prompt.getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
            prompt.show();
            MiniService.protect(prompt);
            Button allow = prompt.getButton(AlertDialog.BUTTON_POSITIVE);
            allow.setFilterTouchesWhenObscured(true);
            allow.setOnTouchListener((v, event) -> Build.VERSION.SDK_INT >= 29
                    && (event.getFlags() & MotionEvent.FLAG_WINDOW_IS_PARTIALLY_OBSCURED) != 0);
            allow.setEnabled(false);
            allow.postDelayed(() -> allow.setEnabled(true), 400);
            allow.setOnClickListener(v -> {
                if (pending != this || prompt == null || !v.isEnabled() || !v.hasWindowFocus()
                        || ui.isFinishing() || ui.isDestroyed()) return;
                prompt.dismiss();
                prompt = null;
                try { accepted.run(); }
                catch (RuntimeException failure) { finish(null, "工具无法启动，请重试"); }
            });
        }
    }

    private interface Work { void run() throws IOException; }

    private void section(LinearLayout sections, String text, boolean plain) {
        TextView view = new TextView(ui);
        view.setTextSize(14);
        view.setPadding(0, sections.getPaddingTop(), 0, 0);
        if (plain) {
            view.setTypeface(Typeface.MONOSPACE);
            view.setTextDirection(View.TEXT_DIRECTION_LTR);
        } else view.setTypeface(Typeface.DEFAULT_BOLD);
        view.setText(text);
        sections.addView(view, -1, -2);
    }

    private static boolean hidden(String text) {
        return text.matches("(?s).*[\\p{Cc}\\p{Cf}\\p{Zl}\\p{Zp}&&[^\\r\\n\\t]].*");
    }

    static String text(JSONObject args, String key) {
        if (args == null || !(args.opt(key) instanceof String value))
            throw new IllegalArgumentException("缺少文本参数 " + key);
        if (value.length() > LIMIT || value.getBytes(UTF_8).length > LIMIT)
            throw new IllegalArgumentException("文本不能超过 24000 字节");
        if (value.indexOf(0) >= 0 || !UTF_8.newEncoder().canEncode(value))
            throw new IllegalArgumentException("请使用有效的 UTF-8 文本");
        return value;
    }

    static String readText(InputStream stream) throws IOException {
        byte[] data = new byte[LIMIT + 1];
        int used = 0;
        for (int length; (length = stream.read(data, used, data.length - used)) != -1;) {
            used += length;
            if (length == 0 || used > LIMIT || Thread.currentThread().isInterrupted()) throw new IOException();
        }
        String text = UTF_8.newDecoder().decode(ByteBuffer.wrap(data, 0, used)).toString();
        if (text.indexOf(0) >= 0) throw new IOException();
        return text.startsWith("\ufeff") ? text.substring(1) : text;
    }
}
