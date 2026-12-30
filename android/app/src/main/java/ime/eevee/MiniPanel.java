package ime.eevee;

import android.annotation.SuppressLint;
import android.content.Context;
import android.content.res.ColorStateList;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.graphics.drawable.StateListDrawable;
import android.text.Editable;
import android.text.InputFilter;
import android.text.InputType;
import android.text.TextUtils;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.view.inputmethod.EditorInfo;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.Switch;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.List;
import ime.eevee.MiniSpec.Block;

/** A native view tree shared by the editor, standalone app and compact floating window. */
@SuppressLint("ViewConstructor")
final class MiniPanel extends LinearLayout {
    private final MiniState state;
    private final boolean compact;
    private final Runnable onChanged;
    private final int accent, ink, muted, soft;
    private final List<Runnable> bindings = new ArrayList<>();
    private boolean updating, ticking;
    private int interval;

    MiniPanel(Context context, MiniSpec spec, MiniState state, boolean compact, Runnable onChanged) {
        super(context);
        this.state = state;
        this.compact = compact;
        this.onChanged = onChanged;
        // Templates in ordinary text, captions and buttons can reference live values too.
        if (spec.source.contains("{time}") || spec.source.contains("{date}")) interval = 60_000;
        if (spec.source.contains("{battery}")) interval = 30_000;
        int color = spec.color | 0xff000000;
        soft = Skin.tint(color, 10);
        // Keep text and controls legible even when a model chooses a pastel accent.
        while (Color.luminance(color) > .17f) color = Color.rgb(
                Color.red(color) * 9 / 10, Color.green(color) * 9 / 10, Color.blue(color) * 9 / 10);
        accent = color;
        ink = Color.rgb(23 + Color.red(color) / 5, 28 + Color.green(color) / 5, 35 + Color.blue(color) / 5);
        muted = Skin.tint(ink, 74);
        setOrientation(VERTICAL);
        int pad = dp(compact ? 10 : 16);
        setPadding(pad, pad, pad, pad);
        GradientDrawable surface = shape(Color.WHITE, compact ? 12 : 20);
        surface.setStroke(dp(1), Skin.tint(accent, 15));
        setBackground(surface);

        if (!compact) {
            TextView title = text(21, ink, true);
            title.setText(spec.title);
            append(title, 0);
        }
        if (!TextUtils.isEmpty(spec.subtitle)) {
            TextView subtitle = text(13, muted, false);
            bindings.add(() -> update(subtitle, state.format(spec.subtitle)));
            append(subtitle, 3);
        }
        for (int i = 0; i < spec.blocks.size(); i++) {
            Block b = spec.blocks.get(i);
            int gap = compact ? 7 : 11;
            if (b.type.equals("button") || b.type.equals("metric")) {
                LinearLayout row = new LinearLayout(context);
                row.setGravity(Gravity.CENTER_VERTICAL);
                boolean action = b.type.equals("button");
                flex(row, action ? button(b, true) : metric(b), 0);
                if (i + 1 < spec.blocks.size() && b.type.equals(spec.blocks.get(i + 1).type)) {
                    Block next = spec.blocks.get(++i);
                    flex(row, action ? button(next, false) : metric(next), 8);
                }
                append(row, gap);
            } else {
                View child = switch (b.type) {
                    case "clock", "battery" -> metric(b);
                    case "timer" -> timer(b);
                    case "toggle" -> toggle(b);
                    case "progress" -> progress(b);
                    case "input" -> input(b);
                    case "art" -> art(b);
                    default -> paragraph(b);
                };
                append(child, gap);
            }
            if (b.type.equals("timer") || b.type.equals("clock")) interval = 1000;
            else if (b.type.equals("battery") && (interval == 0 || interval > 30_000)) interval = 30_000;
        }
        refresh();
    }

    private LinearLayout block(int background) {
        LinearLayout box = new LinearLayout(getContext());
        box.setOrientation(VERTICAL);
        if (background != 0) {
            box.setBackground(shape(background, 13));
            int v = dp(compact ? 7 : 11);
            box.setPadding(dp(12), v, dp(12), v);
        }
        return box;
    }

    private void caption(LinearLayout box, Block b) {
        if (TextUtils.isEmpty(b.label)) return;
        TextView title = text(13, muted, true);
        bindings.add(() -> update(title, state.format(b.label)));
        box.addView(title);
    }

