package ime.eevee;

import android.app.Dialog;
import android.content.Context;
import android.content.pm.PackageManager;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.os.Build;
import android.os.Bundle;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.Window;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.CheckedTextView;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ListAdapter;
import android.widget.ListView;
import android.widget.ScrollView;
import android.widget.TextView;

import java.util.HashMap;
import java.util.Map;

/** App-owned prompts only. Android permissions and system pickers remain system UI. */
final class Prompt extends Dialog {
    static final class Builder {
        private final Prompt dialog;

        Builder(Context context) { dialog = new Prompt(context, Skin.panel(context)); }

        Builder setTitle(CharSequence title) { dialog.setTitle(title); return this; }
        Builder setMessage(CharSequence message) { dialog.setMessage(message); return this; }
        Builder setView(View view) { dialog.content = view; return this; }
        Builder setCustomTitle(View title) { dialog.header = title; return this; }
        Builder setOnCancelListener(OnCancelListener listener) { dialog.setOnCancelListener(listener); return this; }
        Builder setOnDismissListener(OnDismissListener listener) { dialog.setOnDismissListener(listener); return this; }

        Builder setPositiveButton(CharSequence text, OnClickListener listener) {
            dialog.setButton(BUTTON_POSITIVE, text, listener);
            return this;
        }

        Builder setNegativeButton(CharSequence text, OnClickListener listener) {
            dialog.setButton(BUTTON_NEGATIVE, text, listener);
            return this;
        }

        Builder setNeutralButton(CharSequence text, OnClickListener listener) {
            dialog.setButton(BUTTON_NEUTRAL, text, listener);
            return this;
        }

        Builder setItems(CharSequence[] items, OnClickListener listener) {
            return setAdapter(dialog.rows(items, ListView.CHOICE_MODE_NONE), listener);
        }

        Builder setAdapter(ListAdapter adapter, OnClickListener listener) {
            ListView list = dialog.list(adapter, ListView.CHOICE_MODE_NONE);
            list.setOnItemClickListener((parent, row, index, id) -> dialog.accept(listener, index));
            return this;
        }

        Builder setSingleChoiceItems(CharSequence[] items, int selected, OnClickListener listener) {
            int mode = ListView.CHOICE_MODE_SINGLE;
            ListView list = dialog.list(dialog.rows(items, mode), mode);
            if (selected >= 0 && selected < items.length) {
                list.setItemChecked(selected, true);
                list.setSelection(selected);
            }
            list.setOnItemClickListener((parent, row, index, id) -> {
                if (listener != null) listener.onClick(dialog, index);
            });
            return this;
        }

        Builder setMultiChoiceItems(CharSequence[] items, boolean[] checked, OnMultiChoiceClickListener listener) {
            int mode = ListView.CHOICE_MODE_MULTIPLE;
            ListView list = dialog.list(dialog.rows(items, mode), mode);
            if (checked != null) {
                for (int i = 0; i < Math.min(checked.length, items.length); i++)
                    if (checked[i]) list.setItemChecked(i, true);
            }
            list.setOnItemClickListener((parent, row, index, id) -> {
                boolean on = list.isItemChecked(index);
                if (checked != null && index < checked.length) checked[index] = on;
                if (listener != null) listener.onClick(dialog, index, on);
            });
            return this;
        }

        Builder application(LocalOpen.App app, CharSequence source) {
            dialog.setTitle("允许" + source + "打开此应用吗？");
            dialog.content = dialog.appCard(app);
            return this;
        }

        Prompt create() { return dialog; }
        Prompt show() { dialog.show(); return dialog; }
    }

    private final Skin skin;
    private final TextView title, message;
    private final Map<Integer, Button> buttons = new HashMap<>();
    private View header, content;
    private ListView list;

