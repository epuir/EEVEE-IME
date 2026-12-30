package ime.eevee;

import android.Manifest;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.ResultReceiver;
import android.os.SystemClock;
import android.provider.Settings;
import android.speech.RecognitionListener;
import android.speech.RecognizerIntent;
import android.speech.SpeechRecognizer;
import android.view.inputmethod.EditorInfo;

import java.io.IOException;
import java.util.Arrays;
import java.util.List;
import java.util.Objects;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicBoolean;

/** A single utterance bound to the initiating editor. Only a final result can be inserted. */
final class VoiceInput {
    enum Route { SENSE, DEVICE, SYSTEM, DIALOG, NONE }
    private final KeyboardService ime;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final String app;
    private final int field, type;
    private final boolean chinese;
    private SpeechRecognizer live;
    private DictationMic microphone;
    private SenseVoice decoder;
    private Route route;
    private boolean closed, micReady, held, permissionForHold;
    private long started;
    private String hypothesis = "";
    boolean inDialog;
    String heading, status, body, primary, secondary;
    Runnable action, alternative;

    VoiceInput(KeyboardService service, EditorInfo info, boolean chinese, boolean drafting, boolean web) {
        ime = service;
        app = info.packageName;
        field = info.fieldId;
        type = info.inputType;
        this.chinese = chinese;
        heading = !drafting ? "语音输入" : web ? "口述搜索词" : "口述 AI 指令";
    }

    static boolean allowed(EditorInfo info) {
        return KeyboardService.allowsAssistance(info) && (info.imeOptions & EditorInfo.IME_FLAG_FORCE_ASCII) == 0;
    }

    boolean matches(EditorInfo info) {
        return allowed(info) && Objects.equals(info.packageName, app) && info.fieldId == field && info.inputType == type;
    }

    static Route choose(boolean device, boolean service, boolean dialog) {
        return device ? Route.DEVICE : service ? Route.SYSTEM : dialog ? Route.DIALOG : Route.NONE;
    }

    static Intent request(boolean chinese, boolean partial) {
        return new Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
                .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
                .putExtra(RecognizerIntent.EXTRA_LANGUAGE, chinese ? "zh-CN" : "en-US")
                .putExtra(RecognizerIntent.EXTRA_PARTIAL_RESULTS, partial)
                .putExtra(RecognizerIntent.EXTRA_MAX_RESULTS, 1)
                .putExtra(RecognizerIntent.EXTRA_PREFER_OFFLINE, true);
    }

    static String first(List<String> choices) {
        if (choices != null) for (String text : choices) {
            if (text != null && !text.trim().isEmpty()) return text.trim();
        }
        return "";
    }

    private Route available(boolean local, boolean service) {
        try {
            return choose(local && Build.VERSION.SDK_INT >= 31 && SpeechRecognizer.isOnDeviceRecognitionAvailable(ime),
                    service && SpeechRecognizer.isRecognitionAvailable(ime),
                    request(chinese, false).resolveActivity(ime.getPackageManager()) != null);
        } catch (RuntimeException unavailable) { return Route.NONE; }
    }

    static boolean useSystem(android.content.Context context) {
        return context.getSharedPreferences("keyboard", 0).getBoolean("useSystemDictation", false);
    }

    void begin(boolean fromSpace) {
        held = fromSpace;
        begin();
    }

    private void begin() { prepare(useSystem(ime) ? available(true, true) : Route.SENSE, false); }

    boolean holding() { return held && recording(); }

    int remainingSeconds() {
        return microphone == null ? -1 : (int) Math.max(0, 30 - (SystemClock.elapsedRealtime() - started) / 1000);
    }

    void releaseSpace(boolean cancelled) {
        if (!holding()) return;
        if (cancelled) ime.cancelVoice();
        else stop();
    }

    private boolean granted() {
        return ime.checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED;
    }

    private void prepare(Route next, boolean explain) {
        if (!ime.acceptsVoice(this)) return;
        hypothesis = "";
        route = next;
        if (next == Route.NONE) {
            held = false;
            show("未找到系统语音识别", "请在手机设置中启用支持听写的语音服务，或切换到带语音的键盘。",
                    "重新检测", this::begin, "用离线听写", () -> prepare(Route.SENSE, false));
        } else if ((next == Route.SYSTEM || next == Route.DIALOG) && (explain || !ime.getSharedPreferences("keyboard", 0)
                .getBoolean("systemSpeechNotice", false))) {
            held = false;
            show("使用系统语音识别", "系统语音服务可能联网处理声音。伊布不保存录音，识别后只填入文字。",
                    "继续", () -> {
                        ime.getSharedPreferences("keyboard", 0).edit().putBoolean("systemSpeechNotice", true).apply();
                        prepare(next, false);
                    }, null, null);
        } else if (next == Route.DIALOG || !granted()) {
            permissionForHold = held && next != Route.DIALOG;
            held = false;
            openDialog(next == Route.DIALOG);
        } else if (next == Route.SENSE) {
            listenOffline();
        } else {
            listen();
        }
    }

