package ime.eevee;

import android.content.Intent;
import android.content.SharedPreferences;
import android.inputmethodservice.InputMethodService;
import android.os.Handler;
import android.os.Looper;
import android.text.InputType;
import android.view.KeyEvent;
import android.view.View;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputConnection;
import android.view.inputmethod.InputMethodManager;

import java.io.IOException;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;

/** Pinyin and AI drafts stay in the keyboard until the user commits a candidate. */
public final class KeyboardService extends InputMethodService {
    private final Handler ui = new Handler(Looper.getMainLooper());
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private KeyboardPanel panel;
    private final SharedPreferences.OnSharedPreferenceChangeListener skinListener = (prefs, key) -> {
        if (panel != null) {
            panel.refreshSkin();
            render();
        }
    };
    private boolean active, chinese, shift, numbersOnly, password, canAsk;
    private int symbols;
    private boolean loading = true, loaded;
    private String enter = "换行";
    private String spelling = "";
    private String[] words = new String[0];
    private String draft, output, error;
    private long generation;
    private Future<?> running;

    @Override public void onCreate() {
        super.onCreate();
        getSharedPreferences("appearance", MODE_PRIVATE).registerOnSharedPreferenceChangeListener(skinListener);
        worker.execute(() -> {
            boolean success = Pinyin.prepare(getApplicationContext());
            ui.post(() -> {
                loading = false;
                loaded = success;
                updateSpelling(spelling);
            });
        });
    }

    @Override public boolean onEvaluateFullscreenMode() {
        return false;
    }

    @Override public View onCreateInputView() {
        panel = new KeyboardPanel(this);
        render();
        return panel;
    }

    @Override public void onStartInput(EditorInfo info, boolean restarting) {
        super.onStartInput(info, restarting);
        clearSession();
        int type = info.inputType & InputType.TYPE_MASK_CLASS;
        int variation = info.inputType & InputType.TYPE_MASK_VARIATION;
        boolean text = type == InputType.TYPE_CLASS_TEXT;
        password = isPassword(info.inputType);
        numbersOnly = type == InputType.TYPE_CLASS_NUMBER || type == InputType.TYPE_CLASS_PHONE
                || type == InputType.TYPE_CLASS_DATETIME;
        canAsk = text && !password && (info.imeOptions & EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING) == 0;
        chinese = text && !password && variation != InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS
                && variation != InputType.TYPE_TEXT_VARIATION_WEB_EMAIL_ADDRESS
                && variation != InputType.TYPE_TEXT_VARIATION_URI
                && (info.imeOptions & EditorInfo.IME_FLAG_FORCE_ASCII) == 0;
        shift = false;
        symbols = 0;
        enter = actionLabel(info.imeOptions);
        render();
    }

    static boolean isPassword(int inputType) {
        int type = inputType & InputType.TYPE_MASK_CLASS;
        int variation = inputType & InputType.TYPE_MASK_VARIATION;
        if (type == InputType.TYPE_CLASS_NUMBER) return variation == InputType.TYPE_NUMBER_VARIATION_PASSWORD;
        return type == InputType.TYPE_CLASS_TEXT && (variation == InputType.TYPE_TEXT_VARIATION_PASSWORD
                || variation == InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD
                || variation == InputType.TYPE_TEXT_VARIATION_WEB_PASSWORD);
    }

    private static String actionLabel(int options) {
        if ((options & EditorInfo.IME_FLAG_NO_ENTER_ACTION) != 0) return "换行";
        switch (options & EditorInfo.IME_MASK_ACTION) {
            case EditorInfo.IME_ACTION_SEND: return "发送";
            case EditorInfo.IME_ACTION_GO: return "前往";
            case EditorInfo.IME_ACTION_NEXT: return "下一个";
            case EditorInfo.IME_ACTION_PREVIOUS: return "上一个";
            case EditorInfo.IME_ACTION_SEARCH: return "搜索";
            case EditorInfo.IME_ACTION_DONE: return "完成";
            default: return "换行";
        }
    }

    @Override public void onStartInputView(EditorInfo info, boolean restarting) {
        super.onStartInputView(info, restarting);
        active = true;
        if (panel != null) panel.refreshSkin();
        render();
    }

    @Override public void onFinishInputView(boolean finishingInput) {
        active = false;
        clearSession();
        super.onFinishInputView(finishingInput);
    }

    @Override public void onFinishInput() {
        active = false;
        clearSession();
        super.onFinishInput();
    }

    @Override public void onDestroy() {
        getSharedPreferences("appearance", MODE_PRIVATE).unregisterOnSharedPreferenceChangeListener(skinListener);
        active = false;
        clearSession();
        worker.shutdownNow();
        panel = null;
        super.onDestroy();
    }

    private void clearSession() {
        generation++;
        if (running != null) running.cancel(true);
        running = null;
        draft = output = error = null;
        spelling = "";
        words = new String[0];
        if (panel != null) panel.stopRepeat();
    }

