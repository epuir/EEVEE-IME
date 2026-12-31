package ime.eevee;

import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.text.TextUtils;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.StateListDrawable;
import android.os.Build;
import android.view.Gravity;
import android.view.HapticFeedbackConstants;
import android.view.MotionEvent;
import android.view.View;
import android.view.WindowInsets;
import android.widget.HorizontalScrollView;
import android.widget.CheckBox;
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
    private final int keyHeight, toolHeight, aiBodyHeight;
    private String lastLayout;
    private final KeyFeedback feedback;
    private final KeyGestures gestures;
    private TextView voiceText;
    private TextView space, voiceTitle, countdown;
    private int secondsLeft;
    private VoiceInput heldVoice;
    private int touchId = -1;
    private float touchY;
    private boolean slideCancel;
    private LevelMeter meter;

    KeyboardPanel(KeyboardService service) {
        super(service);
        ime = service;
        boolean compact = getResources().getConfiguration().screenHeightDp < 500;
        keyHeight = dp(compact ? 40 : 52);
        toolHeight = dp(compact ? 34 : 42);
        // Keep the editor in place for results. Screen capture temporarily releases this space.
        aiBodyHeight = keyHeight * 4 + toolHeight;
        setOrientation(VERTICAL);
        setLayoutDirection(LAYOUT_DIRECTION_LTR);
        if (Build.VERSION.SDK_INT >= 29) setForceDarkAllowed(false);
        applyKeyboardPadding(this, null);
        refreshSkin(Skin.current(ime));
        ai = section(VERTICAL);
        toolbar = section(HORIZONTAL);
        keys = section(VERTICAL);
        feedback = new KeyFeedback(ime);
        gestures = new KeyGestures(ime, this, keys, feedback, this::startHold);
    }

    @Override protected void dispatchDraw(Canvas canvas) {
        super.dispatchDraw(canvas);
        gestures.draw(canvas, skin);
    }

    void resetTypingFeedback() {
        gestures.cancel();
        lastLayout = null;
    }

    @Override public WindowInsets onApplyWindowInsets(WindowInsets insets) {
        // Use only the insets left by the IME window. The root can include an already reserved bar.
        int oldBottom = getPaddingBottom();
        applyKeyboardPadding(this, insets);
        // The first bottom inset can arrive after the wrap-content IME has measured its window.
        if (getPaddingBottom() != oldBottom) post(this::requestLayout);
        return insets;
    }

    @SuppressWarnings("deprecation") // Android 8–10 supply the remaining space as system window insets.
    static void applyKeyboardPadding(View panel, WindowInsets insets) {
        int left = 0, right = 0, bottom = 0;
        if (insets != null) {
            if (Build.VERSION.SDK_INT >= 30) {
                android.graphics.Insets safe = insets.getInsets(
                        WindowInsets.Type.navigationBars() | WindowInsets.Type.displayCutout());
                left = safe.left;
                right = safe.right;
                bottom = safe.bottom;
            } else {
                left = insets.getSystemWindowInsetLeft();
                right = insets.getSystemWindowInsetRight();
                bottom = insets.getSystemWindowInsetBottom();
            }
        }
        float density = panel.getResources().getDisplayMetrics().density;
        int edge = Math.round(4 * density);
        panel.setPadding(edge + left, Math.round(3 * density), edge + right, edge + bottom);
    }

    boolean refreshSkin(Skin current) {
        if (skin == current) return false;
        skin = current;
        setBackgroundColor(skin.wash);
        lastLayout = null;
        return true;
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

    private TextView key(LinearLayout row, String key, float weight, int bg, int ink, int size) {
        TextView view = button(row, key, weight, size, bg, ink, () -> ime.press(key));
        if (key.equals("⌫")) view.setContentDescription("退格");
        gestures.bind(view, key, keyHeight);
        return view;
    }

    void spaceVoice(boolean available) {
        if (space == null) return;
        gestures.spaceVoice(available);
        boolean slide = TypingPrefs.get(ime).gestures() && ime.canSlideCursor();
        space.setContentDescription((available ? "空格，长按说话" : "空格") + (slide ? "，左右滑动移动光标" : ""));
        space.setSingleLine(true);
        space.setText("空格");
    }

    private void startHold(int id, float rawY) {
        VoiceInput session = ime.beginVoice(true);
        if (session != null && session.holding()) {
            touchId = id;
            touchY = rawY;
            heldVoice = session;
        }
    }

    // The original space key is hidden by the dictation panel. Track the initiating finger
    // on the persistent root so its release still stops recording, even outside the key.
    @Override public boolean dispatchTouchEvent(MotionEvent event) {
        int action = event.getActionMasked();
        if (action == MotionEvent.ACTION_DOWN && heldVoice != null) endHold(true);
        if (heldVoice == null) return gestures.dispatch(event) || super.dispatchTouchEvent(event);
        boolean up = action == MotionEvent.ACTION_UP || (action == MotionEvent.ACTION_POINTER_UP
                && event.getPointerId(event.getActionIndex()) == touchId);
        if (heldVoice.holding() && (action == MotionEvent.ACTION_MOVE || up)) {
            int index = event.findPointerIndex(touchId);
            if (index >= 0) {
                float y = event.getRawY() + event.getY(index) - event.getY();
                boolean cancel = y < touchY - dp(64);
                if (cancel != slideCancel) {
                    slideCancel = cancel;
                    if (voiceTitle != null) {
                        voiceTitle.setText(cancel ? "松开取消" : "松开完成 · 上滑取消");
                        voiceTitle.setTextColor(cancel ? skin.warning : skin.ink);
                    }
                    feedback.tactile(this);
                }
            }
        }
        if (up || action == MotionEvent.ACTION_CANCEL) endHold(slideCancel || !up);
        return true;
    }

    private void endHold(boolean cancel) {
        VoiceInput session = heldVoice;
        touchId = -1;
        slideCancel = false;
        heldVoice = null;
        if (session != null) session.releaseSpace(cancel);
    }

    void stopRepeat() {
        gestures.cancel();
    }

    @Override protected void onDetachedFromWindow() {
        endHold(true);
        stopRepeat();
        super.onDetachedFromWindow();
    }

    private void letters(LinearLayout row, String text) {
        for (int i = 0; i < text.length(); i++) {
            key(row, text.substring(i, i + 1), 1, skin.key, skin.ink, 20);
        }
    }

    void layoutKeys(boolean chinese, boolean shift, int symbols, boolean numbersOnly,
                    boolean password, String enter) {
        String id = chinese + "/" + shift + "/" + symbols + "/" + numbersOnly + "/" + password + "/" + enter;
        if (id.equals(lastLayout)) return;
        lastLayout = id;
        gestures.layout(chinese, password);
        space = null;
        keys.removeAllViews();
        if (numbersOnly) {
            String[] rows = {"123+", "456-", "789*", "#0.,"};
            for (String text : rows) {
                LinearLayout row = row(keys, keyHeight);
                letters(row, text);
                if (text.startsWith("#")) key(row, enter, 1, skin.accent, skin.onAccent, 15);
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
        key(bottom, chinese && symbols == 0 ? "，" : ",", 1, skin.key, skin.ink, 19);
        space = key(bottom, "空格", 3.5f, skin.key, skin.muted, 14);
        key(bottom, chinese && symbols == 0 ? "。" : ".", 1, skin.key, skin.ink, 19);
        key(bottom, enter, 1.85f, skin.accent, skin.onAccent, 15);
    }

    private void microphone(LinearLayout line, String description, Runnable action) {
        ImageView mic = new ImageView(ime);
        mic.setImageResource(R.drawable.keyboard_mic);
        mic.setColorFilter(skin.accent);
        mic.setScaleType(ImageView.ScaleType.CENTER);
        mic.setContentDescription(description);
        mic.setFocusable(true);
        StateListDrawable fill = new StateListDrawable();
        fill.addState(new int[]{android.R.attr.state_pressed}, shape(skin.highlight));
        fill.addState(new int[]{}, shape(skin.soft));
        mic.setBackground(fill);
        mic.setOnClickListener(v -> {
            v.performHapticFeedback(HapticFeedbackConstants.KEYBOARD_TAP);
            action.run();
        });
        LayoutParams box = new LayoutParams(dp(38), LayoutParams.MATCH_PARENT);
        box.setMargins(dp(2), dp(3), dp(2), dp(3));
        line.addView(mic, box);
    }

    // Reuse the ranked cells during a composition. No past editor's text survives a reset.
    private final java.util.ArrayList<TextView> candidateCells = new java.util.ArrayList<>();
    private Skin candidateSkin;

    private ImageView personaAvatar(PersonaBook.Role current, boolean stickers) {
        ImageView face = new ImageView(ime);
        face.setImageResource(current == null ? skin.image : Skin.ALL[current.icon].image);
        face.setBackground(shape(current == null ? skin.selected : skin.highlight));
        face.setPadding(dp(2), dp(2), dp(2), dp(2));
        face.setFocusable(true);
        face.setContentDescription((stickers ? "点按表情，长按" : "") + "切换人设，当前"
                + (current == null ? "原语气" : current.name));
        face.setOnClickListener(v -> {
            if (stickers) ime.openFaces(false);
            else ime.showPersonas();
        });
        face.setOnLongClickListener(v -> { ime.showPersonas(); return true; });
        return face;
    }

    void resetCandidates() {
        candidateCells.clear();
        candidateSkin = null;
        toolbar.removeAllViews();
    }

    void showToolbar(String spelling, String[] words, String status, boolean canAsk,
                     boolean drafting, boolean attach, boolean empty, boolean finding, int imageCount) {
        toolbar.removeAllViews();
        if (spelling.isEmpty()) candidateCells.clear();
        LinearLayout line = row(toolbar, toolHeight);
        if (spelling.isEmpty() && !drafting && !ScreenCaptureService.sharing()
                && ime.textSelected() && ime.toolAllowed(KeyboardTool.POLISH)) {
            selectionActions(line);
            return;
        }
        String[] next = ime.predictions();
        if (next.length > 0 && !ScreenCaptureService.sharing()) {
            predictions(line, next);
            return;
        }
        if (spelling.isEmpty()) {
            if (!drafting) {
                shortcuts(line, status, canAsk);
                return;
            }
            if (ime.editing() != null) {
                editTools(line, ime.editing());
                return;
            }
            TextView title = label(status, 13, skin.ink);
            title.setEllipsize(TextUtils.TruncateAt.END);
            title.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
            title.setPadding(dp(4), 0, 0, 0);
            title.setTypeface(Typeface.DEFAULT_BOLD);
            line.addView(title, new LayoutParams(0, LayoutParams.MATCH_PARENT, 1));
            if (finding) {
                button(line, "最近网站", 0, 13, skin.soft, skin.ink, ime::recentPages);
                button(line, "网页中心", 0, 13, skin.selected, skin.accent, ime::openWebCentre);
                return;
            }
            if (drafting) {
                InputScene scene = ime.scene();
                String target = ime.searchTarget();
                String caption = (!target.isEmpty() && scene != InputScene.UP_SEARCH && scene != InputScene.VIDEO_SEARCH
                        ? scene.title + " · " + target : (ime.autoScene() ? "自动 · " : "") + scene.title) + " ▾";
                title.setText(caption);
                title.setTextColor(skin.accent);
                title.setPadding(dp(8), 0, 0, 0);
                title.setContentDescription("切换输入场景，当前" + caption);
                title.setOnClickListener(v -> sceneChoices());
                if (imageCount > 0) {
                    button(line, imageCount + " 张图", 0, 14, skin.selected, skin.accent, ime::submitAi)
                            .setContentDescription("预览已添加的 " + imageCount + " 张图片");
                    if (imageCount < KeyboardImages.MAX) {
                        button(line, "＋相册", 0, 14, skin.soft, skin.ink, ime::chooseImage);
                        button(line, "＋截图", 0, 14, skin.soft, skin.ink, ime::addScreenshot);
                    }
                    return;
                }
                if (attach && empty && !scene.search()) {
                    button(line, scene.shortcut, 0, 13, skin.soft, skin.ink, ime::replyFromScreen);
                }
                if (scene.search() && !attach && !empty && !"联系人".equals(target)) {
                    button(line, "联网", 0, 14, skin.selected, skin.accent, ime::searchCandidates)
                            .setContentDescription("预览公开关键词并联网查找候选");
                }
                button(line, "选图", 0, 14, skin.soft, skin.ink, ime::chooseImage);
                String mode = ScreenCaptureService.direct(ime) ? "单次截图" : "截图 · 开";
                TextView toggle = button(line, attach ? mode : "截图 · 关", 0, 14,
                        attach ? skin.accent : skin.soft, attach ? skin.onAccent : skin.ink, ime::toggleScreen);
                toggle.setSelected(attach);
                toggle.setContentDescription(attach ? "关闭截图" : "开启截图");
                return;
            }
        }
        candidates(line, spelling, words, status);
    }

    private ImageView actionIcon(LinearLayout line, String title, int resource, float weight, Runnable run) {
        ImageView icon = new ImageView(ime);
        icon.setImageResource(resource);
        icon.setScaleType(ImageView.ScaleType.CENTER);
        icon.setColorFilter(skin.ink);
        icon.setContentDescription(title);
        icon.setFocusable(true);
        StateListDrawable states = new StateListDrawable();
        states.addState(new int[]{android.R.attr.state_pressed}, shape(skin.selected));
        states.addState(new int[]{android.R.attr.state_focused}, shape(skin.soft));
        icon.setBackground(states);
        icon.setOnClickListener(v -> {
            v.performHapticFeedback(HapticFeedbackConstants.KEYBOARD_TAP);
            run.run();
        });
        line.addView(icon, new LayoutParams(weight == 0 ? dp(43) : 0, -1, weight));
        return icon;
    }

    private void moreButton(LinearLayout line) {
        ImageView more = actionIcon(line, "更多工具，长按自定义", R.drawable.tool_grid, 0,
                () -> ime.showTray(KeyboardService.Tray.MORE));
        more.setOnLongClickListener(v -> { ime.showTray(KeyboardService.Tray.ORDER); return true; });
    }

    private void shortcuts(LinearLayout line, String status, boolean canAsk) {
        if (ScreenCaptureService.sharing()) {
            button(line, "停止共享", 1, 14, skin.selected, skin.warning, ScreenCaptureService::stopSharing);
            if (canAsk) button(line, "AI 助手", 1, 14, skin.soft, skin.accent, () -> ime.tool(KeyboardTool.ASSIST));
            actionIcon(line, "切换键盘", R.drawable.home_keyboard, 0, ime::switchIme);
            return;
        }
        if (!canAsk) {
            line.addView(label(status, 13, skin.muted), new LayoutParams(0, -1, 1));
            actionIcon(line, "切换键盘", R.drawable.home_keyboard, 0, ime::switchIme);
            return;
        }
        if (ime.canChoosePersona()) {
            ImageView avatar = personaAvatar(PersonaBook.get(ime).active(skin), ime.allowStickers());
            avatar.setBackground(null);
            line.addView(avatar, dp(44), toolHeight);
            View rule = new View(ime);
            rule.setBackgroundColor(skin.line);
            LayoutParams size = new LayoutParams(dp(1), dp(19));
            size.setMargins(dp(5), 0, dp(7), 0);
            line.addView(rule, size);
        }
        int shown = 0;
        for (KeyboardTool tool : ime.tools()) {
            if (!ime.toolAllowed(tool)) continue;
            if (tool == KeyboardTool.ASSIST) {
                LinearLayout slot = new LinearLayout(ime);
                slot.setGravity(Gravity.CENTER);
                line.addView(slot, new LayoutParams(0, -1, 1.65f));
                TextView assistant = button(slot, "AI 助手", 0, 14, skin.selected, skin.accent, () -> ime.tool(tool));
                assistant.setTypeface(Typeface.DEFAULT_BOLD);
                assistant.setContentDescription("AI 助手，输入指令");
                if (getResources().getConfiguration().screenWidthDp >= 330) {
                    android.graphics.drawable.Drawable stars = ime.getDrawable(tool.icon).mutate();
                    stars.setTint(skin.accent);
                    stars.setBounds(0, 0, dp(18), dp(18));
                    assistant.setCompoundDrawables(stars, null, null, null);
                    assistant.setCompoundDrawablePadding(dp(6));
                    assistant.setPadding(dp(12), 0, dp(12), 0);
                }
                assistant.setAutoSizeTextTypeUniformWithConfiguration(10, 14, 1, android.util.TypedValue.COMPLEX_UNIT_SP);
            } else {
                ImageView icon = actionIcon(line, tool.title, tool.icon, 1, () -> ime.tool(tool));
                if (tool == KeyboardTool.EMOJI) {
                    icon.setContentDescription("表情，长按打开自定义表情");
                    icon.setOnLongClickListener(v -> { ime.openFaces(true); return true; });
                }
            }
            if (++shown == KeyboardTool.PINNED) break;
        }
        moreButton(line);
    }

    private void selectionActions(LinearLayout line) {
        for (KeyboardTool action : new KeyboardTool[]{KeyboardTool.POLISH, KeyboardTool.TRANSLATE}) {
            TextView choice = button(line, action.title, 1, 15,
                    action == KeyboardTool.POLISH ? skin.selected : Color.TRANSPARENT,
                    skin.accent, () -> ime.tool(action));
            choice.setContentDescription(action.title + "选中文字");
        }
        button(line, "复制", 1, 15, Color.TRANSPARENT, skin.ink, () -> ime.clipboard(android.R.id.copy));
        moreButton(line);
    }

    private void editTools(LinearLayout line, KeyboardEdit task) {
        for (KeyboardTool action : new KeyboardTool[]{KeyboardTool.POLISH, KeyboardTool.TRANSLATE}) {
            boolean on = task.action == action;
            button(line, action.title, 0, 14, on ? skin.selected : Color.TRANSPARENT, skin.accent,
                    () -> ime.editAction(action)).setSelected(on);
        }
        String hint = task.action == KeyboardTool.TRANSLATE ? "中文转英文 · 其他转中文" : "保留原意 · 仅发文字";
        TextView detail = label(hint, 12, skin.muted);
        detail.setEllipsize(TextUtils.TruncateAt.END);
        line.addView(detail, new LayoutParams(0, -1, 1));
    }

    private void predictions(LinearLayout line, String[] next) {
        TextView hint = label("联想", 13, skin.muted);
        line.addView(hint, dp(43), LayoutParams.MATCH_PARENT);
        HorizontalScrollView scroll = new HorizontalScrollView(ime);
        scroll.setHorizontalScrollBarEnabled(false);
        LinearLayout choices = new LinearLayout(ime);
        scroll.addView(choices, LayoutParams.WRAP_CONTENT, LayoutParams.MATCH_PARENT);
        line.addView(scroll, new LayoutParams(0, -1, 1));
        for (String word : next) {
            TextView choice = button(choices, word, 0, 17, skin.card, skin.ink, () -> ime.pickPrediction(word));
            choice.setContentDescription("联想词 " + word);
            if (ime.remembered(word)) forgetOnHold(choice, word);
        }
        button(line, "×", 0, 20, skin.soft, skin.accent, ime::dismissPredictions)
                .setContentDescription("收起联想，显示工具栏");
    }

    private void forgetOnHold(TextView choice, String word) {
        choice.setOnLongClickListener(v -> {
            if (!ime.remembered(word)) return false;
            toolbar.removeAllViews();
            LinearLayout line = row(toolbar, toolHeight);
            TextView title = label("忘记「" + word + "」？", 14, skin.ink);
            title.setEllipsize(TextUtils.TruncateAt.END);
            line.addView(title, new LayoutParams(0, -1, 1));
            button(line, "取消", 0, 14, skin.soft, skin.ink, ime::restoreCandidates);
            button(line, "移除记忆", 0, 14, skin.accent, skin.onAccent, () -> ime.forget(word));
            return true;
        });
    }

    private TextView candidateCell(LinearLayout parent, int index, String word) {
        if (candidateSkin != skin) {
            candidateCells.clear();
            candidateSkin = skin;
        }
        TextView choice;
        if (index == candidateCells.size()) {
            choice = button(parent, "", 0, 18, index == 0 ? skin.selected : Color.TRANSPARENT,
                    index == 0 ? skin.ink : skin.accent, () -> {});
            choice.setOnClickListener(v -> {
                feedback.tactile(v);
                ime.pick((String) v.getTag());
            });
            candidateCells.add(choice);
        } else {
            choice = candidateCells.get(index);
            if (choice.getParent() instanceof LinearLayout old) old.removeView(choice);
            parent.addView(choice);
        }
        boolean corrected = ime.corrected(word);
        choice.setTag(word);
        choice.setText(corrected ? "↗ " + word : word);
        choice.setContentDescription(corrected ? "邻键纠错 " + word : null);
        if (ime.remembered(word)) forgetOnHold(choice, word);
        else {
            choice.setOnLongClickListener(null);
            choice.setLongClickable(false);
        }
        return choice;
    }

    private void candidates(LinearLayout line, String spelling, String[] words, String status) {
        HorizontalScrollView strip = new HorizontalScrollView(ime);
        strip.setHorizontalScrollBarEnabled(false);
        LinearLayout choices = new LinearLayout(ime);
        strip.addView(choices, LayoutParams.WRAP_CONTENT, LayoutParams.MATCH_PARENT);
        line.addView(strip, LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT);
        button(choices, spelling, 0, 15, skin.soft, skin.muted, () -> ime.pick(spelling));
        boolean enabled = ime.allowStickers();
        int sticker = enabled ? StickerTopics.match(words) : -1;
        String fallback = enabled && sticker < 0 ? StickerTopics.fallback(spelling) : null;
        for (int i = 0; i < words.length; i++) {
            String word = words[i];
            candidateCell(choices, i, word);
            if (i == 0 && fallback != null) {
                button(choices, fallback + "表情", 0, 14, skin.soft, skin.accent, () -> ime.openStickers(fallback));
            } else if (i == sticker) {
                String topic = StickerTopics.topic(word);
                button(choices, "☺ 表情", 0, 14, skin.soft, skin.accent, () -> ime.openStickers(topic))
                        .setContentDescription("查看" + topic + "表情");
            }
        }
        if (words.length == 0) choices.addView(label(status, 13, skin.muted));
    }

    void showStickers(StickerSession s, String spelling, String[] words) {
        clearAi();
        ai.setVisibility(VISIBLE);
        boolean editing = s.edit != null;
        keys.setVisibility(editing ? VISIBLE : GONE);
        toolbar.setVisibility(GONE);
        if (!editing) stopRepeat();
        LinearLayout head = row(ai, toolHeight);
        if (editing) {
            button(head, "取消", 0, 14, skin.soft, skin.ink, s::back);
            if (!spelling.isEmpty()) {
                candidates(head, spelling, words, "点拼音直接输入");
                return;
            }
            TextView typed = label(s.edit.isEmpty() ? "在这里写配字" : s.edit + "▏", 15,
                    s.edit.isEmpty() ? skin.muted : skin.ink);
            typed.setEllipsize(TextUtils.TruncateAt.START);
            head.addView(typed, new LayoutParams(0, -1, 1));
            button(head, "清空", 0, 14, skin.soft, skin.accent, () -> {
                s.edit = "";
                ime.editStickerText(s);
            });
            return;
        }
        if (s.original == null) stickerGallery(s, head);
        else stickerPreview(s, head);
    }

    private static final StickerSession.Tab[] FACE_TABS = {StickerSession.Tab.LOCAL, StickerSession.Tab.CUSTOM,
            StickerSession.Tab.SAVED, StickerSession.Tab.RECENT, StickerSession.Tab.EMOJI};
    private static final String[] FACE_LABELS = {"表情包", "自定义", "收藏", "最近", "Emoji"};
    private static final String[] EMOJI = {"😀","😆","😂","🤣","😊","🥰","😍","😘",
            "😎","🥳","🤔","🙃","😅","🥹","😢","😭",
            "😴","😱","😤","🙄","🤭","🤗","🤩","😜",
            "👍","👏","🙏","💪","👌","❤️","🌹","🎉"};

    private void stickerGallery(StickerSession s, LinearLayout head) {
        boolean online = s.tab == StickerSession.Tab.ONLINE;
        for (int i=0; i<FACE_TABS.length; i++) {
            StickerSession.Tab tab = FACE_TABS[i];
            boolean selected = tab == s.tab || (online && tab == StickerSession.Tab.LOCAL);
            TextView control = button(head, FACE_LABELS[i], i < 2 ? 1.28f : 1, 14,
                    selected ? skin.selected : Color.TRANSPARENT, selected ? skin.accent : skin.ink,
                    () -> { if (tab != s.tab) s.open(tab, s.topic); });
            control.setAutoSizeTextTypeUniformWithConfiguration(10, 14, 1, android.util.TypedValue.COMPLEX_UNIT_SP);
            control.setSelected(selected);
            if (selected) control.setTypeface(Typeface.DEFAULT_BOLD);
        }
        actionIcon(head, "返回键盘", R.drawable.home_keyboard, 0, s::back);
        if (s.tab == StickerSession.Tab.EMOJI) {
            for (int r=0; r<4; r++) {
                LinearLayout line = row(ai, keyHeight);
                for (int c=0; c<8; c++) {
                    String emoji = EMOJI[r*8+c];
                    button(line, emoji, 1, 22, Color.TRANSPARENT, skin.ink, () -> ime.emoji(s, emoji));
                }
            }
            return;
        }

        boolean topics = online || s.tab == StickerSession.Tab.LOCAL;
        boolean custom = s.tab == StickerSession.Tab.CUSTOM;
        boolean pages = s.items.size() > 6;
        int height = keyHeight * 4;
        if (topics || custom || pages) {
            height -= toolHeight;
            LinearLayout controls = row(ai, toolHeight);
            if (topics) {
                HorizontalScrollView scroll = new HorizontalScrollView(ime);
                scroll.setHorizontalScrollBarEnabled(false);
                LinearLayout labels = new LinearLayout(ime);
                scroll.addView(labels, LayoutParams.WRAP_CONTENT, LayoutParams.MATCH_PARENT);
                controls.addView(scroll, new LayoutParams(0, -1, 1));
                if (online) button(labels, "‹ 本地", 0, 13, skin.soft, skin.accent,
                        () -> s.open(StickerSession.Tab.LOCAL, s.topic));
                button(labels, s.topic, 0, 14, skin.card, skin.accent, () -> s.open(s.tab, s.topic)).setSelected(true);
                for (String tag : StickerTopics.ALL) {
                    if (!tag.equals(s.topic)) button(labels, tag, 0, 14, Color.TRANSPARENT, skin.ink, () -> s.open(s.tab, tag));
                }
                if (online) button(controls, s.fetching ? "搜索中…" : "换一批", 0, 14,
                        skin.accent, skin.onAccent, s::next).setEnabled(!s.fetching);
                else button(controls, "联网搜图", 0, 14, skin.soft, skin.accent,
                        () -> s.open(StickerSession.Tab.ONLINE, s.topic)).setContentDescription("联网搜图，仅查询" + s.topic);
            } else {
                if (custom) {
                    button(controls, "＋ 从相册添加", 1.4f, 14, skin.accent, skin.onAccent, () -> ime.importSticker(s));
                    button(controls, "用模板制作", 1, 14, skin.soft, skin.ink, () -> s.open(StickerSession.Tab.LOCAL, s.topic));
                } else pad(controls, 1);
                if (pages) button(controls, "换一批", 0, 14, skin.soft, skin.accent, s::next);
            }
        }
        if (s.items.isEmpty()) {
            ai.addView(label(s.status, 14, skin.muted), LayoutParams.MATCH_PARENT, height);
            return;
        }
        for (int r = 0; r < 2; r++) {
            LinearLayout line = row(ai, height / 2);
            for (int c = 0; c < 3; c++) {
                int index = s.offset + r * 3 + c;
                if (index >= s.items.size()) { pad(line, 1); continue; }
                StickerStore.Item image = s.items.get(index);
                ImageView tile = stickerImage(line, image, 1);
                tile.setContentDescription((custom ? "自定义" : image.topic.isEmpty() ? s.topic : image.topic) + "表情 " + (index + 1)
                        + ("image/gif".equals(image.mime) ? " 动图" : "") + "，预览和配字");
                tile.setOnClickListener(v -> s.choose(image));
            }
        }
    }

    private ImageView stickerImage(LinearLayout line, StickerStore.Item image, float weight) {
        ImageView tile = new ImageView(ime);
        tile.setScaleType(ImageView.ScaleType.FIT_CENTER);
        tile.setImageBitmap(image.bitmap);
        tile.setPadding(dp(2), dp(2), dp(2), dp(2));
        tile.setBackground(shape(skin.card));
        LayoutParams cell = new LayoutParams(0, -1, weight);
        cell.setMargins(dp(2), dp(2), dp(2), dp(2));
        line.addView(tile, cell);
        return tile;
    }

    private void stickerPreview(StickerSession s, LinearLayout head) {
        if (s.confirmingRemoval) {
            head.addView(label("从自定义移除这张图？", 14, skin.ink), new LayoutParams(0, -1, 1));
            button(head, "取消", 0, 14, skin.soft, skin.ink, s::back);
            button(head, "确认移除", 0, 14, skin.selected, skin.warning, s::changeCustom);
            stickerImage(row(ai, keyHeight*4), s.original, 1).setContentDescription("要移除的自定义表情");
            return;
        }
        button(head, "‹ 返回", .83f, 14, skin.soft, skin.ink, s::back);
        boolean ready = s.preview != null && !s.saving && !s.inserting;
        button(head, s.favorite ? "★ 已收藏" : "☆ 收藏", 1.1f, 14,
                s.favorite ? skin.selected : skin.card, skin.accent, s::toggle).setEnabled(ready);
        String custom = s.removable() ? "移除" : s.savedCustom ? "已存自定义" : "存为自定义";
        button(head, custom, 1.32f, 14, skin.soft, s.removable() ? skin.warning : skin.accent,
                s::changeCustom).setEnabled(ready && !s.savedCustom);
        boolean gif = "image/gif".equals(s.original.mime);
        String insert = gif ? (s.caption.isEmpty() ? "插入动图" : "插入静态图") : "插入图片";
        button(head, s.creating ? "制图中" : s.inserting ? "插入中" : s.saving ? "保存中" : insert, 1.24f, 14,
                skin.accent, skin.onAccent, s::insert).setEnabled(ready);
        int height = keyHeight * 4 - toolHeight;
        LinearLayout body = row(ai, height);
        stickerImage(body, s.preview == null ? s.original : s.preview, 1)
                .setContentDescription(s.caption.isEmpty() ? "原图预览" : "配字预览，" + s.caption);
        LinearLayout options = new LinearLayout(ime);
        options.setOrientation(VERTICAL);
        body.addView(options, new LayoutParams(0, -1, 1.18f));
        for (String line : s.lines) {
            boolean current = s.caption.equals(line);
            TextView option = button(row(options, height / 4), line, 1, 14,
                    current ? skin.selected : skin.card, current ? skin.accent : skin.ink,
                    () -> s.compose(current ? "" : line));
            option.setEllipsize(TextUtils.TruncateAt.END);
        }
        button(row(options, height / 4), s.caption.isEmpty() ? "自己写" : "修改配字", 1, 14,
                skin.soft, skin.accent, s::startEdit);
        LinearLayout foot = row(ai, toolHeight);
        button(foot, s.aiBusy ? "取消生成" : "AI 配梗", 1.45f, 14, skin.selected, skin.accent, s::writeCaptions)
                .setContentDescription(s.aiBusy ? "取消生成" : "AI 配梗，仅发送主题" + s.topic);
        button(foot, "原图", 1, 14, skin.soft, skin.ink, () -> s.compose(""));
        button(foot, s.top ? "字在上" : "字在下", 1.15f, 14, skin.card, skin.ink, () -> s.style(0));
        button(foot, new String[]{"小字","中字","大字"}[s.size], 1, 14, skin.card, skin.ink, () -> s.style(1));
        int ink = StickerSession.COLORS[s.color];
        button(foot, "字色", 1, 14, Color.luminance(ink) > .18f ? 0xff191820 : Color.WHITE, ink, () -> s.style(2));
    }

    void showTray(KeyboardService.Tray tray, java.util.List<KeyboardTool> tools) {
        if (tray == KeyboardService.Tray.ORDER && ai.getChildAt(0) instanceof ToolbarEditor) return;
        stopRepeat();
        clearAi();
        toolbar.setVisibility(GONE);
        keys.setVisibility(GONE);
        ai.setVisibility(VISIBLE);
        if (tray == KeyboardService.Tray.ORDER) {
            ai.addView(new ToolbarEditor(ime, skin, tools, ime::saveTools,
                    () -> ime.showTray(KeyboardService.Tray.MORE)), -1, aiBodyHeight);
            return;
        }
        LinearLayout bar = row(ai, toolHeight);
        if (tray == KeyboardService.Tray.MORE) {
            button(bar, "键盘设置", 0, 13, Color.TRANSPARENT, skin.ink, ime::typingSettings);
            pad(bar, 1);
            button(bar, "自定义", 0, 14, skin.selected, skin.accent, () -> ime.showTray(KeyboardService.Tray.ORDER));
        } else {
            button(bar, "‹ 更多", 0, 14, Color.TRANSPARENT, skin.accent, () -> ime.showTray(KeyboardService.Tray.MORE));
            pad(bar, 1);
        }
        button(bar, "收起", 0, 14, Color.TRANSPARENT, skin.accent, () -> ime.showTray(null));
        if (tray == KeyboardService.Tray.MORE) {
            LinearLayout line = null;
            int count = 0, columns = 4;
            for (KeyboardTool tool : tools) {
                if (count++ % columns == 0) line = row(ai, keyHeight * 4 / 3);
                boolean enabled = ime.toolAllowed(tool);
                TextView tile = button(line, tool.title, 1, 13, skin.card, skin.ink, () -> ime.tool(tool));
                tile.setEnabled(enabled);
                if (!enabled) tile.setAlpha(0.45f);
                tile.setAutoSizeTextTypeUniformWithConfiguration(10, 13, 1, android.util.TypedValue.COMPLEX_UNIT_SP);
                android.graphics.drawable.Drawable mark = ime.getDrawable(tool.icon).mutate();
                int side = dp(keyHeight >= dp(50) ? 22 : 18);
                mark.setBounds(0, 0, side, side);
                mark.setTint(skin.accent);
                tile.setCompoundDrawables(null, mark, null, null);
                tile.setCompoundDrawablePadding(dp(3));
                tile.setPadding(0, dp(keyHeight >= dp(50) ? 9 : 4), 0, 0);
            }
        } else {
            ai.addView(label("剪贴板", 16, skin.ink), -1, keyHeight);
            LinearLayout choices = row(ai, keyHeight);
            button(choices, "全选", 1, 14, skin.card, skin.ink, () -> ime.clipboard(android.R.id.selectAll));
            button(choices, "剪切", 1, 14, skin.card, skin.ink, () -> ime.clipboard(android.R.id.cut)).setEnabled(ime.textSelected());
            button(choices, "复制", 1, 14, skin.card, skin.ink, () -> ime.clipboard(android.R.id.copy)).setEnabled(ime.textSelected());
            button(choices, "粘贴", 1, 14, skin.selected, skin.accent, () -> ime.clipboard(android.R.id.paste));
            ai.addView(label("由当前应用处理，键盘不保存剪贴板历史", 13, skin.muted), -1, keyHeight * 2);
        }
    }

    void showPersonas(boolean editable) {
        stopRepeat();
        clearAi();
        toolbar.setVisibility(GONE);
        keys.setVisibility(GONE);
        ai.setVisibility(VISIBLE);
        PersonaBook book = PersonaBook.get(ime);
        String mode = book.mode();
        PersonaBook.Role current = book.active(skin);
        LinearLayout head = row(ai, toolHeight);
        TextView title = label("说话人设", 16, skin.ink);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        title.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
        title.setPadding(dp(8), 0, 0, 0);
        head.addView(title, new LayoutParams(0, -1, 1));
        if (editable) {
            if (current != null) button(head, "编辑", 0, 14, skin.soft, skin.accent, () -> ime.editPersona(current))
                    .setContentDescription("编辑当前人设 " + current.name);
            button(head, "＋ 新增", 0, 14, skin.accent, skin.onAccent, () -> ime.editPersona(null))
                    .setContentDescription("新增人设");
        }
        button(head, "收起", 0, 14, skin.soft, skin.accent, ime::closePersonas);

        LinearLayout modes = row(ai, toolHeight);
        boolean follow = PersonaBook.FOLLOW.equals(mode);
        button(modes, "原语气", 1, 13, current == null ? skin.selected : skin.card, skin.accent,
                () -> ime.choosePersona(PersonaBook.OFF)).setSelected(current == null);
        button(modes, "跟随皮肤", 1.2f, 13, follow ? skin.selected : skin.card, skin.accent,
                () -> ime.choosePersona(PersonaBook.FOLLOW)).setSelected(follow);
        modes.addView(label(editable ? "长按卡片编辑" : "仅切换人设", 12, skin.muted),
                new LayoutParams(0, -1, 1.45f));

        ScrollView scroll = new ScrollView(ime);
        LinearLayout grid = new LinearLayout(ime);
        grid.setOrientation(VERTICAL);
        scroll.addView(grid, LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT);
        int height = keyHeight * 4 - toolHeight;
        ai.addView(scroll, LayoutParams.MATCH_PARENT, height);
        boolean small = getResources().getConfiguration().screenWidthDp < 340
                || getResources().getConfiguration().fontScale > 1.13f;
        int columns = small ? 2 : 3, count = 0;
        LinearLayout line = null;
        for (PersonaBook.Role role : book.all()) {
            if (count++ % columns == 0) line = row(grid, Math.max(dp(47), height / 3));
            boolean selected = current != null && role.id.equals(current.id);
            LinearLayout cell = new LinearLayout(ime);
            cell.setGravity(Gravity.CENTER_VERTICAL);
            cell.setPadding(dp(5), 0, dp(4), 0);
            cell.setBackground(shape(selected ? skin.accent : skin.card));
            cell.setFocusable(true);
            cell.setSelected(selected);
            cell.setContentDescription(role.name + "，" + role.caption + (editable ? "，长按编辑" : ""));
            cell.setOnClickListener(v -> ime.choosePersona(role.id));
            if (editable) cell.setOnLongClickListener(v -> { ime.editPersona(role); return true; });
            LayoutParams box = new LayoutParams(0, -1, 1);
            box.setMargins(dp(2), dp(2), dp(2), dp(2));
            line.addView(cell, box);
            ImageView face = new ImageView(ime);
            face.setImageResource(Skin.ALL[role.icon].image);
            cell.addView(face, dp(32), dp(32));
            LinearLayout labels = new LinearLayout(ime);
            labels.setOrientation(VERTICAL);
            labels.setPadding(dp(4), 0, 0, 0);
            cell.addView(labels, new LayoutParams(0, -2, 1));
            TextView name = label(role.name, 14, selected ? skin.onAccent : skin.ink);
            name.setGravity(Gravity.START);
            name.setTypeface(Typeface.DEFAULT_BOLD);
            name.setEllipsize(TextUtils.TruncateAt.END);
            labels.addView(name, -1, -2);
            TextView style = label(role.caption, 11, selected ? skin.onAccent : skin.muted);
            style.setGravity(Gravity.START);
            labels.addView(style, -1, -2);
        }
        if (count % columns != 0) pad(line, columns - count % columns);
    }

    private void sceneChoices() {
        stopRepeat();
        toolbar.setVisibility(GONE);
        keys.setVisibility(GONE);
        ai.removeAllViews();
        LinearLayout line = row(ai, toolHeight);
        button(line, "自动识别", 0, 14, ime.autoScene() ? skin.selected : skin.card, skin.accent,
                () -> ime.chooseScene(null));
        line.addView(label("仅本次指令有效", 13, skin.muted), new LayoutParams(0, -1, 1));
        button(line, "收起", 0, 14, skin.soft, skin.accent, () -> ime.chooseScene(ime.sceneChoice()));
        ScrollView scroll = new ScrollView(ime);
        LinearLayout choices = new LinearLayout(ime);
        choices.setOrientation(VERTICAL);
        scroll.addView(choices, LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT);
        ai.addView(scroll, LayoutParams.MATCH_PARENT, aiBodyHeight);
        int count = 0;
        int columns = getResources().getConfiguration().screenWidthDp < 350 ? 3 : 4;
        for (InputScene scene : InputScene.values()) {
            if (count++ % columns == 0) line = row(choices, toolHeight);
            boolean selected = scene == (ime.autoScene() ? ime.scene() : ime.sceneChoice());
            button(line, scene.title, 1, 13, selected ? skin.accent : skin.card, selected ? skin.onAccent : skin.ink,
                    () -> ime.chooseScene(scene)).setSelected(selected);
        }
        if (count % columns != 0) pad(line, columns - count % columns);
    }

    void clearAi() {
        countdown = null;
        voiceTitle = null;
        voiceText = null;
        meter = null;
        ai.removeAllViews();
        ai.setVisibility(GONE);
    }

    void showVoice(VoiceInput voice, boolean draft) {
        stopRepeat();
        clearAi();
        ai.setVisibility(VISIBLE);
        toolbar.setVisibility(GONE);
        keys.setVisibility(GONE);
        LinearLayout bar = row(ai, toolHeight);
        button(bar, "取消", 0, 14, skin.soft, skin.ink, ime::cancelVoice);
        TextView title = label(voice.holding() ? (slideCancel ? "松开取消" : "松开完成 · 上滑取消") : voice.heading,
                15, voice.holding() && slideCancel ? skin.warning : skin.ink);
        voiceTitle = title;
        title.setTypeface(Typeface.DEFAULT_BOLD);
        bar.addView(title, new LayoutParams(0, -1, 1));
        if (voice.holding()) {
            secondsLeft = voice.remainingSeconds();
            countdown = label(secondsLeft < 0 ? "" : ime.getString(R.string.voice_seconds_left, secondsLeft), 13, skin.muted);
            bar.addView(countdown, dp(56), -1);
        } else if (voice.primary != null) {
            button(bar, voice.primary, 0, 14, skin.accent, skin.onAccent, voice.action);
        } else pad(bar, .2f);

        LinearLayout body = new LinearLayout(ime);
        body.setOrientation(VERTICAL);
        body.setGravity(Gravity.CENTER);
        body.setBackground(shape(skin.paper));
        LayoutParams area = new LayoutParams(-1, keyHeight * 4 + (draft ? toolHeight : 0) - dp(6));
        area.setMargins(dp(3), dp(3), dp(3), dp(3));
        ai.addView(body, area);
        if (voice.recording()) {
            meter = new LevelMeter();
            body.addView(meter, dp(148), keyHeight);
        }
        TextView status = label(voice.status, 15, skin.accent);
        status.setTypeface(Typeface.DEFAULT_BOLD);
        status.setAccessibilityLiveRegion(ACCESSIBILITY_LIVE_REGION_POLITE);
        body.addView(status, -1, toolHeight);
        voiceText = label(voice.body.isEmpty() ? "停顿或点「完成」后填入文字" : voice.body, 15,
                voice.body.isEmpty() ? skin.muted : skin.ink);
        voiceText.setSingleLine(false);
        voiceText.setPadding(dp(16), dp(4), dp(16), dp(4));
        ScrollView preview = new ScrollView(ime);
        preview.addView(voiceText);
        body.addView(preview, new LayoutParams(-1, 0, 1));
        if (voice.secondary != null) {
            LinearLayout extra = row(body, toolHeight);
            extra.setGravity(Gravity.CENTER);
            button(extra, voice.secondary, 0, 14, skin.soft, skin.accent, voice.alternative);
        }
    }

    void voicePreview(String words) {
        if (voiceText == null) return;
        voiceText.setTextColor(skin.ink);
        voiceText.setText(words);
        ScrollView scroll = (ScrollView) voiceText.getParent();
        if (scroll != null) scroll.post(() -> scroll.fullScroll(FOCUS_DOWN));
    }

    void voiceLevel(float db) {
        if (meter != null) meter.add(db);
        if (heldVoice != null && countdown != null && secondsLeft >= 0) {
            int remaining = heldVoice.remainingSeconds();
            if (remaining >= 0 && remaining != secondsLeft) {
                secondsLeft = remaining;
                countdown.setText(ime.getString(R.string.voice_seconds_left, remaining));
            }
        }
    }

    /** Display only the level indications supplied by the speech service. */
    @android.annotation.SuppressLint("ViewConstructor")
    private final class LevelMeter extends View {
        private final Paint pen = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final float[] bars = new float[23];
        LevelMeter() {
            super(KeyboardPanel.this.getContext());
            pen.setStrokeCap(Paint.Cap.ROUND);
            pen.setStrokeWidth(dp(3));
            pen.setColor(skin.accent);
        }
        void add(float db) {
            System.arraycopy(bars, 1, bars, 0, bars.length - 1);
            bars[bars.length - 1] = Math.min(1, Math.max(0, (db + 2) / 14f));
            invalidate();
        }
        @Override protected void onDraw(Canvas canvas) {
            float mid = getHeight() / 2f;
            for (int i = 0; i < bars.length; i++) {
                float x = (i + .5f) * getWidth() / bars.length;
                float radius = mid * (.07f + .6f * bars[i]);
                canvas.drawLine(x, mid - radius, x, mid + radius, pen);
            }
        }
    }

    // Keep the input connection alive while giving the app room to lay out more content.
    // No draft, previous image or send action is displayed in this strip.
    void showCaptureStrip(boolean capturing, int imageCount, boolean canSpeak) {
        stopRepeat();
        clearAi();
        toolbar.setVisibility(GONE);
        keys.setVisibility(GONE);
        ai.setVisibility(VISIBLE);
        LinearLayout line = row(ai, toolHeight);
        if (capturing) {
            button(line, "取消截图", 0, 14, skin.soft, skin.ink, ime::cancelScreenshot);
            line.addView(label("正在截取上方画面…", 14, skin.accent), new LayoutParams(0, -1, 1));
            return;
        }
        boolean sharing = ScreenCaptureService.sharing();
        boolean compact = sharing || getResources().getConfiguration().screenWidthDp < 360;
        String preview = (compact ? "预览 " : "展开预览 · ") + imageCount + " 张";
        button(line, preview, 0, 14, skin.soft, skin.ink, ime::expandImages);
        button(line, compact ? "编辑" : "编辑指令", 0, 14, skin.soft, skin.ink, ime::editAi);
        if (canSpeak) microphone(line, "口述 AI 指令", ime::dictateImagePrompt);
        pad(line, 1);
        if (sharing) {
            button(line, "停止共享", 0, 13, skin.soft, skin.accent, ScreenCaptureService::stopSharing);
        }
        if (imageCount < KeyboardImages.MAX) {
            button(line, "＋截图", 0, 14, skin.accent, skin.onAccent, ime::addScreenshot);
        }
        if (compact) {
            for (int i = 0; i < line.getChildCount(); i++) {
                if (line.getChildAt(i) instanceof TextView key) key.setPadding(dp(5), 0, dp(5), 0);
            }
        }
    }

    boolean captureStripReady() {
        return !isLayoutRequested() && ai.getVisibility() == VISIBLE && ai.getHeight() == toolHeight
                && toolbar.getVisibility() == GONE && keys.getVisibility() == GONE
                && getHeight() == getPaddingTop() + toolHeight + getPaddingBottom();
    }

    void showAi(String draft, KeyboardReply output, int selected, String error, boolean busy, boolean capturing,
                String action, KeyboardImages photos, AiProfile destination, boolean webAnswer, boolean canSpeak) {
        countdown = null;
        voiceTitle = null;
        voiceText = null;
        meter = null;
        ai.removeAllViews();
        boolean preview = output != null;
        ai.setVisibility(draft == null ? GONE : VISIBLE);
        boolean hide = preview || busy || capturing || photos != null;
        keys.setVisibility(hide ? GONE : VISIBLE);
        toolbar.setVisibility(hide ? GONE : VISIBLE);
        if (hide) stopRepeat();
        if (draft == null) return;

        LinearLayout line = row(ai, toolHeight);
        if (photos != null && !busy && !capturing) {
            showImages(line, draft, photos, destination, error);
            return;
        }
        button(line, "取消", 0, 14, skin.soft, skin.ink, ime::closeAi);
        if (preview) {
            if (output.asks()) {
                pad(line, 1);
                button(line, "补充指令", 0, 14, skin.accent, skin.onAccent, ime::editAi);
                showOptions(output, selected);
                return;
            }
            if (webAnswer) button(line, "来源", 0, 14, skin.soft, skin.ink, ime::backToPages);
            else button(line, "编辑", 0, 14, skin.soft, skin.ink, ime::editAi);
            button(line, "复制", 0, 14, skin.soft, skin.ink, ime::copyAi);
            pad(line, 1);
            button(line, ime.editing() != null && ime.editing().replaces() ? "替换选中" :
                    output.creatorNames() ? "填入昵称" : output.searchTerms ? "填入搜索词"
                    : output.selectable() ? "插入所选" : "插入结果", 0, 14,
                    skin.accent, skin.onAccent, ime::insertAi);
            if (output.selectable() || output.creatorNames() || (output.searchTerms && !output.options.get(0).type.isEmpty())) {
                showOptions(output, selected);
                return;
            }
        } else if (busy || capturing) {
            line.addView(label(capturing ? "等待选图…" : "正在生成…", 15, skin.accent),
                    new LayoutParams(0, LayoutParams.MATCH_PARENT, 1));
        } else {
            HorizontalScrollView scroll = new HorizontalScrollView(ime);
            scroll.setHorizontalScrollBarEnabled(false);
            InputScene scene = ime.scene();
            if (ime.canChoosePersona()) {
                int side = toolHeight - dp(6);
                line.addView(personaAvatar(PersonaBook.get(ime).active(skin), false), side, side);
                scroll.setPadding(dp(4), 0, dp(4), 0);
            }
            String hint = "预览".equals(action) && !scene.search() ? "留空默认" + scene.shortcut : scene.hint;
            if (ime.editing() != null) hint = "输入要" + ime.editing().action.title + "的文字";
            else if ("搜索".equals(action)) hint = "输入网站名或公开搜索词";
            else if (draft.isEmpty() && !scene.search() && "生成".equals(action)) {
                OwnerMemory.Snapshot owner = OwnerMemory.view(ime);
                if (owner.enabled) hint = owner.nickname + "，" + hint;
            }
            scroll.addView(label(draft.isEmpty() ? hint : draft, 15,
                    draft.isEmpty() ? skin.muted : skin.ink));
            line.addView(scroll, new LayoutParams(0, LayoutParams.MATCH_PARENT, 1));
            if (!draft.isEmpty()) scroll.post(() -> scroll.fullScroll(FOCUS_RIGHT));
            if (canSpeak) microphone(line, "口述 AI 指令", ime::beginVoice);
            button(line, action, 0, 14, skin.accent, skin.onAccent, ime::submitAi);
        }
        if (preview || busy || capturing || error != null) {
            TextView text = label(preview ? output.body(0) : busy || capturing ? draft : error, preview ? 16 : 14,
                    error == null ? skin.ink : skin.warning);
            text.setSingleLine(false);
            text.setGravity(Gravity.START);
            text.setPadding(dp(10), dp(6), dp(10), dp(6));
            ScrollView scroll = new ScrollView(ime);
            scroll.addView(text);
            ai.addView(scroll, LayoutParams.MATCH_PARENT, hide ? aiBodyHeight : toolHeight);
        }
    }

    void showWeb(WebKeys web, boolean busy) {
        stopRepeat();
        toolbar.setVisibility(GONE);
        keys.setVisibility(GONE);
        ai.removeAllViews();
        ai.setVisibility(VISIBLE);
        LinearLayout bar = row(ai, toolHeight);
        button(bar, busy ? "停止" : web.searchScene != null ? "返回" : "取消", 0, 14, skin.soft, skin.ink, ime::cancelWeb);
        TextView centre = null;
        if (!busy) {
            button(bar, "搜索", 0, 14, skin.soft, skin.ink, ime::beginWeb);
            if (web.recent) {
                if (!web.confirmWriting) {
                    if (web.savedLinks) button(bar, "短期", 0, 13, skin.soft, skin.ink, ime::recentPages);
                    else button(bar, "本机记录", 0, 13, skin.soft, skin.ink, ime::savedSites);
                }
                button(bar, "设置", 0, 13, skin.soft, skin.ink, ime::openMemory);
            }
            else if (web.choice() != null && !web.confirmWriting && !web.query.contains("://") && !WebTools.noSearch(web.query)) {
                button(bar, "换一批", 0, 13, skin.soft, skin.ink, () -> ime.findPages(false));
            }
            pad(bar, 1);
            centre = button(bar, centreLabel(web), 0, 13, skin.selected, skin.accent, ime::openWebCentre);
        }
        ScrollView scroll = new ScrollView(ime);
        LinearLayout list = new LinearLayout(ime);
        list.setOrientation(VERTICAL);
        scroll.addView(list, LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT);
        boolean hasActions = !busy && (web.choice() != null || web.confirmSearch);
        ai.addView(scroll, LayoutParams.MATCH_PARENT, aiBodyHeight - (hasActions ? toolHeight : 0));
        TextView text = replyText(web.status, 13, skin.accent);
        text.setPadding(dp(8), dp(6), dp(8), dp(5));
        list.addView(text);
        if (busy) return;
        if (web.confirmSearch || web.confirmWriting) {
            String message = web.confirmWriting ? web.instruction() : web.query;
            if (web.confirmWriting) {
                if (web.recent) {
                    WebPage item = web.choice();
                    message += "\n\n" + WebTools.name(item) + "\n" + item.url + "\n"
                            + (item.excerpt.isEmpty() ? "仅标题与链接，暂无正文" : item.excerpt);
                }
                message += web.recent ? "\n\n确认后将要求、标题、域名和摘录发给当前 AI。"
                        : "\n\n将使用检索资料回答，必要时读取公开网页。";
            } else if (WebSearch.browser(ime)) {
                message += "\n\n点进目标网页后，点「取网址」带回网页中心。";
            } else if (web.searchScene != null) {
                message += "\n\n点「联网找候选」后，伊布会把公开搜索结果的标题、域名和摘录交给当前 AI，供你核对和选择。";
            } else if (web.answerAfterSearch) {
                message += "\n\n将使用检索资料回答，必要时读取公开网页。";
            }
            TextView info = replyText(message, 15, skin.ink);
            info.setPadding(dp(12), dp(10), dp(12), dp(10));
            info.setBackground(shape(skin.card));
            list.addView(info);
            LinearLayout actions = row(ai, toolHeight);
            if (web.confirmWriting) {
                button(actions, "返回来源", 1, 14, skin.soft, skin.ink, ime::backToPages);
                button(actions, "确认生成", 1, 14, skin.accent, skin.onAccent, () -> ime.writeWebAnswer(true));
            } else if (WebSearch.browser(ime)) {
                button(actions, "打开必应搜索", 1, 14, skin.accent, skin.onAccent, () -> ime.findPages(false));
            } else {
                button(actions, "只找网址", 1, 14, skin.soft, skin.ink, () -> ime.findPages(false));
                button(actions, web.searchScene == null ? "联网回答" : "联网找候选", 1, 14, skin.accent, skin.onAccent, () -> ime.findPages(true));
            }
            return;
        }
        for (int i = 0; i < web.pages.size(); i++) {
            int index = i;
            WebPage p = web.pages.get(i);
            LinearLayout item = new LinearLayout(ime);
            item.setOrientation(VERTICAL);
            item.setPadding(dp(9), dp(7), dp(9), dp(7));
            item.setBackground(shape(i == web.selected ? skin.selected : skin.card));
            int citation = web.citations.indexOf(p.url) + 1;
            String prefix = web.savedLinks ? "" : web.previousOnly ? "之前 · "
                    : web.recent ? (i == 0 ? "刚才 · " : "上一页 · ") : citation > 0 ? "[" + citation + "] " : "";
            TextView title = replyText(prefix + WebTools.name(p), 15, skin.ink);
            title.setTypeface(Typeface.DEFAULT_BOLD);
            title.setMaxLines(2);
            title.setEllipsize(TextUtils.TruncateAt.END);
            if (web.recent) item.addView(title);
            else {
                LinearLayout heading = new LinearLayout(ime);
                heading.setGravity(Gravity.CENTER_VERTICAL);
                CheckBox check = new CheckBox(ime);
                check.setContentDescription("勾选来源 " + WebTools.name(p));
                check.setButtonTintList(android.content.res.ColorStateList.valueOf(skin.accent));
                check.setChecked(web.checked.containsKey(p.url));
                TextView count = centre;
                check.setOnClickListener(v -> {
                    if (!web.check(p, check.isChecked())) {
                        check.setChecked(false);
                        android.widget.Toast.makeText(ime, "最多勾选 " + WebTools.MAX_SELECTED + " 个来源", android.widget.Toast.LENGTH_SHORT).show();
                    }
                    count.setText(centreLabel(web));
                });
                heading.addView(check, dp(42), dp(42));
                heading.addView(title, new LayoutParams(0, LayoutParams.WRAP_CONTENT, 1));
                item.addView(heading);
            }
            TextView url = replyText(p.url, 12, skin.accent);
            url.setMaxLines(2);
            url.setEllipsize(TextUtils.TruncateAt.END);
            item.addView(url);
            if (!p.excerpt.isEmpty()) {
                TextView snippet = replyText(p.excerpt, 13, skin.muted);
                snippet.setMaxLines(2);
                snippet.setEllipsize(TextUtils.TruncateAt.END);
                item.addView(snippet);
            }
            item.setFocusable(true);
            item.setSelected(i == web.selected);
            item.setOnClickListener(v -> {
                ime.selectPage(index);
                for (int k = 1; k < list.getChildCount(); k++) {
                    View child = list.getChildAt(k);
                    child.setSelected(child == v);
                    child.setBackground(shape(child == v ? skin.selected : skin.card));
                }
            });
            LayoutParams box = new LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT);
            box.setMargins(dp(3), 0, dp(3), dp(5));
            list.addView(item, box);
        }
        if (!hasActions) return;
        LinearLayout actions = row(ai, toolHeight);
        button(actions, "复制链接", 1, 13, skin.soft, skin.ink, ime::copyPage);
        button(actions, web.recent ? "帮我推荐" : web.searchScene != null ? "提取候选" : "联网回答", 1, 13,
                skin.soft, skin.ink, () -> ime.writeWebAnswer(false));
        button(actions, "插入网址", 1, 14, skin.accent, skin.onAccent, ime::insertPage);
    }

    private static String centreLabel(WebKeys web) {
        return web.checked.isEmpty() ? "网页中心" : "已选 " + web.checked.size() + " ›";
    }

    private TextView replyText(String value, int size, int color) {
        TextView view = label(value, size, color);
        view.setSingleLine(false);
        view.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
        return view;
    }

    private void showOptions(KeyboardReply reply, int selected) {
        ScrollView scroll = new ScrollView(ime);
        LinearLayout list = new LinearLayout(ime);
        list.setOrientation(VERTICAL);
        scroll.addView(list, LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT);
        ai.addView(scroll, LayoutParams.MATCH_PARENT, aiBodyHeight);
        if (reply.asks()) {
            TextView prompt = replyText(reply.question, 16, skin.ink);
            prompt.setPadding(dp(10), dp(8), dp(10), dp(8));
            list.addView(prompt);
        }
        for (int i = 0; i < reply.options.size(); i++) {
            final int index = i;
            KeyboardReply.Option option = reply.options.get(i);
            LinearLayout card = new LinearLayout(ime);
            card.setOrientation(VERTICAL);
            card.setGravity(Gravity.CENTER_VERTICAL);
            card.setMinimumHeight(dp(48));
            card.setPadding(dp(12), dp(7), dp(12), dp(8));
            LayoutParams box = new LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT);
            box.setMargins(dp(3), dp(3), dp(3), dp(3));
            list.addView(card, box);
            String title = option.caption().isEmpty()
                    ? (reply.creatorNames() ? "账号 " : reply.searchTerms ? "搜索词 " : "选项 ") + (i + 1) : option.caption();
            TextView tag = replyText(title, 13, skin.accent);
            tag.setTypeface(Typeface.DEFAULT_BOLD);
            card.addView(tag);
            card.addView(replyText(option.text, 15, skin.ink));
            GradientDrawable checked = shape(skin.selected);
            checked.setStroke(dp(1), skin.accent);
            StateListDrawable states = new StateListDrawable();
            states.addState(new int[]{android.R.attr.state_pressed}, shape(skin.highlight));
            states.addState(new int[]{android.R.attr.state_selected}, checked);
            states.addState(new int[]{}, shape(skin.card));
            card.setBackground(states);
            card.setFocusable(true);
            card.setSelected(reply.selectable() && selected == i);
            card.setOnClickListener(v -> {
                v.performHapticFeedback(HapticFeedbackConstants.KEYBOARD_TAP);
                ime.chooseReply(reply, index);
                if (reply.selectable()) {
                    // Keep long lists at the current scroll position while changing selection.
                    for (int k = 0; k < list.getChildCount(); k++) list.getChildAt(k).setSelected(k == index);
                }
            });
        }
    }

    private void showImages(LinearLayout line, String draft, KeyboardImages images, AiProfile profile, String error) {
        int count = images.size(), current = images.selected();
        KeyboardImages.Item item = images.get(current);
        Bitmap screenshot = item.bitmap;
        button(line, "取消", 0, 14, skin.soft, skin.ink, ime::closeAi);
        button(line, "编辑", 0, 14, skin.soft, skin.ink, ime::editAi);
        if (count < KeyboardImages.MAX) {
            button(line, "＋相册", 0, 14, skin.soft, skin.ink, ime::chooseImage);
            button(line, "＋截图", 0, 14, skin.soft, skin.ink, ime::addScreenshot);
        } else {
            line.addView(label("已满 " + count + " 张", 13, skin.muted));
        }
        pad(line, 1);
        button(line, "发送图文", 0, 14, skin.accent, skin.onAccent, ime::sendWithScreen)
                .setContentDescription("将指令和 " + count + " 张图片按顺序发送给 AI");
        int inset = dp(getResources().getConfiguration().screenWidthDp < 360 ? 4 : 8);
        for (int i = 0; i < line.getChildCount(); i++) line.getChildAt(i).setPadding(inset, 0, inset, 0);

        int stripHeight = count > 1 ? keyHeight + dp(14) : 0;
        if (count > 1) ai.addView(new KeyboardImageStrip(ime, images, skin, stripHeight), -1, stripHeight);
        LinearLayout content = row(ai, aiBodyHeight - stripHeight);
        int thumbWidth = Math.min(dp(142), getResources().getDisplayMetrics().widthPixels / 3);
        ScrollView preview = new ScrollView(ime);
        preview.setBackground(shape(skin.soft));
        ImageView picture = new ImageView(ime);
        picture.setImageBitmap(screenshot);
        picture.setScaleType(ImageView.ScaleType.FIT_CENTER);
        picture.setAdjustViewBounds(true);
        picture.setContentDescription("放大第 " + (current + 1) + " 张图片");
        preview.addView(picture, LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT);
        preview.setFillViewport(true);
        content.addView(preview, thumbWidth, LayoutParams.MATCH_PARENT);

        LinearLayout details = new LinearLayout(ime);
        details.setOrientation(VERTICAL);
        details.setPadding(dp(10), dp(4), dp(6), dp(4));
        content.addView(details, new LayoutParams(0, LayoutParams.MATCH_PARENT, 1));
        String provider = profile.service == AiProfile.Service.CUSTOM
                ? java.net.URI.create(profile.endpoint).getHost() : profile.service.label;
        TextView recipient = label(provider + " · " + profile.model, 12, skin.accent);
        recipient.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
        recipient.setEllipsize(TextUtils.TruncateAt.END);
        details.addView(recipient);
        String size = screenshot.getWidth() + " × " + screenshot.getHeight();
        details.addView(replyText((current + 1) + " / " + count + (item.gallery ? "   相册" : "   截图")
                + " · " + size, 12, skin.muted));
        LinearLayout body = new LinearLayout(ime);
        body.setOrientation(VERTICAL);
        TextView instruction = replyText(draft, 15, skin.ink);
        PersonaBook.Role role = ime.writingRole(draft);
        if (role != null) body.addView(replyText("人设 · " + role.name, 13, skin.accent));
        instruction.setPadding(0, dp(4), 0, dp(4));
        body.addView(instruction);
        boolean soft = item.soft();
        String hint = count > 1 ? "长按小图排序。核对隐私后按编号发送。" : "点图放大，核对隐私后再发送。";
        if (soft) hint = "这张图可能模糊，点图放大检查。";
        TextView note = replyText(error == null ? hint : error, 12, error == null && !soft ? skin.muted : skin.warning);
        if (error != null) body.addView(note, 0);
        else body.addView(note);
        ScrollView scroll = new ScrollView(ime);
        scroll.addView(body);
        details.addView(scroll, new LayoutParams(LayoutParams.MATCH_PARENT, 0, 1));
        LinearLayout controls = row(details, toolHeight);
        button(controls, "收起", 0, 13, skin.soft, skin.accent, ime::foldImages)
                .setContentDescription("收起预览，保留图片和指令");
        button(controls, count == 1 || ScreenCaptureService.sharing() ? "移除" : "移除第 " + (current + 1) + " 张", 0, 13,
                skin.soft, skin.accent, ime::removeImage).setContentDescription("移除第 " + (current + 1) + " 张");
        if (ScreenCaptureService.sharing()) {
            button(controls, "停止共享", 0, 13, skin.soft, skin.accent, ScreenCaptureService::stopSharing);
        }
        for (int i = 0; i < controls.getChildCount(); i++) controls.getChildAt(i).setPadding(dp(6), 0, dp(6), 0);
        picture.setOnClickListener(v -> {
            boolean enlarge = details.getVisibility() == VISIBLE;
            details.setVisibility(enlarge ? GONE : VISIBLE);
            preview.setLayoutParams(new LayoutParams(enlarge ? LayoutParams.MATCH_PARENT : thumbWidth,
                    LayoutParams.MATCH_PARENT));
            picture.setContentDescription(enlarge ? "收起图片" : "放大图片");
            preview.scrollTo(0, 0);
        });
    }
}