    private View paragraph(Block b) {
        LinearLayout box = block(0);
        caption(box, b);
        TextView body = text(compact ? 14 : 15, ink, false);
        bindings.add(() -> update(body, state.display(b)));
        box.addView(body);
        return box;
    }

    private View metric(Block b) {
        LinearLayout box = block(soft);
        caption(box, b);
        TextView main = text(compact ? 20 : 25, accent, true);
        main.setFontFeatureSettings("tnum");
        main.setTextDirection(TEXT_DIRECTION_FIRST_STRONG_LTR);
        bindings.add(() -> update(main, state.display(b)));
        box.addView(main);
        return box;
    }

    private View timer(Block b) {
        LinearLayout box = block(soft);
        caption(box, b);
        TextView clock = text(compact ? 26 : 34, accent, true);
        clock.setFontFeatureSettings("tnum");
        TextView hint = text(12, muted, false);
        box.addView(clock);
        box.addView(hint);
        bindings.add(() -> {
            update(clock, state.display(b));
            update(hint, state.running(b.key) ? "轻点暂停  ·  长按重置" : "轻点开始  ·  长按重置");
        });
        box.setOnClickListener(v -> act(b));
        box.setOnLongClickListener(v -> {
            state.resetTimer(b.key);
            changed();
            return true;
        });
        return box;
    }

    private View progress(Block b) {
        LinearLayout box = block(0);
        LinearLayout row = new LinearLayout(getContext());
        TextView label = text(14, ink, true), current = text(13, muted, false);
        flex(row, label, 0);
        row.addView(current);
        box.addView(row);
        Bar bar = new Bar(getContext());
        LayoutParams p = new LayoutParams(-1, dp(8));
        p.topMargin = dp(5);
        box.addView(bar, p);
        bindings.add(() -> {
            int n = state.number(b.key);
            update(label, state.format(b.label));
            update(current, n + " / " + b.max);
            bar.setValue(n, b.max);
        });
        return box;
    }

    private final class Bar extends View {
        private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private float value;
        Bar(Context context) { super(context); }
        void setValue(int n, int max) {
            float ratio = Math.max(0f, Math.min(1f, n / (float) Math.max(1, max)));
            if (ratio == value) return;
            value = ratio;
            invalidate();
        }
        @Override protected void onDraw(Canvas c) {
            float radius = getHeight() * .5f;
            paint.setColor(soft);
            c.drawRoundRect(0, 0, getWidth(), getHeight(), radius, radius, paint);
            paint.setColor(accent);
            c.drawRoundRect(0, 0, getWidth() * value, getHeight(), radius, radius, paint);
        }
    }

    private Button button(Block b, boolean primary) {
        Button action = new Button(getContext());
        action.setTextColor(primary ? Color.WHITE : accent);
        action.setTextSize(compact ? 14 : 15);
        action.setTypeface(Typeface.DEFAULT_BOLD);
        action.setAllCaps(false);
        action.setMinWidth(0);
        action.setMinimumWidth(0);
        action.setMinHeight(dp(44));
        action.setMinimumHeight(dp(44));
        action.setStateListAnimator(null);
        action.setBackground(new RippleDrawable(ColorStateList.valueOf(primary ? 0x30ffffff : 0x16000000),
                shape(primary ? accent : soft, 12), null));
        action.setPadding(dp(8), dp(7), dp(8), dp(7));
        bindings.add(() -> update(action, state.format(b.label)));
        action.setOnClickListener(v -> act(b));
        return action;
    }

    private View toggle(Block b) {
        Switch control = new Switch(getContext());
        control.setMinHeight(dp(44));
        control.setTextSize(15);
        control.setTextColor(ink);
        control.setSwitchPadding(dp(8));
        int[][] states = {{android.R.attr.state_checked}, {}};
        control.setThumbTintList(new ColorStateList(states, new int[]{accent, Color.WHITE}));
        control.setTrackTintList(new ColorStateList(states,
                new int[]{Skin.tint(accent, 42), 0xffc6cdd7}));
        control.setOnCheckedChangeListener((v, on) -> {
            if (!updating && on != (state.number(b.key) != 0)) act(b);
        });
        bindings.add(() -> {
            update(control, state.format(b.label));
            control.setChecked(state.number(b.key) != 0);
        });
        return control;
    }

