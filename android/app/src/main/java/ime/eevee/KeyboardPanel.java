package ime.eevee;

import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.StateListDrawable;
import android.view.Gravity;
import android.view.HapticFeedbackConstants;
import android.view.MotionEvent;
import android.view.View;
import android.widget.HorizontalScrollView;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

/** Only draws the keyboard. All edits go through the current service session. */
@android.annotation.SuppressLint("ViewConstructor") // Created only by the live IME, never XML.
final class KeyboardPanel extends LinearLayout {
    private Skin skin;
    private final KeyboardService ime;
    private final LinearLayout ai, toolbar, keys;
    private final int keyHeight, toolHeight;
    private String lastLayout;
    private TextView deleting;
    private final Runnable repeatDelete = new Runnable() {
        @Override public void run() {
            if (deleting == null || !deleting.isPressed() || !deleting.isShown()) return;
            ime.press("⌫");
            postDelayed(this, 65);
        }
    };

    KeyboardPanel(KeyboardService service) {
        super(service);
        ime = service;
        boolean compact = getResources().getConfiguration().screenHeightDp < 500;
        keyHeight = dp(compact ? 40 : 52);
        toolHeight = dp(compact ? 34 : 42);
        setOrientation(VERTICAL);
        setLayoutDirection(LAYOUT_DIRECTION_LTR);
        setPadding(dp(4), dp(3), dp(4), dp(4));
        refreshSkin();
        ai = section(VERTICAL);
        toolbar = section(HORIZONTAL);
        keys = section(VERTICAL);
    }

    void refreshSkin() {
        Skin current = Skin.current(ime);
        if (skin == current) return;
        skin = current;
        setBackgroundColor(skin.wash);
        lastLayout = null;
    }

    private int dp(int n) {
        return Math.round(n * getResources().getDisplayMetrics().density);
    }

    private LinearLayout section(int orientation) {
        LinearLayout section = new LinearLayout(ime);
        section.setOrientation(orientation);
        addView(section, LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT);
        return section;
    }

    private LinearLayout row(LinearLayout parent, int height) {
        LinearLayout row = new LinearLayout(ime);
        row.setGravity(Gravity.CENTER_VERTICAL);
        parent.addView(row, LayoutParams.MATCH_PARENT, height);
        return row;
    }

    private GradientDrawable shape(int color) {
        GradientDrawable shape = new GradientDrawable();
        shape.setColor(color);
        shape.setCornerRadius(dp(8));
        return shape;
    }

    private TextView label(String text, int sp, int ink) {
        TextView label = new TextView(ime);
        label.setText(text);
        label.setTextSize(sp);
        label.setTextColor(ink);
        label.setGravity(Gravity.CENTER);
        label.setSingleLine(true);
        return label;
    }

    private TextView button(LinearLayout row, String text, float weight, int size,
                            int bg, int ink, Runnable action) {
        TextView key = label(text, size, ink);
        StateListDrawable states = new StateListDrawable();
        states.addState(new int[]{android.R.attr.state_pressed},
                shape(bg == skin.accent ? skin.ink : skin.highlight));
        states.addState(new int[]{}, shape(bg));
        key.setBackground(states);
        key.setFocusable(true);
        key.setOnClickListener(v -> {
            v.performHapticFeedback(HapticFeedbackConstants.KEYBOARD_TAP);
            action.run();
        });
        LayoutParams box = new LayoutParams(weight > 0 ? 0 : LayoutParams.WRAP_CONTENT,
                LayoutParams.MATCH_PARENT, weight);
        box.setMargins(dp(2), dp(3), dp(2), dp(3));
        if (weight == 0) key.setPadding(dp(10), 0, dp(10), 0);
        row.addView(key, box);
        return key;
    }

    private void pad(LinearLayout row, float weight) {
        row.addView(new View(ime), new LayoutParams(0, 1, weight));
    }

