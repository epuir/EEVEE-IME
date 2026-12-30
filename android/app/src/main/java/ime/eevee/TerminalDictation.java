package ime.eevee;

import android.app.AlertDialog;
import android.os.Handler;
import android.os.Looper;
import android.widget.EditText;

import java.io.IOException;
import java.util.Arrays;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.function.Consumer;

/** A foreground-only, offline utterance. Only the final text goes into the unsent draft. */
final class TerminalDictation {
    private final Handler main = new Handler(Looper.getMainLooper());
    private final DictationMic mic = new DictationMic();
    private final SenseVoice decoder;
    private final AlertDialog dialog;
    private final EditText draft;
    private final Consumer<String> error;
    private final Runnable dismissed;
    private boolean closed;

    TerminalDictation(Page ui, EditText draft, Consumer<String> error, Runnable dismissed) {
        this.draft = draft;
        this.error = error;
        this.dismissed = dismissed;
        decoder = new SenseVoice(ui);
        dialog = new AlertDialog.Builder(ui).setTitle("离线语音输入")
                .setMessage("正在开启麦克风…")
                .setNegativeButton("取消", null).setPositiveButton("完成", null)
                .setOnDismissListener(d -> close()).create();
    }

    void start() {
        if (!decoder.start()) {
            fail("无法启动离线听写，请稍后重试。");
            return;
        }
        dialog.show();
        MiniService.protect(dialog);
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
            mic.stop();
            finishing();
        });
        main.postDelayed(() -> fail("离线听写超时，请重试。"), 55000);
        new Thread(this::record, "EEVEE terminal dictation").start();
    }

    private void record() {
        // Keep draining AudioRecord while the decoder handles at most one partial result.
        ExecutorService inference = Executors.newSingleThreadExecutor();
        AtomicBoolean busy = new AtomicBoolean();
        AtomicBoolean ready = new AtomicBoolean();
        try {
            float[] audio = mic.record(db -> {
                if (ready.compareAndSet(false, true))
                    main.post(() -> preview("请说话，说完停顿或点「完成」。最多 30 秒，识别后只填入文字。"));
            }, false, utterance -> {
                if (!busy.compareAndSet(false, true)) return false;
                float[] snapshot = utterance.finish();
                inference.execute(() -> {
                    try { decode(snapshot, false); }
                    finally { busy.set(false); }
                });
                return true;
            });
            main.post(this::finishing);
            inference.execute(() -> decode(audio, true));
        } catch (IOException failure) {
            main.post(() -> fail(failure.getMessage()));
        } catch (RuntimeException | OutOfMemoryError failure) {
            main.post(() -> fail("无法完成录音，请重试。"));
        } finally {
            inference.shutdown();
        }
    }

    private void decode(float[] pcm, boolean last) {
        try {
            String text = last ? decoder.decode(pcm) : VoiceInput.partialText(decoder.preview(pcm));
            main.post(() -> {
                if (last) insert(text);
                else if (!text.isEmpty()) preview(text);
            });
        } catch (IOException failure) {
            if (last) main.post(() -> fail(failure.getMessage()));
        } catch (RuntimeException | OutOfMemoryError failure) {
            if (last) main.post(() -> fail("无法完成离线听写，请重试。"));
        } finally {
            Arrays.fill(pcm, 0f);
        }
    }

    private void preview(String message) {
        if (!closed && dialog.getButton(AlertDialog.BUTTON_POSITIVE).isEnabled()) dialog.setMessage(message);
    }

    private void finishing() {
        if (closed) return;
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setEnabled(false);
        dialog.setTitle("正在识别…");
    }

    private void insert(String text) {
        if (closed || !dialog.isShowing()) return;
        if (text.isEmpty()) {
            fail("没听清，请靠近麦克风再说一次。");
            return;
        }
        int a = draft.hasFocus() ? draft.getSelectionStart() : -1, b = draft.getSelectionEnd();
        int start = a < 0 || b < 0 ? draft.length() : Math.min(a, b);
        int end = Math.max(start, Math.max(a, b));
        draft.getText().replace(start, end, text);
        draft.setSelection(Math.min(draft.length(), start + text.length()));
        close();
    }

    private void fail(String message) {
        if (closed) return;
        close();
        error.accept(message);
    }

    void close() {
        if (closed) return;
        closed = true;
        main.removeCallbacksAndMessages(null);
        mic.cancel();
        decoder.close();
        dialog.dismiss();
        dismissed.run();
    }
}
