package ime.eevee;

import android.content.Context;
import android.content.Intent;
import android.speech.RecognizerIntent;
import android.graphics.Insets;
import android.os.Build;
import android.text.InputType;
import android.text.Editable;
import android.text.Selection;
import android.view.View;
import android.view.WindowInsets;
import android.view.inputmethod.BaseInputConnection;
import android.view.inputmethod.EditorInfo;

import java.util.Arrays;
import java.util.HashSet;

/** Exercise the packaged asset and JNI bridge in the target application. */
public final class KeyboardChecks {
    static void checkInsets(Context context) {
        checkComposition(context);
        checkFoldedEditor();
        View panel = new View(context);
        int edge = Math.round(4 * context.getResources().getDisplayMetrics().density);
        KeyboardPanel.applyKeyboardPadding(panel, null);
        padding(panel, edge, edge, edge);
        if (Build.VERSION.SDK_INT < 30) return;
        int nav = WindowInsets.Type.navigationBars();
        WindowInsets buttons = new WindowInsets.Builder()
                .setInsets(nav, Insets.of(0, 0, 0, 144))
                .setInsets(WindowInsets.Type.ime(), Insets.of(0, 0, 0, 771)).build();
        KeyboardPanel.applyKeyboardPadding(panel, buttons);
        KeyboardPanel.applyKeyboardPadding(panel, buttons);
        padding(panel, edge, edge, edge + 144);
        KeyboardPanel.applyKeyboardPadding(panel, new WindowInsets.Builder()
                .setInsets(nav, Insets.of(0, 0, 0, 54)).build());
        padding(panel, edge, edge, edge + 54);
        KeyboardPanel.applyKeyboardPadding(panel, new WindowInsets.Builder()
                .setInsets(nav, Insets.of(0, 0, 90, 0))
                .setInsets(WindowInsets.Type.displayCutout(), Insets.of(60, 0, 0, 0)).build());
        padding(panel, edge + 60, edge + 90, edge);
        KeyboardPanel.applyKeyboardPadding(panel, WindowInsets.CONSUMED);
        padding(panel, edge, edge, edge);
    }

    private static void checkFoldedEditor() {
        EditorInfo editor = new EditorInfo();
        editor.packageName = "ime.eevee.test";
        editor.fieldId = 123;
        editor.inputType = InputType.TYPE_CLASS_TEXT;
        EditorInfo list = new EditorInfo();
        list.packageName = editor.packageName;
        KeyboardService.FoldedEditor held = new KeyboardService.FoldedEditor(editor);
        if (held.acceptStart(editor) || !held.acceptStart(list) || !held.acceptStart(editor)
                || held.acceptStart(editor)) throw new AssertionError("Only resume once after a non-editable list");
        held.acceptStart(list);
        editor.imeOptions = EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING;
        if (held.acceptStart(editor)) throw new AssertionError("Private field inherited a folded screenshot");
        editor.imeOptions = 0;
        editor.inputType |= InputType.TYPE_TEXT_VARIATION_PASSWORD;
        if (held.acceptStart(editor)) throw new AssertionError("Password field inherited a folded screenshot");
        editor.inputType = InputType.TYPE_CLASS_TEXT;
        editor.fieldId++;
        if (held.acceptStart(editor)) throw new AssertionError("Folded screenshot crossed fields");
        editor.fieldId--;
        editor.packageName = "ime.eevee.other";
        if (held.acceptStart(editor)) throw new AssertionError("Folded screenshot crossed apps");
        editor.fieldId = 0;
        list.packageName = editor.packageName;
        if (new KeyboardService.FoldedEditor(editor).acceptStart(list)) {
            throw new AssertionError("An anonymous field cannot be recovered after a focus change");
        }
    }