    private void openDialog(boolean dictate) {
        inDialog = true;
        show(dictate ? "等待系统听写" : "等待麦克风授权", "如未弹出窗口，请检查伊布的后台弹窗权限。",
                null, null, null, null);
        Runnable expired = () -> {
            if (closed || !inDialog) return;
            inDialog = false;
            if (!ime.acceptsVoice(this)) ime.cancelVoice();
            else show("系统窗口未返回", "请检查伊布的后台弹窗权限，再回到原输入框重试。", "重试", this::begin, null, null);
        };
        main.postDelayed(expired, 6000);
        ResultReceiver receiver = new ResultReceiver(main) {
            @Override protected void onReceiveResult(int code, Bundle answer) {
                if (closed || !inDialog) return;
                main.removeCallbacksAndMessages(null);
                if (code == VoiceDialogActivity.OPENED) {
                    main.postDelayed(expired, 90000);
                    return;
                }
                // The permission activity can finish before the original editor regains focus.
                main.postDelayed(() -> {
                    if (closed) return;
                    ime.restoreVoiceEditor(VoiceInput.this);
                    main.postDelayed(() -> returned(code, answer), 500);
                }, 320);
            }
        };
        try {
            ime.startActivity(new Intent(ime, VoiceDialogActivity.class)
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_EXCLUDE_FROM_RECENTS)
                    .putExtra("reply", receiver).putExtra("dictate", dictate).putExtra("chinese", chinese));
        } catch (RuntimeException unavailable) {
            main.removeCallbacksAndMessages(null);
            returned(VoiceDialogActivity.UNAVAILABLE, null);
        }
    }

    private void returned(int code, Bundle answer) {
        if (closed) return;
        inDialog = false;
        if (!ime.acceptsVoice(this)) { ime.cancelVoice(); return; }
        // Never start a microphone or insert text merely because an external window closed.
        if (code == VoiceDialogActivity.DICTATE) {
            String result = answer == null ? "" : answer.getString("text", "");
            if (result.isEmpty()) ime.cancelVoice();
            else show("确认听写内容", result, "填入", () -> ime.finishVoice(this, result), "重说", this::begin);
        } else if (code == VoiceDialogActivity.MIC && granted() && permissionForHold) {
            ime.cancelVoice();
            android.widget.Toast.makeText(ime, "麦克风已就绪，请重新长按空格说话", android.widget.Toast.LENGTH_SHORT).show();
        } else if (code == VoiceDialogActivity.MIC && granted()) {
            show("麦克风已就绪", "点「开始说话」进行听写，停顿后自动填入文字。", "开始说话",
                    () -> prepare(route, false), null, null);
        } else if (code == VoiceDialogActivity.BLOCKED) {
            show("麦克风权限未开启", "请在伊布的应用权限中允许使用麦克风。", "去设置", () -> {
                try {
                    ime.startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                            Uri.parse("package:" + ime.getPackageName())).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
                    ime.cancelVoice();
                } catch (RuntimeException unavailable) { fail(SpeechRecognizer.ERROR_INSUFFICIENT_PERMISSIONS); }
            }, null, null);
        } else if (code == VoiceDialogActivity.MIC) fail(SpeechRecognizer.ERROR_INSUFFICIENT_PERMISSIONS);
        else show("无法打开系统窗口", "请检查弹窗权限和语音服务。", "重试", this::begin, null, null);
    }

    private void show(String label, String text, String button, Runnable click, String more, Runnable extra) {
        status = label;
        body = text;
        primary = button;
        action = click;
        secondary = more;
        alternative = extra;
        ime.voiceChanged(this);
    }

    boolean recording() { return (live != null || microphone != null) && action != null; }

    private void listenOffline() {
        if (closed || microphone != null) return;
        SenseVoice engine = new SenseVoice(ime);
        if (!engine.start()) {
            held = false;
            show("无法启动离线识别", "请稍后重试，或检查手机的可用内存。", "重试", this::begin, null, null);
            return;
        }
        decoder = engine;
        DictationMic mic = new DictationMic();
        microphone = mic;
        started = SystemClock.elapsedRealtime();
        micReady = false;
        show("正在开启麦克风…", "SenseVoice · 全程在手机上识别", "完成", this::stop);
        main.postDelayed(() -> offlineFailure(mic, "离线听写超时，请重试"), 55000);
        boolean pressToTalk = held;
        new Thread(() -> {
            // AudioRecord must keep draining while the isolated process is busy. At most one
            // preview may be outstanding. The final pass always runs next on the same worker.
            ExecutorService inference = Executors.newSingleThreadExecutor();
            AtomicBoolean busy = new AtomicBoolean();
            try {
                float[] audio = mic.record(db -> main.post(() -> level(mic, db)), pressToTalk, utterance -> {
                    if (!busy.compareAndSet(false, true)) return false;
                    float[] snapshot = utterance.finish();
                    inference.execute(() -> {
                        try { recognize(mic, engine, snapshot, false); }
                        finally { busy.set(false); }
                    });
                    return true;
                });
                main.post(() -> processing(mic));
                inference.execute(() -> recognize(mic, engine, audio, true));
            } catch (IOException error) {
                main.post(() -> offlineFailure(mic, error.getMessage()));
            } catch (RuntimeException | OutOfMemoryError failure) {
                main.post(() -> offlineFailure(mic, "无法完成离线识别，请稍后重试"));
            } finally {
                inference.shutdown();
            }
        }, "EEVEE dictation").start();
    }

    private void recognize(DictationMic mic, SenseVoice engine, float[] audio, boolean complete) {
        try {
            String text = complete ? engine.decode(audio) : engine.preview(audio);
            main.post(() -> {
                if (microphone != mic || closed) return;
                if (!ime.acceptsVoice(this)) { ime.cancelVoice(); return; }
                if (!complete) preview(text);
                else if (text.isEmpty()) offlineFailure(mic, "没听清，请靠近麦克风再说一次");
                else ime.finishVoice(this, text);
            });
        } catch (IOException error) {
            if (complete) main.post(() -> offlineFailure(mic, error.getMessage()));
        } catch (RuntimeException | OutOfMemoryError error) {
            if (complete) main.post(() -> offlineFailure(mic, "无法完成离线识别，请稍后重试"));
        } finally {
            Arrays.fill(audio, 0f);
        }
    }

    static String partialText(String text) {
        // Offline inference punctuates even an unfinished phrase at every snapshot boundary.
        return text.replaceFirst("[。！？!?.,，…]+$", "").trim();
    }

    private void preview(String text) {
        text = partialText(text);
        if (text.isEmpty() || text.equals(hypothesis) || !recording()) return;
        hypothesis = body = text;
        ime.voicePreview(this, text);
    }

    private void level(DictationMic mic, float db) {
        if (microphone != mic || !recording()) return;
        if (!ime.acceptsVoice(this)) { ime.cancelVoice(); return; }
        if (!micReady) {
            micReady = true;
            show("正在听 · SenseVoice 离线", held ? "说话时会在这里显示文字" : "说完停顿或点「完成」\n每次最长 30 秒", "完成", this::stop);
        }
        ime.voiceLevel(db);
    }

    private void processing(DictationMic mic) {
        if (microphone == mic && recording()) {
            held = false;
            show("正在校正整句…", hypothesis.isEmpty() ? "正在将语音转成文字。" : hypothesis, null, null);
        }
    }

    private void offlineFailure(DictationMic mic, String why) {
        if (microphone != mic || closed) return;
        ime.discardPreview(this);
        release();
        show("离线听写未完成", why, "重试", () -> prepare(Route.SENSE, false));
    }

    private void show(String label, String text, String button, Runnable click) {
        show(label, text, button, click, null, null);
    }

    private void listen() {
        if (live != null || closed) return;
        try {
            live = Build.VERSION.SDK_INT >= 31 && route == Route.DEVICE
                    ? SpeechRecognizer.createOnDeviceSpeechRecognizer(ime) : SpeechRecognizer.createSpeechRecognizer(ime);
            live.setRecognitionListener(new Listener(live));
            show("正在开启麦克风…", "", "完成", this::stop, null, null);
            timeout(8000);
            live.startListening(request(chinese, true));
        } catch (SecurityException denied) { fail(SpeechRecognizer.ERROR_INSUFFICIENT_PERMISSIONS); }
        catch (RuntimeException failed) { fail(SpeechRecognizer.ERROR_CLIENT); }
    }

    private void timeout(long delay) {
        main.removeCallbacksAndMessages(null);
        main.postDelayed(() -> fail(SpeechRecognizer.ERROR_SPEECH_TIMEOUT), delay);
    }

    private void stop() {
        held = false;
        if (microphone != null) {
            microphone.stop();
            processing(microphone);
            return;
        }
        if (live == null || !recording()) return;
        finishing();
        try { live.stopListening(); }
        catch (RuntimeException failed) { fail(SpeechRecognizer.ERROR_CLIENT); }
    }

    private void finishing() {
        timeout(8000);
        show("正在识别…", body.isEmpty() ? "正在等待系统返回文字" : body, null, null, null, null);
    }

    static String problem(int code) {
        return switch (code) {
            case SpeechRecognizer.ERROR_NO_MATCH, SpeechRecognizer.ERROR_SPEECH_TIMEOUT -> "没听清，请靠近麦克风再说一次。";
            case SpeechRecognizer.ERROR_INSUFFICIENT_PERMISSIONS -> "请允许伊布和系统语音服务使用麦克风。";
            case SpeechRecognizer.ERROR_AUDIO, SpeechRecognizer.ERROR_RECOGNIZER_BUSY -> "麦克风或语音服务正忙，请稍后重试。";
            case SpeechRecognizer.ERROR_NETWORK, SpeechRecognizer.ERROR_NETWORK_TIMEOUT -> "语音服务无法联网，请检查网络后重试。";
            case SpeechRecognizer.ERROR_LANGUAGE_NOT_SUPPORTED, SpeechRecognizer.ERROR_LANGUAGE_UNAVAILABLE ->
                    "当前语音服务不支持此语言，或尚未安装语言包。";
            default -> "无法使用当前语音服务，请检查手机的语音识别设置。";
        };
    }

    private void fail(int code) {
        ime.discardPreview(this);
        release();
        if (closed) return;
        if (route == Route.SENSE) {
            show("麦克风权限未开启", "请允许伊布使用麦克风，才能在手机上听写。", "重试", this::begin);
            return;
        }
        Route fallback = route == Route.DIALOG ? Route.NONE : available(false, route == Route.DEVICE);
        String extra = fallback == Route.NONE ? null : fallback == Route.SYSTEM ? "改用系统识别" : "用系统听写窗口";
        show("听写未完成", problem(code), "重试", this::begin, extra, () -> prepare(fallback, true));
    }

    private void release() {
        held = false;
        hypothesis = "";
        main.removeCallbacksAndMessages(null);
        if (microphone != null) microphone.cancel();
        microphone = null;
        if (decoder != null) decoder.close();
        decoder = null;
        SpeechRecognizer recognizer = live;
        live = null;
        if (recognizer != null) {
            try { recognizer.cancel(); } catch (RuntimeException ignored) { }
            try { recognizer.destroy(); } catch (RuntimeException ignored) { }
        }
    }

    void close() {
        closed = true;
        inDialog = false;
        release();
        body = "";
        action = alternative = null;
    }

    private final class Listener implements RecognitionListener {
        private final SpeechRecognizer source;
        Listener(SpeechRecognizer recognizer) { source = recognizer; }

        private boolean current() { return source == live && !closed && ime.acceptsVoice(VoiceInput.this); }
        @Override public void onReadyForSpeech(Bundle params) {
            if (!current() || !recording()) return;
            status = "请说话 · " + (chinese ? "普通话" : "英语") + (route == Route.DEVICE ? " · 本机" : " · 系统");
            timeout(45000);
            ime.voiceChanged(VoiceInput.this);
        }
        @Override public void onBeginningOfSpeech() { }
        @Override public void onRmsChanged(float db) {
            if (source == live && recording()) ime.voiceLevel(db);
        }
        @Override public void onBufferReceived(byte[] buffer) { }
        @Override public void onEndOfSpeech() { if (current() && recording()) finishing(); }
        @Override public void onError(int error) { if (source == live) fail(error); }
        @Override public void onPartialResults(Bundle results) {
            if (!current() || results == null) return;
            String words = first(results.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION));
            preview(words);
        }
        @Override public void onResults(Bundle results) {
            if (!current()) return;
            String words = results == null ? "" : first(results.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION));
            if (words.isEmpty()) fail(SpeechRecognizer.ERROR_NO_MATCH);
            else ime.finishVoice(VoiceInput.this, words);
        }
        @Override public void onEvent(int eventType, Bundle params) { }
    }
}
