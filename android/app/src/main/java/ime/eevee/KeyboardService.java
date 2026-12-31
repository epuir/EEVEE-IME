package ime.eevee;

import android.content.Intent;
import android.content.SharedPreferences;
import android.content.res.Configuration;
import android.graphics.Bitmap;
import android.inputmethodservice.InputMethodService;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.text.InputType;
import android.view.KeyEvent;
import android.view.View;
import android.view.Window;
import android.view.WindowInsetsController;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputConnection;
import android.view.inputmethod.InputMethodManager;

import java.io.IOException;
import java.util.Collections;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;

/** Pinyin and AI drafts stay in the keyboard until the user commits a candidate. */
public final class KeyboardService extends InputMethodService {
    private final Handler ui = new Handler(Looper.getMainLooper());
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final ExecutorService stickerDisk = Executors.newSingleThreadExecutor();
    private final ExecutorService stickerNetwork = Executors.newFixedThreadPool(2);
    private StickerSession stickers;
    private boolean choosingPersona;
    enum Tray { MORE, ORDER, CLIP }
    private Tray tray;
    private List<KeyboardTool> tools;
    private KeyboardEdit edit;
    private TypingSession typing;
    private KeyboardPanel panel;
    private VoiceInput voice;
    private VoiceComposition voiceComposition;
    private int selectionStart, selectionEnd;
    private final SharedPreferences.OnSharedPreferenceChangeListener skinListener =
            (prefs, key) -> refreshAppearance(false);
    private boolean active, chinese, shift, numbersOnly, password, canAsk;
    private int symbols;
    private boolean loading = true, loaded;
    private String enter = "换行";
    private String spelling = "";
    private String[] words = new String[0];
    private String draft, error;
    private InputScene detectedScene = InputScene.GENERAL, manualScene;
    private KeyboardReply output;
    private WebKeys web;
    private boolean address;
    private int selected;
    private boolean attachScreen, pickingGallery, reviewingImages, imagesFolded;
    private FoldedEditor hiddenFoldedEditor;
    private final Runnable expireFolded = this::clearSession;
    private final KeyboardImages images = new KeyboardImages();
    private AiProfile destination;
    private long generation;
    private Future<?> running;
    private final Runnable sharingChanged = () -> {
        if (active && panel != null && !ScreenCaptureService.capturing(this)) render();
    };
    private final Runnable typingChanged = () -> {
        if (!active || panel == null || voice != null) return;
        typing.boundary();
        panel.resetTypingFeedback();
        updateSpelling(spelling);
    };