    private Prompt(Context context, Skin palette) {
        super(context, palette.dark ? android.R.style.Theme_Material_Dialog_NoActionBar
                : android.R.style.Theme_Material_Light_Dialog_NoActionBar);
        skin = palette;
        Window w = getWindow();
        w.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        w.setDimAmount(.46f);
        setCanceledOnTouchOutside(true);

        title = text("", 20, skin.ink, true);
        title.setMaxLines(2);
        title.setEllipsize(TextUtils.TruncateAt.END);
        if (Build.VERSION.SDK_INT >= 28) title.setAccessibilityHeading(true);
        header = title;
        message = text("", 15, skin.muted, false);
        message.setId(android.R.id.message);
        message.setLineSpacing(dp(3), 1);
        message.setVisibility(View.GONE);
    }

    @Override public void setTitle(CharSequence label) {
        super.setTitle(label);
        if (title != null) title.setText(label);
    }

    void setMessage(CharSequence label) {
        message.setText(label);
        message.setVisibility(TextUtils.isEmpty(label) ? View.GONE : View.VISIBLE);
    }

    Button getButton(int which) { return buttons.get(which); }
    ListView getListView() { return list; }

    private int dp(int n) { return Math.round(n * getContext().getResources().getDisplayMetrics().density); }

    private LinearLayout column() {
        LinearLayout layout = new LinearLayout(getContext());
        layout.setOrientation(LinearLayout.VERTICAL);
        return layout;
    }

    private TextView text(CharSequence label, int sp, int color, boolean bold) {
        TextView field = new TextView(getContext());
        field.setTextSize(sp);
        field.setTextColor(color);
        field.setText(label);
        if (bold) field.setTypeface(Typeface.DEFAULT_BOLD);
        return field;
    }

    private GradientDrawable round(int color, int radius) {
        GradientDrawable fill = new GradientDrawable();
        fill.setColor(color);
        fill.setCornerRadius(dp(radius));
        return fill;
    }

    // Use the actual launch component. User-supplied artwork may differ from the app it represents.
    private View appCard(LocalOpen.App app) {
        LinearLayout row = new LinearLayout(getContext());
        row.setBackground(round(skin.card, 17));
        row.setPadding(dp(14), dp(14), dp(14), dp(14));
        row.setGravity(Gravity.CENTER_VERTICAL);
        ImageView icon = new ImageView(getContext());
        icon.setBackground(round(Color.TRANSPARENT, 11));
        icon.setClipToOutline(true);
        PackageManager pm = getContext().getPackageManager();
        try { icon.setImageDrawable(pm.getActivityIcon(app.component)); }
        catch (PackageManager.NameNotFoundException | RuntimeException unavailable) {
            icon.setImageDrawable(pm.getDefaultActivityIcon());
        }
        row.addView(icon, dp(46), dp(46));
        LinearLayout names = column();
        names.setPaddingRelative(dp(12), 0, 0, 0);
        TextView name = text(app.label, 17, skin.ink, true);
        name.setSingleLine();
        name.setEllipsize(TextUtils.TruncateAt.END);
        names.addView(name);
        TextView pkg = text(app.component.getPackageName(), 13, skin.muted, false);
        pkg.setTextDirection(View.TEXT_DIRECTION_LTR);
        pkg.setPadding(0, dp(3), 0, 0);
        names.addView(pkg);
        row.addView(names, new LinearLayout.LayoutParams(0, -2, 1));
        return row;
    }

    private void accept(OnClickListener listener, int which) {
        if (!isShowing()) return;
        if (listener != null) listener.onClick(this, which);
        dismiss();
    }