    private static void checkComposition(Context context) {
        BaseInputConnection input = new BaseInputConnection(new View(context), true);
        Editable text = input.getEditable();
        text.append("前后");
        Selection.setSelection(text, 1);
        VoiceComposition sentence = new VoiceComposition(input, 1, 1);
        if (!sentence.preview(input, "试") || !text.toString().equals("前试后")
                || !sentence.selectionChanged(2, 2, 1, 2)
                || !sentence.preview(input, "试试") || !text.toString().equals("前试试后")
                || !sentence.finish(input, "实时") || !text.toString().equals("前实时后")
                || BaseInputConnection.getComposingSpanStart(text) != -1) {
            throw new AssertionError("Speech revisions must replace the current composition");
        }
        VoiceComposition dropped = new VoiceComposition(input, 3, 3);
        dropped.preview(input, "撤回");
        dropped.discard(input);
        if (!text.toString().equals("前实时后")) throw new AssertionError("Dictation cancel changed other text");
        Selection.setSelection(text, 1, 3);
        VoiceComposition selected = new VoiceComposition(input, 1, 3);
        selected.preview(input, "不应覆盖选区");
        selected.discard(input);
        if (!text.toString().equals("前实时后")) throw new AssertionError("Voice preview overwrote selection");
        BaseInputConnection other = new BaseInputConnection(new View(context), true);
        if (selected.preview(other, "新输入框") || selected.finish(other, "新输入框")
                || other.getEditable().length() != 0) throw new AssertionError("Cross-editor dictation");
        Selection.setSelection(text, 3);
        VoiceComposition interrupted = new VoiceComposition(input, 3, 3);
        interrupted.preview(input, "临时");
        input.finishComposingText();
        if (interrupted.selectionChanged(5, 5, -1, -1)) throw new AssertionError("Lost composition not detected");
    }

    private static void padding(View view, int left, int right, int bottom) {
        if (view.getPaddingLeft() != left || view.getPaddingRight() != right
                || view.getPaddingBottom() != bottom) {
            throw new AssertionError("Keyboard overlaps a system bar or reserves it twice");
        }
    }

    public static void run(Context context) {
        checkVoice();
        if (!Pinyin.prepare(context)) throw new AssertionError("Cannot open the packaged dictionary");
        for (String[] sample : new String[][] {
                {"nihaosj", "你好世界"}, {"woxiangquly", "我想去旅游"},
                {"zhguo", "中国"}, {"zhongwenshurufa", "中文输入法"},
                {"xi'an", "西安"}, {"nhao", "你好"}, {"nh", "你好"}
        }) {
            String[] words = Pinyin.candidates(sample[0]);
            if (words.length == 0 || !sample[1].equals(words[0])
                    || new HashSet<>(Arrays.asList(words)).size() != words.length) {
                throw new AssertionError("Unexpected candidates for " + sample[0]);
            }
        }
        if (Pinyin.candidates("w''o").length != 0 || Pinyin.candidates("").length != 0) {
            throw new AssertionError("Invalid spelling accepted");
        }
        for (int variation : new int[] {
                InputType.TYPE_TEXT_VARIATION_PASSWORD, InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD,
                InputType.TYPE_TEXT_VARIATION_WEB_PASSWORD
        }) {
            if (!KeyboardService.isPassword(InputType.TYPE_CLASS_TEXT | variation)) {
                throw new AssertionError("Unrecognized password variation " + variation);
            }
        }
        if (!KeyboardService.isPassword(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_VARIATION_PASSWORD)
                || KeyboardService.isPassword(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI)
                || KeyboardService.isPassword(InputType.TYPE_CLASS_TEXT)) {
            throw new AssertionError("Incorrect editor classification");
        }
    }