    @Override public void onCreate() {
        super.onCreate();
        typing = new TypingSession(getApplicationContext());
        tools = KeyboardTool.read(KeyboardTool.settings(this));
        TypingPrefs.get(this).watch(typingChanged);
        ScreenCaptureService.watch(sharingChanged);
        getSharedPreferences("appearance", MODE_PRIVATE).registerOnSharedPreferenceChangeListener(skinListener);
        worker.execute(() -> {
            boolean success = Pinyin.prepare(getApplicationContext());
            ChatLexicon lexicon = ChatLexicon.load(getApplicationContext());
            ui.post(() -> {
                typing.lexicon = lexicon;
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

    @Override public void onConfigurationChanged(Configuration config) {
        super.onConfigurationChanged(config);
        refreshAppearance(false);
    }

    private void refreshAppearance(boolean startingInput) {
        if (!active || panel == null) return;
        Skin skin = Skin.current(this);
        if (panel.refreshSkin(skin) || startingInput) render();
        updateNavigationBar(skin);
    }

    @SuppressWarnings("deprecation")
    private void updateNavigationBar(Skin skin) {
        Window window = getWindow() == null ? null : getWindow().getWindow();
        if (window == null) return;
        if (Build.VERSION.SDK_INT < 35) window.setNavigationBarColor(skin.wash);
        if (Build.VERSION.SDK_INT >= 30) {
            WindowInsetsController bars = window.getInsetsController();
            int flag = WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
            if (bars != null) bars.setSystemBarsAppearance(skin.dark ? 0 : flag, flag);
        } else {
            View decor = window.getDecorView();
            int flags = decor.getSystemUiVisibility();
            int light = View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR;
            decor.setSystemUiVisibility(skin.dark ? flags & ~light : flags | light);
        }
    }

    @Override public void onStartInput(EditorInfo info, boolean restarting) {
        super.onStartInput(info, restarting);
        selectionStart = info.initialSelStart;
        selectionEnd = info.initialSelEnd;
        boolean resumingFold = hiddenFoldedEditor != null && hiddenFoldedEditor.acceptStart(info);
        if ((awaitingDialog() || resumingFold) && info.inputType == InputType.TYPE_NULL) {
            // System consent windows can briefly become the active, non-editable input client.
            active = canAsk = false;
            return;
        }
        // The transparent consent task may temporarily close the input view. Never carry the
        // command over to another app, another editor, or a restricted field.
        boolean returning = resumingFold
                || (ScreenCaptureService.keepsDraftAcrossFocus(this) && ScreenCaptureService.matches(this, info))
                || (voice != null && voice.inDialog && voice.matches(info));
        if (!returning) clearSession();
        int type = info.inputType & InputType.TYPE_MASK_CLASS;
        int variation = info.inputType & InputType.TYPE_MASK_VARIATION;
        boolean text = type == InputType.TYPE_CLASS_TEXT;
        password = isPassword(info.inputType);
        numbersOnly = type == InputType.TYPE_CLASS_NUMBER || type == InputType.TYPE_CLASS_PHONE
                || type == InputType.TYPE_CLASS_DATETIME;
        canAsk = allowsAssistance(info);
        address = canAsk && variation == InputType.TYPE_TEXT_VARIATION_URI;
        if (returning && !canAsk) clearSession();
        chinese = text && !password && variation != InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS
                && variation != InputType.TYPE_TEXT_VARIATION_WEB_EMAIL_ADDRESS
                && variation != InputType.TYPE_TEXT_VARIATION_URI
                && (info.imeOptions & EditorInfo.IME_FLAG_FORCE_ASCII) == 0;
        shift = false;
        symbols = 0;
        enter = actionLabel(info.imeOptions);
        render();
        ScreenCaptureService.editorChanged(this);
    }

    static boolean allowsAssistance(EditorInfo info) {
        if (info == null || (info.inputType & InputType.TYPE_MASK_CLASS) != InputType.TYPE_CLASS_TEXT
                || isPassword(info.inputType)) return false;
        if ((info.imeOptions & EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING) == 0) return true;
        // Keep the no-learning hint for every IME. Only these first-party text fields
        // opt into explicit dictation and AI commands, never a whole app or a WebView.
        return "ime.eevee".equals(info.packageName)
                && (info.imeOptions & EditorInfo.IME_FLAG_FORCE_ASCII) == 0
                && (info.inputType & InputType.TYPE_MASK_VARIATION) == InputType.TYPE_TEXT_VARIATION_NORMAL
                && (info.fieldId == R.id.chat_composer || info.fieldId == R.id.web_search
                    || info.fieldId == R.id.launcher_search);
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
        if ((ScreenCaptureService.keepsDraftAcrossFocus(this) || hiddenFoldedEditor != null)
                && info.inputType == InputType.TYPE_NULL) {
            active = canAsk = false;
            if (panel != null) panel.clearAi();
            return;
        }
        if (hiddenFoldedEditor != null) {
            if (!canAsk || !hiddenFoldedEditor.matches(info)) clearSession();
            else releaseFoldedTimer();
        }
        active = true;
        if (panel != null) panel.resetTypingFeedback();
        if ((ScreenCaptureService.capturing(this) && !ScreenCaptureService.matches(this, info))
                || (voice != null && !voice.matches(info))) {
            clearSession();
        }
        refreshAppearance(true);
        ScreenCaptureService.editorChanged(this);
    }

    @Override public void onWindowShown() {
        super.onWindowShown();
        refreshAppearance(false);
        ScreenCaptureService.editorChanged(this);
    }

    @Override public void onUpdateSelection(int oldStart, int oldEnd, int start, int end,
                                            int composingStart, int composingEnd) {
        super.onUpdateSelection(oldStart, oldEnd, start, end, composingStart, composingEnd);
        selectionStart = start;
        selectionEnd = end;
        if (active && (start != oldStart || end != oldEnd) && typing.moved(start, end)) {
            updateSpelling(spelling);
        } else if (active && (start != end) != (oldStart != oldEnd) && draft == null
                && spelling.isEmpty() && stickers == null && voice == null && tray != Tray.ORDER) {
            render();
        }
        if (voiceComposition != null && !voiceComposition.selectionChanged(start, end, composingStart, composingEnd)) {
            cancelVoice();
        }
    }

    @Override public void onFinishInputView(boolean finishingInput) {
        active = false;
        if (!awaitingDialog()) finishOrHoldFolded();
        super.onFinishInputView(finishingInput);
    }

    @Override public void onFinishInput() {
        active = false;
        if (!awaitingDialog()) finishOrHoldFolded();
        super.onFinishInput();
    }

    @Override public void onUnbindInput() {
        if (imagesFolded || stickers != null) clearSession();
        super.onUnbindInput();
    }

    @Override public void onWindowHidden() {
        typing.boundary();
        if (voice != null && !voice.inDialog) cancelVoice();
        if (stickers != null) closeStickers(stickers, false);
        super.onWindowHidden();
    }

    @Override public void onDestroy() {
        TypingPrefs.get(this).unwatch(typingChanged);
        ScreenCaptureService.unwatch(sharingChanged);
        ScreenCaptureService.stopSharing();
        getSharedPreferences("appearance", MODE_PRIVATE).unregisterOnSharedPreferenceChangeListener(skinListener);
        active = false;
        clearSession();
        worker.shutdownNow();
        stickerNetwork.shutdownNow();
        stickerDisk.shutdown();
        panel = null;
        super.onDestroy();
    }

    private boolean awaitingDialog() {
        return ScreenCaptureService.keepsDraftAcrossFocus(this) || (voice != null && voice.inDialog);
    }

    // A scrolling list may first hide the IME, then become a non-editable input client.
    // Do not reopen it automatically or retain any surrounding text from EditorInfo.
    private void finishOrHoldFolded() {
        if (hiddenFoldedEditor != null) return;
        EditorInfo info = getCurrentInputEditorInfo();
        if (!imagesFolded || !reviewingImages || !canAsk || info == null || info.packageName == null) {
            clearSession();
            return;
        }
        hiddenFoldedEditor = new FoldedEditor(info);
        ui.postDelayed(expireFolded, EditorReturn.LIFETIME);
    }

    static final class FoldedEditor {
        final String app;
        final int field, type, options;
        final long until = SystemClock.elapsedRealtime() + EditorReturn.LIFETIME;
        boolean scrolled;

        FoldedEditor(EditorInfo info) {
            app = info.packageName;
            field = info.fieldId;
            type = info.inputType;
            options = info.imeOptions;
        }

        boolean acceptStart(EditorInfo info) {
            if (field <= 0 || !app.equals(info.packageName) || SystemClock.elapsedRealtime() >= until) return false;
            if (info.inputType == InputType.TYPE_NULL) {
                scrolled = true;
                return true;
            }
            if (!scrolled || !matches(info)) return false;
            scrolled = false;
            return true;
        }

        boolean matches(EditorInfo info) {
            return SystemClock.elapsedRealtime() < until && app.equals(info.packageName)
                    && field == info.fieldId && type == info.inputType && options == info.imeOptions;
        }
    }

    private void releaseFoldedTimer() {
        hiddenFoldedEditor = null;
        ui.removeCallbacks(expireFolded);
    }

    private void clearSession() {
        choosingPersona = false;
        tray = null;
        edit = null;
        typing.boundary();
        if (stickers != null) stickers.cancel();
        stickers = null;
        releaseFoldedTimer();
        discardPreview(voice);
        if (voice != null) voice.close();
        voice = null;
        ui.removeCallbacks(expirePage);
        web = null;
        ScreenCaptureService.cancel(this);
        pickingGallery = reviewingImages = imagesFolded = false;
        images.clear();
        destination = null;
        generation++;
        if (running != null) running.cancel(true);
        running = null;
        draft = error = null;
        detectedScene = InputScene.GENERAL;
        manualScene = null;
        output = null;
        selected = 0;
        spelling = "";
        words = new String[0];
        if (panel != null) {
            panel.resetTypingFeedback();
            panel.resetCandidates();
            panel.stopRepeat();
            panel.clearAi();
        }
    }

    boolean canChoosePersona() {
        if (edit != null && edit.action == KeyboardTool.TRANSLATE) return false;
        return active && canAsk && web == null && running == null && voice == null && stickers == null
                && output == null && !reviewingImages && !ScreenCaptureService.capturing(this)
                && StickerTopics.allowed(getCurrentInputEditorInfo()) && (draft == null || !scene().search());
    }

    PersonaBook.Role writingRole(String instruction) {
        if (web != null || !canAsk || !StickerTopics.allowed(getCurrentInputEditorInfo())) return null;
        return PersonaBook.get(this).forWriting(Skin.current(this), scene(), instruction);
    }

    void showPersonas() {
        if (!canChoosePersona()) return;
        choosingPersona = true;
        render();
    }

    void closePersonas() {
        choosingPersona = false;
        render();
    }

    void choosePersona(String id) {
        if (!choosingPersona || !canChoosePersona()) return;
        PersonaBook book = PersonaBook.get(this);
        book.select(id);
        PersonaBook.Role role = book.active(Skin.current(this));
        closePersonas();
        android.widget.Toast.makeText(this, role == null ? "已恢复原语气" :
                (PersonaBook.FOLLOW.equals(id) ? "跟随皮肤 · " : "已切换到") + role.name,
                android.widget.Toast.LENGTH_SHORT).show();
    }

    private boolean canEditPersona() {
        // Opening another activity ends the IME session. Keep all pending text and images in place.
        return draft == null && spelling.isEmpty() && images.empty() && !ScreenCaptureService.sharing();
    }

    void editPersona(PersonaBook.Role role) {
        if (!choosingPersona || !canChoosePersona() || !canEditPersona()) return;
        Intent intent = new Intent(this, PersonaActivity.class).addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP);
        if (role != null) intent.putExtra("role", role.id);
        launch(intent);
    }

    boolean allowStickers() {
        return active && canAsk && voice == null && draft == null
                && web == null && output == null && running == null && stickers == null
                && !ScreenCaptureService.capturing(this) && StickerTopics.allowed(getCurrentInputEditorInfo());
    }

    void openStickers(String topic) {
        openStickers(topic, StickerSession.Tab.LOCAL);
    }

    void openFaces(boolean custom) {
        if (!toolbarReady() || tray == Tray.ORDER || !allowStickers()) return;
        boolean imported = StickerImportActivity.consumeImported();
        openStickers("开心", imported || custom ? StickerSession.Tab.CUSTOM : StickerSession.Tab.LOCAL);
    }

    private void openStickers(String topic, StickerSession.Tab source) {
        if (!allowStickers() || !StickerTopics.valid(topic) || getCurrentInputConnection() == null) return;
        tray = null;
        typing.boundary();
        stickers = new StickerSession(this, topic, spelling, chinese, shift, symbols, stickerDisk, stickerNetwork);
        spelling = "";
        words = new String[0];
        stickers.open(source, topic);
    }

    void importSticker(StickerSession session) {
        if (!currentStickers(session) || session.tab != StickerSession.Tab.CUSTOM
                || session.original != null || !isInputViewShown() || ScreenCaptureService.capturing(this)) return;
        try { launch(new Intent(this, StickerImportActivity.class)); }
        catch (RuntimeException unavailable) { notice("无法打开相册，请稍后重试"); }
    }

    boolean currentStickers(StickerSession session) {
        return session == stickers && active && canAsk && StickerTopics.allowed(getCurrentInputEditorInfo());
    }

    void refreshStickers(StickerSession session) {
        if (currentStickers(session)) render();
    }

    void editStickerText(StickerSession session) {
        if (!currentStickers(session)) return;
        chinese = true;
        shift = false;
        symbols = 0;
        updateSpelling("");
    }

    void finishStickerText(StickerSession session, boolean apply) {
        if (!currentStickers(session)) return;
        if (apply) confirmWord();
        spelling = "";
        words = new String[0];
        if (panel != null) panel.stopRepeat();
    }

    void closeStickers(StickerSession session, boolean used) {
        if (session != stickers) return;
        session.cancel();
        stickers = null;
        chinese = session.chinese;
        shift = session.shift;
        symbols = session.symbols;
        updateSpelling(used ? "" : session.spelling);
    }

    @Override public boolean onKeyDown(int code, KeyEvent event) {
        if (code == KeyEvent.KEYCODE_BACK && tray != null) {
            if (event.getRepeatCount() == 0) showTray(tray == Tray.ORDER ? Tray.MORE : null);
            return true;
        }
        if (code == KeyEvent.KEYCODE_BACK && choosingPersona) {
            if (event.getRepeatCount() == 0) closePersonas();
            return true;
        }
        if (code == KeyEvent.KEYCODE_BACK && predictions().length > 0) {
            dismissPredictions();
            return true;
        }
        if (code == KeyEvent.KEYCODE_BACK && stickers != null) {
            if (event.getRepeatCount() == 0) stickers.back();
            return true;
        }
        return super.onKeyDown(code, event);
    }

    private void render() {
        if (panel == null) return;
        if (tray != null) {
            if (toolbarReady()) {
                panel.showTray(tray, tools);
                return;
            }
            tray = null;
        }
        if (choosingPersona) {
            if (canChoosePersona()) {
                panel.showPersonas(canEditPersona());
                return;
            }
            choosingPersona = false;
        }
        if (stickers != null) {
            if (stickers.edit != null) {
                panel.layoutKeys(chinese, shift, symbols, false, false, "完成");
                panel.spaceVoice(false);
            }
            panel.showStickers(stickers, spelling, words);
            return;
        }
        boolean capturing = ScreenCaptureService.capturing(this);
        if ((capturing && !pickingGallery) || (reviewingImages && imagesFolded)) {
            panel.showCaptureStrip(capturing, images.size(), !capturing && VoiceInput.allowed(getCurrentInputEditorInfo()));
            return;
        }
        if (voice != null) {
            panel.showVoice(voice, draft != null);
            return;
        }
        String status;
        if (!spelling.isEmpty()) status = loading ? "正在加载词库" : "点拼音直接输入";
        else if (password) status = "密码输入";
        else if (draft != null) status = attachScreen ? "先预览" : "仅发文字";
        else if (chinese && !loaded) status = loading ? "加载词库…" : "词库载入失败";
        else status = chinese ? "EEVEE  拼音" : numbersOnly ? "EEVEE" : "EEVEE  英文";
        if (web != null && !web.editing && output == null) {
            panel.showWeb(web, running != null);
            return;
        }
        boolean finding = web != null && web.editing;
        if (finding) status = WebSearch.provider(this) + " · 仅文字";
        String action = finding ? "搜索" : attachScreen || !images.empty() ? "预览" : "生成";
        boolean canSpeak = canAsk && !reviewingImages && VoiceInput.allowed(getCurrentInputEditorInfo());
        panel.layoutKeys(chinese, shift, symbols, numbersOnly, password, draft == null ? enter : action);
        panel.spaceVoice(canSpeak && spelling.isEmpty());
        panel.showToolbar(spelling, words, status, canAsk, draft != null, attachScreen, "".equals(draft),
                finding, images.size());
        panel.showAi(draft, output, selected, error, running != null, capturing,
                action, reviewingImages ? images : null, destination,
                web != null && output != null, canSpeak && spelling.isEmpty());
    }

    private void updateSpelling(String value) {
        spelling = value;
        words = typing.rank(value, Pinyin.candidates(value), regularTyping());
        render();
    }

    private boolean regularTyping() {
        return active && chinese && symbols == 0 && stickers == null && draft == null && web == null
                && voice == null && output == null && running == null && canPreviewKeys();
    }

    boolean canPreviewKeys() {
        return active && !password && !numbersOnly && TypingPrefs.allowsTypingHistory(getCurrentInputEditorInfo());
    }

    void pressAt(String key, float x, float y) {
        if (regularTyping() && TypingPrefs.get(this).correction()) typing.touches.touch(spelling.length(), x, y);
        press(key);
    }

    boolean canSlideCursor() {
        return canPreviewKeys() && draft == null && stickers == null && web == null && voice == null
                && output == null && running == null && spelling.isEmpty() && getCurrentInputConnection() != null;
    }

    void slideCursor(int steps) {
        if (steps == 0 || !canSlideCursor()) return;
        typing.boundary();
        // Let the editor move by its own grapheme boundaries, including emoji sequences.
        for (int i = 0; i < Math.min(30, Math.abs(steps)); i++)
            sendDownUpKeyEvents(steps < 0 ? KeyEvent.KEYCODE_DPAD_LEFT : KeyEvent.KEYCODE_DPAD_RIGHT);
        render();
    }

    String[] predictions() {
        return regularTyping() && spelling.isEmpty() ? typing.predictions() : new String[0];
    }

    void dismissPredictions() {
        typing.dismiss();
        render();
    }

    void pickPrediction(String word) {
        for (String item : predictions()) {
            if (item.equals(word)) {
                commitConversion(word);
                updateSpelling("");
                return;
            }
        }
    }

    boolean corrected(String word) { return typing.corrected(word); }
    void restoreCandidates() { render(); }
    boolean remembered(String word) { return regularTyping() && typing.learned(word); }

    void forget(String word) {
        if (!remembered(word)) return;
        typing.forget(word);
        updateSpelling(spelling);
        android.widget.Toast.makeText(this, "已移除个人记忆，内置词仍可使用", android.widget.Toast.LENGTH_SHORT).show();
    }

    private void commitConversion(String word) {
        InputConnection input = getCurrentInputConnection();
        if (input == null || !regularTyping()) return;
        int at = Math.min(selectionStart, selectionEnd);
        if (selectionStart != selectionEnd) typing.boundary();
        if (input.commitText(word, 1)) typing.committed(spelling, word, at);
        else typing.boundary();
    }

    private void append(String text) {
        if (stickers != null) {
            if (stickers.edit != null) stickers.type(text);
        } else if (draft != null) {
            int limit = edit == null ? ChatActivity.MAX_QUESTION : KeyboardEdit.LIMIT;
            if (draft.length() + text.length() > limit) {
                error = "最多输入 " + limit + " 字";
                return;
            }
            draft += text;
        } else {
            typing.boundary();
            InputConnection input = getCurrentInputConnection();
            if (input != null) input.commitText(text, 1);
        }
    }

    void pick(String word) {
        if (!active || spelling.isEmpty() || running != null || output != null) return;
        if (regularTyping() && !word.equals(spelling)) commitConversion(word);
        else append(word);
        updateSpelling("");
    }

    private void confirmWord() {
        if (!spelling.isEmpty()) pick(words.length > 0 ? words[0] : spelling);
    }

    void press(String key) {
        if (choosingPersona || tray != null) return;
        if (!active || voice != null || running != null || output != null || (web != null && !web.editing)) return;
        if (stickers != null && stickers.edit == null) return;
        if (stickers != null && "完成".equals(key)) {
            stickers.finishEdit(true);
            return;
        }
        error = null;
        if (key.equals("⌫")) {
            if (!spelling.isEmpty()) {
                updateSpelling(spelling.substring(0, spelling.length() - 1));
            } else if (stickers != null) {
                String value = stickers.edit;
                if (!value.isEmpty()) stickers.edit = value.substring(0, value.offsetByCodePoints(value.length(), -1));
                render();
            } else if (draft != null) {
                if (!draft.isEmpty()) draft = draft.substring(0, draft.offsetByCodePoints(draft.length(), -1));
                render();
            } else {
                typing.boundary();
                sendDownUpKeyEvents(KeyEvent.KEYCODE_DEL);
                render();
            }
            return;
        }
        if (key.equals(enter) || key.equals("生成") || key.equals("预览") || key.equals("搜索")) {
            if (draft != null) submitAi();
            else if (!spelling.isEmpty()) pick(spelling);
            else {
                typing.boundary();
                if (!sendDefaultEditorAction(true)) sendDownUpKeyEvents(KeyEvent.KEYCODE_ENTER);
                render();
            }
            return;
        }
        if (key.equals("空格")) {
            if (spelling.isEmpty()) append(" ");
            else confirmWord();
        } else if (key.equals("123") || key.equals("ABC") || key.equals("#+=")) {
            confirmWord();
            typing.boundary();
            shift = false;
            symbols = key.equals("ABC") ? 0 : key.equals("#+=") ? 2 : 1;
        } else if (key.equals("中") || key.equals("EN")) {
            confirmWord();
            typing.boundary();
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

    void beginVoice() { beginVoice(false); }

    VoiceInput beginVoice(boolean held) {
        EditorInfo editor = getCurrentInputEditorInfo();
        if (!active || !canAsk || stickers != null || voice != null || !VoiceInput.allowed(editor) || !isInputViewShown()
                || getCurrentInputConnection() == null || running != null || output != null || reviewingImages
                || !spelling.isEmpty() || (web != null && !web.editing) || ScreenCaptureService.capturing(this)) return null;
        error = null;
        typing.boundary();
        voice = new VoiceInput(this, editor, chinese, draft != null, web != null);
        voice.begin(held);
        return voice;
    }

    boolean acceptsVoice(VoiceInput session) {
        return voice == session && active && canAsk && isInputViewShown() && getCurrentInputConnection() != null
                && session.matches(getCurrentInputEditorInfo()) && running == null && output == null;
    }

    void voiceChanged(VoiceInput session) {
        if (voice == session && active) render();
    }

    void voiceLevel(float db) { if (panel != null) panel.voiceLevel(db); }
    void voicePreview(VoiceInput session, String words) {
        if (!acceptsVoice(session)) return;
        if (panel != null) panel.voicePreview(words);
        if (draft != null) return; // Never expose AI or web drafts to the external editor.
        InputConnection current = getCurrentInputConnection();
        if (voiceComposition == null) {
            voiceComposition = new VoiceComposition(current, selectionStart, selectionEnd);
        }
        if (!voiceComposition.preview(current, words)) cancelVoice();
    }

    void discardPreview(VoiceInput session) {
        if (voice != session || voiceComposition == null) return;
        VoiceComposition previous = voiceComposition;
        voiceComposition = null;
        previous.discard(getCurrentInputConnection());
    }

    void restoreVoiceEditor(VoiceInput session) {
        if (voice == session && session.inDialog && !active && session.matches(getCurrentInputEditorInfo())
                && getCurrentInputConnection() != null) showEditor();
    }

    void cancelVoice() {
        if (voice == null) return;
        discardPreview(voice);
        voice.close();
        voice = null;
        if (active) render();
        else clearSession();
    }

    void finishVoice(VoiceInput session, String words) {
        if (!acceptsVoice(session) || words.isEmpty()) return;
        VoiceComposition previous = voiceComposition;
        voiceComposition = null;
        session.close();
        voice = null;
        if (draft != null) append(words);
        else if (!(previous == null ? getCurrentInputConnection().commitText(words, 1)
                : previous.finish(getCurrentInputConnection(), words))) {
            android.widget.Toast.makeText(this, "当前输入框未接受听写文字", android.widget.Toast.LENGTH_SHORT).show();
        }
        render();
    }

    private boolean toolbarReady() {
        return active && draft == null && spelling.isEmpty() && output == null && stickers == null
                && web == null && voice == null && running == null && !choosingPersona
                && !ScreenCaptureService.capturing(this);
    }

    private void notice(String message) {
        android.widget.Toast.makeText(this, message, android.widget.Toast.LENGTH_SHORT).show();
    }

    List<KeyboardTool> tools() { return tools; }
    KeyboardEdit editing() { return edit; }

    boolean textSelected() {
        return selectionStart >= 0 && selectionEnd >= 0 && selectionStart != selectionEnd;
    }

    boolean toolAllowed(KeyboardTool tool) {
        EditorInfo info = getCurrentInputEditorInfo();
        return switch (tool) {
            case SWITCH, TERMINAL -> true;
            case ASSIST, WEB, ASK -> canAsk;
            case VOICE -> canAsk && VoiceInput.allowed(info);
            case PERSONA -> canChoosePersona();
            case CLIP, EMOJI, REPLY, POLISH, TRANSLATE -> canAsk && StickerTopics.allowed(info);
        };
    }

    void showTray(Tray next) {
        if (next != null && (!toolbarReady() || !canAsk)) return;
        tray = next;
        render();
    }

    void saveTools(List<KeyboardTool> order) {
        if (tray != Tray.ORDER || !toolbarReady()) return;
        SharedPreferences prefs = KeyboardTool.settings(this);
        KeyboardTool.save(prefs, order);
        tools = KeyboardTool.read(prefs);
        showTray(null);
    }

    void typingSettings() {
        if (toolbarReady()) launch(new Intent(this, TypingSettingsActivity.class));
    }

    void tool(KeyboardTool tool) {
        if (!toolbarReady() || tray == Tray.ORDER || !toolAllowed(tool)) return;
        tray = null;
        switch (tool) {
            case ASSIST, POLISH, TRANSLATE, REPLY -> beginAi(tool);
            case WEB -> beginWeb();
            case TERMINAL -> openTerminal();
            case ASK -> launch(new Intent(this, ChatActivity.class).addFlags(Intent.FLAG_ACTIVITY_REORDER_TO_FRONT));
            case PERSONA -> showPersonas();
            case SWITCH -> { render(); switchIme(); }
            case EMOJI -> openFaces(false);
            case CLIP -> showTray(Tray.CLIP);
            case VOICE -> { render(); beginVoice(); }
        }
    }

    void emoji(StickerSession session, String value) {
        if (!currentStickers(session) || session.tab != StickerSession.Tab.EMOJI || !isInputViewShown()) return;
        InputConnection input = getCurrentInputConnection();
        if (input == null) return;
        typing.boundary();
        if (input.commitText(value, 1) && !session.spelling.isEmpty()) closeStickers(session, true);
    }

    void clipboard(int action) {
        boolean selectionCopy = tray == null && toolbarReady() && textSelected() && action == android.R.id.copy;
        if ((!selectionCopy && tray != Tray.CLIP) || !toolAllowed(KeyboardTool.CLIP)) return;
        InputConnection editor = getCurrentInputConnection();
        typing.boundary();
        // Text stays in the host editor. Never poll the clipboard or store a paste history.
        if (editor == null || !editor.performContextMenuAction(action)) notice("当前输入框不支持此操作");
        showTray(null);
    }

    void editAction(KeyboardTool action) {
        if (edit == null || running != null || output != null) return;
        edit.action = action;
        error = null;
        render();
    }

    private void beginAi(KeyboardTool tool) {
        if (!active || !canAsk || stickers != null) return;
        typing.boundary();
        if (address) { beginWeb(); return; }
        if (!AiClient.isConfigured(this)) {
            launch(new Intent(this, AiSettingsActivity.class));
            return;
        }
        if (tool == KeyboardTool.POLISH || tool == KeyboardTool.TRANSLATE) {
            try {
                edit = KeyboardEdit.begin(tool, selectionStart, selectionEnd, getCurrentInputConnection());
            } catch (IllegalArgumentException unavailable) {
                notice(unavailable.getMessage());
                render();
                return;
            }
        }
        draft = edit != null ? edit.original : tool == KeyboardTool.REPLY ? "帮我回复：" : "";
        EditorInfo info = getCurrentInputEditorInfo();
        detectedScene = InputScene.detect(info);
        if (detectedScene.search()) {
            detectedScene = SearchIntent.site(SearchSite.currentHost(this, info), detectedScene);
        }
        manualScene = edit != null ? InputScene.GENERAL : tool == KeyboardTool.REPLY ? InputScene.CHAT : null;
        // A search page is full of unrelated history and trending terms. Never inherit chat attachments.
        attachScreen = edit == null && !scene().search()
                && getSharedPreferences("keyboard", MODE_PRIVATE).getBoolean("attachScreen", false);
        render();
    }

    InputScene scene() {
        if (manualScene == null) return detectedScene.forInstruction(draft);
        return manualScene == InputScene.BILI_SEARCH ? manualScene.forInstruction(draft) : manualScene;
    }

    boolean autoScene() { return manualScene == null; }

    InputScene sceneChoice() { return manualScene; }
    String searchTarget() { return SearchIntent.target(scene(), draft); }

    void chooseScene(InputScene choice) {
        if (!active || !canAsk || draft == null || web != null || voice != null || running != null
                || reviewingImages || output != null || ScreenCaptureService.capturing(this)) return;
        InputScene old = scene();
        manualScene = choice;
        if (old != scene()) {
            if (draft.equals(old.shortcut)) draft = "";
            if (scene().search()) attachScreen = false;
        }
        error = null;
        render();
    }

    void closeAi() {
        clearSession();
        render();
    }

    void editAi() {
        editAi("");
    }

    private void editAi(String extra) {
        if (web != null) {
            ui.removeCallbacks(expirePage);
            web = null;
        }
        output = null;
        selected = 0;
        error = null;
        reviewingImages = imagesFolded = false;
        if (images.empty()) destination = null;
        if (!extra.isEmpty()) append(extra);
        render();
    }

    void toggleScreen() {
        if (!images.empty()) return;
        attachScreen = !attachScreen;
        if (!attachScreen) ScreenCaptureService.stopSharing();
        if (!scene().search()) {
            getSharedPreferences("keyboard", MODE_PRIVATE).edit().putBoolean("attachScreen", attachScreen).apply();
        }
        editAi();
    }

    void replyFromScreen() {
        if (!active || !canAsk || !attachScreen || !"".equals(draft)) return;
        draft = scene().shortcut;
        render();
    }

    void chooseImage() {
        requestImage(true);
    }

    void addScreenshot() {
        requestImage(false);
    }

    void cancelScreenshot() {
        if (!pickingGallery && ScreenCaptureService.capturing(this)) {
            ScreenCaptureService.cancel(this);
            captureFinished(null, "已取消截图，未发送指令");
        }
    }

    void foldImages() {
        if (!canChangeImages() || !reviewingImages) return;
        imagesFolded = true;
        render();
    }

    void expandImages() {
        if (!canChangeImages() || !reviewingImages) return;
        imagesFolded = false;
        render();
    }

    void dictateImagePrompt() {
        if (!imagesFolded || !reviewingImages || !canChangeImages()) return;
        editAi();
        beginVoice();
    }

    private boolean canChangeImages() {
        return active && canAsk && draft != null && web == null && voice == null && running == null
                && output == null && !ScreenCaptureService.capturing(this);
    }

    void selectImage(int index) {
        if (!canChangeImages() || !reviewingImages || index == images.selected()) return;
        images.select(index);
        render();
    }

    void moveImage(int from, int to) {
        if (!canChangeImages() || !reviewingImages) return;
        images.move(from, to);
        render();
    }

    void removeImage() {
        if (!canChangeImages() || !reviewingImages) return;
        images.removeSelected();
        if (images.empty()) {
            if (ScreenCaptureService.sharing()) ScreenCaptureService.stopSharing();
            attachScreen = false;
            editAi();
        } else {
            error = null;
            render();
        }
    }

    private void requestImage(boolean pick) {
        if (!canChangeImages()) return;
        imagesFolded = false;
        if (images.size() >= KeyboardImages.MAX) {
            error = "最多添加 " + KeyboardImages.MAX + " 张，请先移除一张";
            render();
            return;
        }
        confirmWord();
        if (draft.trim().isEmpty()) draft = scene().search() ? "提炼所选图片中主体的搜索词" : scene().shortcut;
        if (images.empty()) destination = AiClient.current(this);
        if (destination == null) error = "请先设置 AI 服务";
        else if (getCurrentInputEditorInfo() == null || (!pick && ScreenFrame.above(panel) == null)) {
            error = "请在手机主屏的普通输入框内截图";
        } else {
            error = null;
            pickingGallery = pick;
            ScreenCaptureService.request(this, getCurrentInputEditorInfo(), pick, images.size(), images.usedPixels());
        }
        render();
    }

    void submitAi() {
        if (!active || !canAsk || draft == null || running != null || output != null
                || ScreenCaptureService.capturing(this) || reviewingImages) return;
        confirmWord();
        if (edit != null) {
            if (draft.trim().isEmpty() || draft.length() > KeyboardEdit.LIMIT) {
                error = "请输入 1 至 " + KeyboardEdit.LIMIT + " 字的原文";
                render();
            } else if (!edit.matches(selectionStart, selectionEnd, getCurrentInputConnection())) {
                error = "选区已改变，请取消后重新选择";
                render();
            } else {
                generate(null, null);
            }
            return;
        }
        // An edited image draft must return to confirmation, even when it sounds like a web command.
        if (!images.empty()) {
            if (draft.trim().isEmpty()) draft = scene().search() ? "提炼所选图片中主体的搜索词" : scene().shortcut;
            reviewingImages = true;
            error = null;
            render();
            return;
        }
        if (attachScreen && draft.trim().isEmpty() && !scene().search()) draft = scene().shortcut;
        if (draft.trim().isEmpty()) {
            error = scene().search() ? "请先说出或输入想找的内容" : "请先输入指令";
            render();
            return;
        }
        String command = draft.trim();
        if (web == null && OwnerMemory.isQuery(command)) {
            launch(new Intent(this, OwnerMemoryActivity.class));
            return;
        }
        if (web == null && scene().search() && !WebTools.noSearch(command)
                && !WebTools.wantsAddress(command) && !WebTools.mentionsPage(command)
                && command.matches("(?s).*(?:联网|上网|网上搜|网页搜索|搜索网页).*")) {
            searchCandidates();
            return;
        }
        if (WebTools.mentionsPage(command)) {
            showRecent(command);
            return;
        }
        if (web != null || (!scene().preferInApp(command) && (WebTools.wantsAddress(command)
                || WebTools.wantsSearch(command) || (!attachScreen && SiteBook.lookup(this, command) != null)))) {
            if (WebTools.needsCity(command)) {
                error = "请补充城市，例如「杭州今天天气怎么样」";
                render();
                return;
            }
            boolean explicit = web != null;
            attachScreen = false;
            web = new WebKeys();
            web.prepare(this, command, !explicit && !WebTools.wantsAddress(command));
            if (explicit && web.confirmSearch) findPages(false);
            else render();
            return;
        }
        if (attachScreen) {
            requestImage(false);
            return;
        }
        generate(null, null);
    }

    void searchCandidates() {
        if (!active || !canAsk || web != null || draft == null || running != null || output != null
                || !images.empty() || !scene().search() || ScreenCaptureService.capturing(this)) return;
        confirmWord();
        WebKeys request = new WebKeys();
        try {
            request.prepareCandidates(this, scene(), draft);
            web = request;
            attachScreen = false;
            error = null;
        } catch (IOException invalid) {
            error = invalid.getMessage();
        }
        render();
    }

    void beginWeb() {
        if (!active || !canAsk || running != null) return;
        boolean recent = !address && web == null && !WebMemory.recent(this).isEmpty();
        String question = web == null || web.recent ? "" : web.query;
        clearSession();
        attachScreen = false;
        draft = question;
        if (recent) { showRecent(""); return; }
        web = new WebKeys();
        web.editing = true;
        render();
    }

    void recentPages() {
        if (!active || !canAsk || running != null) return;
        showRecent("");
    }

    void savedSites() {
        if (!active || !canAsk || running != null) return;
        if (!RecentSites.enabled(this)) {
            launch(new Intent(this, RecentSitesActivity.class));
            return;
        }
        ui.removeCallbacks(expirePage);
        draft = "";
        attachScreen = false;
        web = new WebKeys();
        web.saved(this);
        render();
    }

    private void showRecent(String question) {
        attachScreen = false;
        draft = question;
        web = new WebKeys();
        web.recent(this, question);
        ui.removeCallbacks(expirePage);
        ui.postDelayed(expirePage, 1000);
        render();
    }

    private final Runnable expirePage = new Runnable() {
        @Override public void run() {
            if (web == null || !web.recent || web.pages.isEmpty()) return;
            if (web.valid(KeyboardService.this)) ui.postDelayed(this, 1000);
            else closeAi();
        }
    };

    private boolean webReady() {
        if (!active || !canAsk || web == null || running != null) return false;
        if (web.valid(this)) return true;
        closeAi();
        return false;
    }

    void selectPage(int index) {
        if (!webReady() || index < 0 || index >= web.pages.size()) return;
        web.selected = index;
    }

    void openWebCentre() {
        if (!webReady()) return;
        String query = web.recent ? "" : web.editing ? draft : web.query;
        launch(WebActivity.fromKeyboard(this, query.contains("://") ? "" : query, web));
    }

    void cancelWeb() {
        if (web != null && web.searchScene != null && running == null) { editAi(); return; }
        if (web == null || running == null || web.pages.isEmpty()) { closeAi(); return; }
        generation++;
        running.cancel(true);
        running = null;
        web.status = "已停止等待，原有来源已保留。";
        render();
    }

    void openMemory() {
        if (webReady()) launch(new Intent(this, web.savedLinks ? RecentSitesActivity.class : WebMemoryActivity.class));
    }

    void insertPage() {
        if (!webReady() || web.choice() == null) return;
        InputConnection input = getCurrentInputConnection();
        WebPage chosen = web.choice();
        boolean learn = !web.recent;
        if (input != null && input.commitText(chosen.url, 1)) {
            if (learn) {
                SiteBook.confirm(this, chosen);
                WebMemory.remember(this, chosen);
            }
            closeAi();
        }
    }

    void copyPage() {
        if (webReady() && web.choice() != null) ChatActivity.copyReply(this, web.choice().url);
    }

    void findPages(boolean answer) {
        if (!webReady() || web.recent) return;
        WebKeys current = web;
        String query = current.query;
        int batch = current.batch + 1;
        if (WebSearch.browser(this)) {
            try {
                launch(WebActivity.browserSearch(this, WebSearch.validate(query)));
            } catch (IOException invalid) {
                current.status = invalid.getMessage();
                current.confirmSearch = false;
                render();
            }
            return;
        }
        if (answer && !AiClient.isConfigured(this)) {
            launch(new Intent(this, AiSettingsActivity.class));
            return;
        }
        current.confirmSearch = false;
        current.status = "正在搜索 · " + WebSearch.provider(this);
        final long ticket = ++generation;
        running = worker.submit(() -> {
            try {
                List<WebPage> pages = WebSearch.find(getApplicationContext(), query, batch);
                if (pages.isEmpty()) throw new IOException("未找到可核对的公开网页，请换个说法");
                ui.post(() -> {
                    if (!validTicket(ticket, current)) return;
                    running = null;
                    current.changeBatch(pages, batch);
                    current.status = "已联网 · " + pages.size() + " 个来源";
                    if (answer) writeWebAnswer(true);
                    else render();
                });
            } catch (IOException | RuntimeException e) {
                webFailure(ticket, current, e);
            }
        });
        render();
    }

    private boolean validTicket(long ticket, WebKeys current) {
        return generation == ticket && active && canAsk && web == current;
    }

    private void webFailure(long ticket, WebKeys current, Exception failure) {
        ui.post(() -> {
            if (!validTicket(ticket, current)) return;
            running = null;
            current.status = failure instanceof IOException && failure.getMessage() != null ? failure.getMessage() : "网页处理失败，请重试";
            current.confirmWriting = false;
            render();
        });
    }

    void writeWebAnswer(boolean confirmed) {
        if (!webReady() || web.choice() == null) return;
        WebKeys current = web;
        AiProfile model = AiClient.current(this);
        if (model == null) { launch(new Intent(this, AiSettingsActivity.class)); return; }
        if (!confirmed) {
            current.confirmWriting = true;
            render();
            return;
        }
        boolean useRecent = current.recent;
        String instruction = current.searchScene == null ? current.instruction() : draft.trim();
        List<WebPage> sources = current.sources();
        boolean explicitlySelected = !current.checked.isEmpty();
        current.confirmWriting = false;
        current.status = current.searchScene == null ? "正在结合网页生成…" : "正在从来源中提取候选…";
        final long ticket = ++generation;
        running = worker.submit(() -> {
            try {
                List<WebPage> used = useRecent ? sources : current.searchScene != null
                        ? WebKeys.candidateSources(sources) : WebTools.evidence(sources, explicitlySelected);
                KeyboardReply answer;
                if (current.searchScene != null) {
                    String text = AiClient.askKeyboard(getApplicationContext(), WebKeys.candidatePrompt(instruction, used),
                            model, null, current.searchScene);
                    answer = KeyboardReply.forEditor(current.searchScene, instruction, text, used);
                } else {
                    answer = KeyboardReply.single(WebTools.answer(getApplicationContext(), model, instruction, used, useRecent, false));
                }
                ui.post(() -> {
                    if (!validTicket(ticket, current)) return;
                    if (!current.valid(this)) { closeAi(); return; }
                    current.citations.clear();
                    if (!useRecent) for (WebPage page : used) current.citations.add(page.url);
                    complete(ticket, answer, null);
                });
            } catch (IOException | RuntimeException e) {
                webFailure(ticket, current, e);
            }
        });
        render();
    }

    void backToPages() {
        if (!webReady()) return;
        output = null;
        web.confirmWriting = false;
        web.status = web.savedLinks ? "最近网站 · 本机记录" : web.recent ? "短期记忆 · 最多两页" : "网页来源";
        render();
    }

    private boolean originalEditor() {
        return canAsk && draft != null && getCurrentInputStarted() && getCurrentInputConnection() != null
                && ScreenCaptureService.matches(this, getCurrentInputEditorInfo());
    }

    boolean editorReady() {
        return active && isInputViewShown() && originalEditor();
    }

    void restoreAfterConsent() {
        if (!originalEditor() || (active && isInputViewShown())) return;
        showEditor();
    }

    private void showEditor() {
        if (android.os.Build.VERSION.SDK_INT >= 28) requestShowSelf(0);
        else getSystemService(InputMethodManager.class).showSoftInputFromInputMethod(
                getWindow().getWindow().getAttributes().token, 0);
    }

    ScreenFrame captureArea() {
        if (!active || !canAsk || draft == null || !isInputViewShown() || getCurrentInputConnection() == null
                || !ScreenCaptureService.matches(this, getCurrentInputEditorInfo())
                || panel == null || !panel.captureStripReady()) return null;
        return ScreenFrame.above(panel);
    }

    void captureFinished(List<Bitmap> batch, String problem) {
        if (!active || !canAsk || draft == null || getCurrentInputConnection() == null) {
            KeyboardImages.discardUnpublished(batch);
            clearSession();
            return;
        }
        if (batch != null) {
            try {
                images.append(batch, pickingGallery);
            } catch (IllegalArgumentException | OutOfMemoryError failed) {
                KeyboardImages.discardUnpublished(batch);
                problem = "添加失败，请减少图片数量后重试";
            }
        }
        reviewingImages = !images.empty();
        error = problem;
        render();
    }

    void sendWithScreen() {
        if (!canChangeImages() || !reviewingImages || imagesFolded || images.empty() || destination == null) return;
        generate(images.snapshot(), destination);
    }

    private void generate(List<Bitmap> attachments, AiProfile expected) {
        final String instruction = edit == null ? draft : edit.prompt(draft);
        final InputScene destinationScene = scene();
        PersonaBook.Role role = writingRole(instruction);
        OwnerMemory.Turn preference = edit == null && attachments == null && !destinationScene.search()
                ? OwnerMemory.store(this).begin(instruction, role != null) : null;
        final long ticket = ++generation;
        error = null;
        running = worker.submit(() -> {
            try {
                String text = AiClient.writeKeyboard(getApplicationContext(), instruction, expected,
                        attachments, destinationScene, preference, role);
                KeyboardReply reply = KeyboardReply.forEditor(destinationScene, instruction, text);
                ui.post(() -> {
                    if (ticket == generation && active && canAsk && preference != null && !reply.asks()) preference.complete();
                    complete(ticket, reply, null);
                });
            } catch (IOException failed) {
                ui.post(() -> complete(ticket, null, failed.getMessage()));
            } catch (OutOfMemoryError failed) {
                ui.post(() -> complete(ticket, null, "可用内存不足，请稍后重试"));
            } catch (Exception failed) {
                ui.post(() -> complete(ticket, null, "生成失败，请重试"));
            }
        });
        render();
    }

    private void complete(long ticket, KeyboardReply reply, String failure) {
        // Requests can finish after cancellation, a focus change or an editor restart.
        if (ticket != generation || !active || !canAsk) return;
        running = null;
        output = reply;
        selected = 0;
        if (reply != null) {
            reviewingImages = false;
            if (!reply.asks()) {
                images.clear();
                destination = null;
            }
        }
        error = failure;
        render();
    }

    void chooseReply(KeyboardReply reply, int index) {
        if (!active || !canAsk || reply != output) return;
        if (reply.asks()) {
            editAi("，" + reply.options.get(index).text);
        } else {
            selected = index;
        }
    }

    void copyAi() {
        if (active && canAsk && output != null && !output.asks()) {
            ChatActivity.copyReply(this, output.body(selected));
        }
    }

    void insertAi() {
        if (!active || !canAsk || output == null || output.asks()) return;
        InputConnection input = getCurrentInputConnection();
        if (edit != null && !edit.matches(selectionStart, selectionEnd, input)) {
            notice("选区已改变，未替换原文。可以复制结果");
            return;
        }
        if (input != null && input.commitText(output.body(selected), 1)) closeAi();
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