    private View input(Block b) {
        LinearLayout box = block(0);
        caption(box, b);
        if (compact) {
            TextView value = text(14, ink, false);
            value.setMaxLines(2);
            value.setEllipsize(TextUtils.TruncateAt.END);
            bindings.add(() -> update(value, state.get(b.key)));
            box.addView(value);
            TextView hint = text(12, muted, false);
            hint.setText("在小应用中编辑");
            box.addView(hint);
            return box;
        }
        EditText input = new EditText(getContext());
        input.setTextSize(16);
        input.setTextColor(ink);
        input.setHintTextColor(muted);
        input.setHint("点此输入");
        input.setSaveEnabled(false);
        input.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_MULTI_LINE);
        input.setImeOptions(EditorInfo.IME_FLAG_NO_EXTRACT_UI | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        input.setMinHeight(dp(48));
        input.setMaxLines(5);
        input.setFilters(new InputFilter[]{new InputFilter.LengthFilter(240)});
        StateListDrawable borders = new StateListDrawable();
        GradientDrawable focus = shape(Color.WHITE, 10);
        focus.setStroke(dp(2), accent);
        borders.addState(new int[]{android.R.attr.state_focused}, focus);
        borders.addState(new int[]{}, shape(soft, 10));
        input.setBackground(borders);
        input.setPadding(dp(12), dp(8), dp(12), dp(8));
        bindings.add(() -> {
            String value = state.get(b.key);
            // Avoid resetting composition, selection or scroll during clock updates.
            if (!TextUtils.equals(input.getText(), value)) {
                input.setText(value);
                input.setSelection(input.length());
            }
        });
        input.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override public void afterTextChanged(Editable s) {
                if (updating) return;
                state.set(b.key, s.toString());
                changed();
            }
        });
        box.addView(input);
        return box;
    }

    private View art(Block b) {
        LinearLayout box = block(0);
        MiniArt scene = new MiniArt(getContext(), b.text, accent);
        String fallback = switch (b.text) {
            case "plant" -> "浇水";
            case "orbit" -> "探索星系";
            default -> "投喂小鱼";
        };
        scene.setOnClickListener(v -> {
            scene.react();
            act(b);
        });
        box.addView(scene, -1, dp(compact ? 90 : 146));
        bindings.add(() -> scene.level(state.number(b.key)));
        TextView hint = text(12, muted, false);
        hint.setPadding(0, dp(4), 0, 0);
        hint.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
        bindings.add(() -> {
            String label = TextUtils.isEmpty(b.label) ? "轻点" + fallback : state.format(b.label);
            update(hint, label);
            if (!TextUtils.equals(scene.getContentDescription(), label)) scene.setContentDescription(label);
        });
        box.addView(hint);
        return box;
    }

    private void act(Block b) {
        state.act(b);
        changed();
    }

    private void changed() {
        refresh();
        if (onChanged != null) onChanged.run();
    }

    void refresh() {
        if (updating) return;
        updating = true;
        try { for (Runnable binding : bindings) binding.run(); }
        finally { updating = false; }
    }

    private final Runnable tick = new Runnable() {
        @Override public void run() {
            if (!ticking) return;
            refresh();
            postDelayed(this, interval - System.currentTimeMillis() % interval);
        }
    };

    @Override public void onVisibilityAggregated(boolean visible) {
        super.onVisibilityAggregated(visible);
        ticking = visible && interval != 0 && isAttachedToWindow();
        removeCallbacks(tick);
        if (ticking) tick.run();
    }

    @Override protected void onDetachedFromWindow() {
        ticking = false;
        removeCallbacks(tick);
        super.onDetachedFromWindow();
    }

    private void append(View view, int gap) {
        LayoutParams p = new LayoutParams(-1, -2);
        if (getChildCount() > 0) p.topMargin = dp(gap);
        addView(view, p);
    }

    private void flex(LinearLayout row, View child, int gap) {
        LayoutParams p = new LayoutParams(0, -2, 1f);
        p.setMarginStart(dp(gap));
        row.addView(child, p);
    }

    private int dp(int n) { return Math.round(n * getResources().getDisplayMetrics().density); }

    private GradientDrawable shape(int color, int radius) {
        GradientDrawable drawable = new GradientDrawable();
        drawable.setColor(color);
        drawable.setCornerRadius(dp(radius));
        return drawable;
    }

    private TextView text(int size, int color, boolean bold) {
        TextView view = new TextView(getContext());
        view.setTextSize(size);
        view.setTextColor(color);
        if (bold) view.setTypeface(Typeface.DEFAULT_BOLD);
        view.setLineSpacing(dp(2), 1);
        return view;
    }

    private static void update(TextView view, String text) {
        if (!TextUtils.equals(view.getText(), text)) view.setText(text);
    }
}