    void setButton(int which, CharSequence label, OnClickListener listener) {
        if (TextUtils.isEmpty(label)) { buttons.remove(which); return; }
        boolean primary = which == BUTTON_POSITIVE;
        boolean neutral = which == BUTTON_NEUTRAL;
        Button key = new Button(getContext(), null, 0);
        key.setId(primary ? android.R.id.button1 : neutral ? android.R.id.button3 : android.R.id.button2);
        key.setAllCaps(false);
        key.setTextSize(15);
        key.setGravity(Gravity.CENTER);
        key.setTypeface(Typeface.DEFAULT_BOLD);
        key.setText(label);
        key.setMinHeight(dp(48));
        key.setPadding(dp(8), dp(9), dp(8), dp(9));
        key.setTextColor(new ColorStateList(new int[][]{{android.R.attr.state_enabled}, {}},
                new int[]{primary ? skin.onAccent : neutral ? skin.accent : skin.ink, skin.muted}));
        GradientDrawable fill = round(Color.TRANSPARENT, 15);
        fill.setColor(new ColorStateList(new int[][]{{android.R.attr.state_enabled}, {}},
                new int[]{primary ? skin.accent : neutral ? Color.TRANSPARENT : skin.soft, skin.wash}));
        key.setBackground(new RippleDrawable(ColorStateList.valueOf(0x26000000), fill, round(Color.WHITE, 15)));
        key.setOnClickListener(v -> accept(listener, which));
        buttons.put(which, key);
    }

    private ListView list(ListAdapter adapter, int mode) {
        list = new ListView(getContext());
        list.setChoiceMode(mode);
        list.setDivider(new ColorDrawable(skin.line));
        list.setDividerHeight(1);
        list.setBackground(round(skin.card, 16));
        list.setClipToOutline(true);
        list.setAdapter(adapter);
        return list;
    }

    private ListAdapter rows(CharSequence[] items, int mode) {
        return new ArrayAdapter<CharSequence>(getContext(), 0, items) {
            @Override public View getView(int index, View recycled, ViewGroup parent) {
                CheckedTextView row = (CheckedTextView) recycled;
                if (row == null) {
                    row = new CheckedTextView(getContext());
                    row.setId(android.R.id.text1);
                    row.setGravity(Gravity.CENTER_VERTICAL);
                    row.setMinHeight(dp(52));
                    row.setTextSize(15);
                    row.setPadding(dp(15), dp(11), dp(15), dp(11));
                    row.setTextColor(skin.ink);
                    row.setCompoundDrawablePadding(dp(10));
                    if (mode == ListView.CHOICE_MODE_NONE) {
                        Drawable arrow = getContext().getDrawable(R.drawable.home_next).mutate();
                        arrow.setTint(skin.muted);
                        arrow.setBounds(0, 0, dp(15), dp(15));
                        row.setCompoundDrawablesRelative(null, null, arrow, null);
                    } else {
                        int type = mode == ListView.CHOICE_MODE_SINGLE
                                ? android.R.attr.listChoiceIndicatorSingle : android.R.attr.listChoiceIndicatorMultiple;
                        android.content.res.TypedArray values = getContext().obtainStyledAttributes(new int[]{type});
                        row.setCheckMarkDrawable(values.getDrawable(0));
                        values.recycle();
                        row.setCheckMarkTintList(new ColorStateList(new int[][]{{android.R.attr.state_checked}, {}},
                                new int[]{skin.accent, skin.muted}));
                    }
                }
                row.setText(getItem(index));
                return row;
            }
        };
    }