    private static void checkInAppAssistance() {
        EditorInfo editor = new EditorInfo();
        editor.packageName = "ime.eevee";
        editor.inputType = InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS;
        for (int id : new int[]{R.id.keyboard_trial, R.id.terminal_request}) {
            editor.fieldId = id;
            checkAssistance(editor, true);
        }
        editor.imeOptions = EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING;
        editor.fieldId = View.NO_ID;
        checkAssistance(editor, false);
        for (int id : new int[]{R.id.chat_composer, R.id.web_search, R.id.launcher_search}) {
            editor.fieldId = id;
            checkAssistance(editor, true);
            if (SearchSite.eligible(editor)) throw new AssertionError("In-app search must not read browser state");
            editor.packageName = "other.app";
            checkAssistance(editor, false);
            editor.packageName = "ime.eevee";
            editor.imeOptions |= EditorInfo.IME_FLAG_FORCE_ASCII;
            checkAssistance(editor, false);
            editor.imeOptions &= ~EditorInfo.IME_FLAG_FORCE_ASCII;
            editor.inputType |= InputType.TYPE_TEXT_VARIATION_PASSWORD;
            checkAssistance(editor, false);
            editor.inputType &= ~InputType.TYPE_MASK_VARIATION;
        }
        editor.fieldId = R.id.web_search;
        editor.hintText = "搜索主题，或粘贴公开 HTTPS 网址";
        if (!InputScene.detect(editor).search()) throw new AssertionError("Missing web search context");
    }

    private static void checkAssistance(EditorInfo editor, boolean expected) {
        if (KeyboardService.allowsAssistance(editor) != expected || VoiceInput.allowed(editor) != expected) {
            throw new AssertionError("AI or voice eligibility for " + editor.packageName + "/" + editor.fieldId);
        }
    }

    private static void checkVoice() {
        checkInAppAssistance();
        if (!VoiceInput.partialText("早上9点，下午。").equals("早上9点，下午")
                || !VoiceInput.partialText("1.5.").equals("1.5")) {
            throw new AssertionError("Interim punctuation must preserve sentence interiors");
        }
        EditorInfo editor = new EditorInfo();
        editor.inputType = InputType.TYPE_CLASS_TEXT;
        if (!VoiceInput.allowed(editor)) throw new AssertionError("Dictation in ordinary text fields");
        for (int flags : new int[]{EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING, EditorInfo.IME_FLAG_FORCE_ASCII}) {
            editor.imeOptions = flags;
            if (VoiceInput.allowed(editor)) throw new AssertionError("Private or restricted editor");
        }
        editor.imeOptions = 0;
        for (int type : new int[]{InputType.TYPE_NULL, InputType.TYPE_CLASS_NUMBER, InputType.TYPE_CLASS_PHONE,
                InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD,
                InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_WEB_PASSWORD,
                InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD}) {
            editor.inputType = type;
            if (VoiceInput.allowed(editor)) throw new AssertionError("Ineligible field for voice input");
        }
        if (VoiceInput.choose(true, true, true) != VoiceInput.Route.DEVICE
                || VoiceInput.choose(false, true, true) != VoiceInput.Route.SYSTEM
                || VoiceInput.choose(false, false, true) != VoiceInput.Route.DIALOG
                || VoiceInput.choose(false, false, false) != VoiceInput.Route.NONE) {
            throw new AssertionError("Prefer built-in recognition");
        }
        Intent request = VoiceInput.request(true, true);
        if (!"zh-CN".equals(request.getStringExtra(RecognizerIntent.EXTRA_LANGUAGE))
                || !request.getBooleanExtra(RecognizerIntent.EXTRA_PREFER_OFFLINE, false)
                || !request.getBooleanExtra(RecognizerIntent.EXTRA_PARTIAL_RESULTS, false)
                || !"en-US".equals(VoiceInput.request(false, true).getStringExtra(RecognizerIntent.EXTRA_LANGUAGE))) {
            throw new AssertionError("Keyboard speech request");
        }
        if (!"你好".equals(VoiceInput.first(Arrays.asList(null, " ", " 你好 ", "拟好")))
                || !VoiceInput.first(null).isEmpty() || !VoiceInput.first(Arrays.asList(" ", null)).isEmpty()) {
            throw new AssertionError("One nonempty result only");
        }
    }
}