    private void key(LinearLayout row, String key, float weight, int bg, int ink, int size) {
        TextView view = button(row, key, weight, size, bg, ink, () -> ime.press(key));
        if (key.equals("⌫")) {
            view.setContentDescription("退格");
            view.setOnLongClickListener(v -> {
                if (!v.isPressed()) return false;
                stopRepeat();
                deleting = view;
                post(repeatDelete);
                return true;
            });
        }
    }

    @Override public boolean dispatchTouchEvent(MotionEvent event) {
        int action = event.getActionMasked();
        if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_CANCEL
                || action == MotionEvent.ACTION_POINTER_UP) stopRepeat();
        return super.dispatchTouchEvent(event);
    }

    void stopRepeat() {
        deleting = null;
        removeCallbacks(repeatDelete);
    }

    @Override protected void onDetachedFromWindow() {
        stopRepeat();
        super.onDetachedFromWindow();
    }

    private void letters(LinearLayout row, String text) {
        for (int i = 0; i < text.length(); i++) {
            key(row, text.substring(i, i + 1), 1, Color.WHITE, skin.ink, 20);
        }
    }

    void layoutKeys(boolean chinese, boolean shift, int symbols, boolean numbersOnly,
                    boolean password, String enter) {
        String id = chinese + "/" + shift + "/" + symbols + "/" + numbersOnly + "/" + password + "/" + enter;
        if (id.equals(lastLayout)) return;
        lastLayout = id;
        stopRepeat();
        keys.removeAllViews();
        if (numbersOnly) {
            String[] rows = {"123+", "456-", "789*", "#0.,"};
            for (String text : rows) {
                LinearLayout row = row(keys, keyHeight);
                letters(row, text);
                if (text.startsWith("#")) key(row, enter, 1, skin.accent, Color.WHITE, 15);
                else if (text.startsWith("1")) key(row, "⌫", 1, skin.soft, skin.ink, 20);
                else key(row, text.startsWith("4") ? "/" : ":", 1, skin.soft, skin.ink, 18);
            }
            return;
        }
        LinearLayout top = row(keys, keyHeight);
        LinearLayout mid = row(keys, keyHeight);
        LinearLayout low = row(keys, keyHeight);
        if (symbols == 1) {
            letters(top, "1234567890");
            letters(mid, "@#$%&-+()/");
            key(low, "#+=", 1.5f, skin.soft, skin.ink, 14);
            letters(low, "!?;:'\"_=");
        } else if (symbols == 2) {
            letters(top, "[]{}<>^*~|");
            letters(mid, "\u0060\\…—「」《》￥、");
            key(low, "123", 1.5f, skin.soft, skin.ink, 14);
            letters(low, "？！：；“”（）");
        } else {
            letters(top, shift ? "QWERTYUIOP" : "qwertyuiop");
            pad(mid, 0.5f);
            letters(mid, shift ? "ASDFGHJKL" : "asdfghjkl");
            pad(mid, 0.5f);
            key(low, chinese ? "'" : "⇧", 1.5f, shift ? skin.selected : skin.soft, skin.ink, 22);
            letters(low, shift ? "ZXCVBNM" : "zxcvbnm");
        }
        key(low, "⌫", 1.5f, skin.soft, skin.ink, 20);
        LinearLayout bottom = row(keys, keyHeight);
        key(bottom, symbols != 0 ? "ABC" : "123", 1.45f, skin.soft, skin.ink, 15);
        if (!password) key(bottom, chinese ? "中" : "EN", 1.3f, skin.selected, skin.accent, 15);
        key(bottom, chinese && symbols == 0 ? "，" : ",", 1, Color.WHITE, skin.ink, 19);
        key(bottom, "空格", 3.5f, Color.WHITE, skin.muted, 14);
        key(bottom, chinese && symbols == 0 ? "。" : ".", 1, Color.WHITE, skin.ink, 19);
        key(bottom, enter, 1.85f, skin.accent, Color.WHITE, 15);
    }

    void showToolbar(String spelling, String[] words, String status, boolean canAsk, boolean drafting) {
        toolbar.removeAllViews();
        LinearLayout line = row(toolbar, toolHeight);
        if (spelling.isEmpty()) {
            ImageView buddy = new ImageView(ime);
            buddy.setImageResource(skin.image);
            buddy.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
            int side = toolHeight - dp(6);
            line.addView(buddy, side, side);
            TextView title = label(status, 13, skin.ink);
            title.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
            title.setPadding(dp(4), 0, 0, 0);
            title.setTypeface(Typeface.DEFAULT_BOLD);
            line.addView(title, new LayoutParams(0, LayoutParams.MATCH_PARENT, 1));
            if (drafting) return;
            if (canAsk) button(line, "AI 指令", 0, 14, skin.selected, skin.accent, ime::beginAi);
            button(line, "终端", 0, 14, skin.soft, skin.ink, ime::openTerminal);
            button(line, "切换", 0, 14, skin.soft, skin.ink, ime::switchIme);
            return;
        }
        HorizontalScrollView strip = new HorizontalScrollView(ime);
        strip.setHorizontalScrollBarEnabled(false);
        LinearLayout choices = new LinearLayout(ime);
        strip.addView(choices, LayoutParams.WRAP_CONTENT, LayoutParams.MATCH_PARENT);
        line.addView(strip, LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT);
        button(choices, spelling, 0, 15, skin.soft, skin.muted, () -> ime.pick(spelling));
        for (int i = 0; i < words.length; i++) {
            String word = words[i];
            button(choices, word, 0, 18, i == 0 ? skin.selected : Color.TRANSPARENT,
                    i == 0 ? skin.ink : skin.accent, () -> ime.pick(word));
        }
        if (words.length == 0) choices.addView(label(status, 13, skin.muted));
    }

    void showAi(String draft, String output, String error, boolean busy) {
        ai.removeAllViews();
        boolean preview = output != null;
        ai.setVisibility(draft == null ? GONE : VISIBLE);
        keys.setVisibility(preview || busy ? GONE : VISIBLE);
        toolbar.setVisibility(preview || busy ? GONE : VISIBLE);
        if (preview || busy) stopRepeat();
        if (draft == null) return;

        LinearLayout line = row(ai, toolHeight);
        button(line, "取消", 0, 14, skin.soft, skin.ink, ime::closeAi);
        if (preview) {
            button(line, "编辑", 0, 14, skin.soft, skin.ink, ime::editAi);
            button(line, "复制", 0, 14, skin.soft, skin.ink,
                    () -> ChatActivity.copyReply(ime, output));
            pad(line, 1);
            button(line, "插入结果", 0, 14, skin.accent, Color.WHITE, ime::insertAi);
        } else if (busy) {
            line.addView(label("正在生成…", 15, skin.accent), new LayoutParams(0, LayoutParams.MATCH_PARENT, 1));
        } else {
            HorizontalScrollView scroll = new HorizontalScrollView(ime);
            scroll.setHorizontalScrollBarEnabled(false);
            scroll.addView(label(draft.isEmpty() ? "输入 AI 指令" : draft, 15,
                    draft.isEmpty() ? skin.muted : skin.ink));
            line.addView(scroll, new LayoutParams(0, LayoutParams.MATCH_PARENT, 1));
            scroll.post(() -> scroll.fullScroll(FOCUS_RIGHT));
            button(line, "生成", 0, 14, skin.accent, Color.WHITE, ime::submitAi);
        }
        if (preview || busy || error != null) {
            TextView text = label(preview ? output : busy ? draft : error, preview ? 16 : 14,
                    error == null ? skin.ink : skin.accent);
            text.setSingleLine(false);
            text.setGravity(Gravity.START);
            text.setPadding(dp(10), dp(6), dp(10), dp(6));
            ScrollView scroll = new ScrollView(ime);
            scroll.addView(text);
            ai.addView(scroll, LayoutParams.MATCH_PARENT, preview || busy ? keyHeight * 4 : toolHeight);
        }
    }
}