    /** Buttons share a row whenever their actual labels fit, including at large font sizes. */
    private View actions() {
        LinearLayout bar = new LinearLayout(getContext()) {
            @Override protected void onMeasure(int w, int h) {
                int n = getChildCount();
                int room = MeasureSpec.getSize(w) - (n - 1) * dp(8);
                int need = 0;
                for (int i = 0; i < n; i++) {
                    Button key = (Button) getChildAt(i);
                    key.measure(MeasureSpec.UNSPECIFIED, MeasureSpec.UNSPECIFIED);
                    need = Math.max(need, key.getMeasuredWidth());
                }
                boolean stack = n > 1 && room < need * n && MeasureSpec.getSize(h) > dp(280);
                setOrientation(stack ? VERTICAL : HORIZONTAL);
                for (int i = 0; i < n; i++) {
                    LayoutParams lp = (LayoutParams) getChildAt(i).getLayoutParams();
                    lp.width = stack ? -1 : 0;
                    lp.weight = stack ? 0 : 1;
                    int gap = !stack && i > 0 ? dp(8) : 0;
                    boolean rtl = getLayoutDirection() == LAYOUT_DIRECTION_RTL;
                    lp.setMargins(rtl ? 0 : gap, stack && i > 0 ? dp(6) : 0, rtl ? gap : 0, 0);
                }
                super.onMeasure(w, h);
            }
        };
        bar.setGravity(Gravity.CENTER_VERTICAL);
        for (int which : new int[]{BUTTON_NEUTRAL, BUTTON_NEGATIVE, BUTTON_POSITIVE}) {
            Button button = buttons.get(which);
            if (button != null) bar.addView(button, -2, -2);
        }
        return bar;
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        boolean picker = list != null;
        boolean padded = content instanceof ScrollView scroll && (scroll.getPaddingLeft() >= dp(12)
                || scroll.getChildCount() > 0 && scroll.getChildAt(0).getPaddingLeft() >= dp(12));
        // Let Android size a floating window around the keyboard. Keep the body scrollable
        // while the heading and buttons stay reachable on short displays.
        FrameLayout outside = new FrameLayout(getContext());
        outside.setPadding(dp(16), dp(10), dp(16), dp(10));
        outside.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        outside.setOnClickListener(v -> cancel());
        LinearLayout panel = new LinearLayout(getContext()) {
            @Override protected void onMeasure(int w, int h) {
                int width = Math.min(MeasureSpec.getSize(w), dp(picker || content != null ? 520 : 440));
                super.onMeasure(MeasureSpec.makeMeasureSpec(width, MeasureSpec.EXACTLY), h);
            }
        };
        panel.setOrientation(LinearLayout.VERTICAL);
        panel.setClickable(true);
        panel.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        GradientDrawable background = round(skin.paper, 25);
        background.setStroke(1, skin.line);
        panel.setBackground(background);
        panel.setClipToOutline(true);
        panel.setPadding(0, dp(18), 0, dp(16));
        outside.addView(panel, new FrameLayout.LayoutParams(-2, -2, Gravity.CENTER));
        if (header != title || title.length() > 0) {
            panel.addView(header, margins(20, 0));
        }
        View body;
        if (picker) {
            body = list;
        } else if (content instanceof ScrollView || (content != null && content.getLayoutParams() != null
                && content.getLayoutParams().height > 0)) {
            body = content;
        } else {
            ScrollView scroller = new ScrollView(getContext());
            LinearLayout group = column();
            group.addView(message, -1, -2);
            if (content != null) group.addView(content, margins(0, message.length() > 0 ? 14 : 0));
            scroller.addView(group, -1, -2);
            body = scroller;
        }
        if (body == content || picker) panel.addView(message, margins(20, 6));
        LinearLayout.LayoutParams fit = margins(picker ? 14 : padded ? 0 : content == null ? 20 : 16,
                header == title && title.length() == 0 ? 0 : (message.length() > 0 && !picker ? 6 : 13));
        fit.weight = 1;
        panel.addView(body, fit);
        if (!buttons.isEmpty()) panel.addView(actions(), margins(16, 16));
        if (picker) getWindow().setGravity(Gravity.BOTTOM);
        setContentView(outside);
        ScreenPrivacy privacy = new ScreenPrivacy(getWindow());
        privacy.watch(title, message);
        if (content != null) privacy.watchContent(content);
        // Installing the floating decor resets Window layout parameters.
        getWindow().setLayout(-1, -2);
    }

    private LinearLayout.LayoutParams margins(int sides, int top) {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, -2);
        lp.setMargins(dp(sides), dp(top), dp(sides), 0);
        return lp;
    }
}