    private void render() {
        if (panel == null) return;
        String status;
        if (!spelling.isEmpty()) status = loading ? "正在加载词库" : "点拼音直接输入";
        else if (password) status = "密码输入";
        else if (draft != null) status = "仅发送上方指令";
        else if (chinese && !loaded) status = loading ? "加载词库…" : "词库载入失败";
        else status = chinese ? "EEVEE  拼音" : numbersOnly ? "EEVEE" : "EEVEE  英文";
        panel.layoutKeys(chinese, shift, symbols, numbersOnly, password, draft == null ? enter : "生成");
        panel.showToolbar(spelling, words, status, canAsk, draft != null);
        panel.showAi(draft, output, error, running != null);
    }

    private void updateSpelling(String value) {
        spelling = value;
        words = Pinyin.candidates(value);
        render();
    }

    private void append(String text) {
        if (draft != null) {
            if (draft.length() + text.length() > 8000) {
                error = "指令最多 8000 字";
                return;
            }
            draft += text;
        } else {
            InputConnection input = getCurrentInputConnection();
            if (input != null) input.commitText(text, 1);
        }
    }

    void pick(String word) {
        if (!active || spelling.isEmpty() || running != null || output != null) return;
        append(word);
        updateSpelling("");
    }

    private void confirmWord() {
        if (!spelling.isEmpty()) pick(words.length > 0 ? words[0] : spelling);
    }

    void press(String key) {
        if (!active || running != null || output != null) return;
        error = null;
        if (key.equals("⌫")) {
            if (!spelling.isEmpty()) {
                updateSpelling(spelling.substring(0, spelling.length() - 1));
            } else if (draft != null) {
                if (!draft.isEmpty()) draft = draft.substring(0, draft.offsetByCodePoints(draft.length(), -1));
                render();
            } else {
                sendDownUpKeyEvents(KeyEvent.KEYCODE_DEL);
            }
            return;
        }
        if (key.equals(enter) || key.equals("生成")) {
            if (draft != null) submitAi();
            else if (!spelling.isEmpty()) pick(spelling);
            else if (!sendDefaultEditorAction(true)) sendDownUpKeyEvents(KeyEvent.KEYCODE_ENTER);
            return;
        }
        if (key.equals("空格")) {
            if (spelling.isEmpty()) append(" ");
            else confirmWord();
        } else if (key.equals("123") || key.equals("ABC") || key.equals("#+=")) {
            confirmWord();
            shift = false;
            symbols = key.equals("ABC") ? 0 : key.equals("#+=") ? 2 : 1;
        } else if (key.equals("中") || key.equals("EN")) {
            confirmWord();
            shift = false;
            symbols = 0;
            chinese = !chinese;
        } else if (key.equals("⇧")) {
            shift = !shift;
        } else if (chinese && symbols == 0 && ((key.charAt(0) >= 'a' && key.charAt(0) <= 'z')
                || (key.equals("'") && !spelling.isEmpty() && !spelling.endsWith("'")))) {
            if (spelling.length() >= 48) confirmWord();
            updateSpelling(spelling + key);
            return;
        } else {
            confirmWord();
            append(key);
            shift = false;
        }
        render();
    }

    void beginAi() {
        if (!active || !canAsk) return;
        if (!AiClient.isConfigured(this)) {
            launch(new Intent(this, AiSettingsActivity.class));
            return;
        }
        draft = "";
        render();
    }

    void closeAi() {
        clearSession();
        render();
    }

    void editAi() {
        output = null;
        render();
    }

    void submitAi() {
        if (!active || !canAsk || draft == null || running != null || output != null) return;
        confirmWord();
        if (draft.trim().isEmpty()) {
            error = "请先输入指令";
            render();
            return;
        }
        final String instruction = draft;
        final long ticket = ++generation;
        error = null;
        running = worker.submit(() -> {
            try {
                String text = AiClient.ask(getApplicationContext(), instruction);
                ui.post(() -> complete(ticket, text, null));
            } catch (IOException failed) {
                ui.post(() -> complete(ticket, null, failed.getMessage()));
            } catch (Exception failed) {
                ui.post(() -> complete(ticket, null, "生成失败，请重试"));
            }
        });
        render();
    }

    private void complete(long ticket, String text, String failure) {
        // Requests can finish after cancellation, a focus change or an editor restart.
        if (ticket != generation || !active || !canAsk) return;
        running = null;
        output = text;
        error = failure;
        render();
    }

    void insertAi() {
        InputConnection input = getCurrentInputConnection();
        if (active && canAsk && output != null && input != null && input.commitText(output, 1)) closeAi();
    }

    private void launch(Intent intent) {
        clearSession();
        requestHideSelf(0);
        startActivity(intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
    }

    void openTerminal() {
        launch(new Intent(this, TerminalActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_REORDER_TO_FRONT | Intent.FLAG_ACTIVITY_SINGLE_TOP));
    }

    void switchIme() {
        getSystemService(InputMethodManager.class).showInputMethodPicker();
    }
}
