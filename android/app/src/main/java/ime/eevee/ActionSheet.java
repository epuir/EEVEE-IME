package ime.eevee;

import android.app.Activity;
import android.app.Dialog;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.os.Build;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.Window;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

/** Follow the app palette unless this sheet belongs to the launcher's own canvas. */
class ActionSheet extends Dialog {
    final Activity ui;
    final int accent, contrast, ink, muted, wash, card, warning;
    final LinearLayout body;
    private final LinearLayout header, panel;
    private final ScrollView scroll;
    private final int paper, line;
    private final float density;

    @SuppressWarnings("deprecation")
    ActionSheet(Activity owner) {
        super(owner, android.R.style.Theme_Material_NoActionBar);
        ui = owner;
        density = ui.getResources().getDisplayMetrics().density;
        boolean dark = ui instanceof LauncherActivity;
        Skin skin = Skin.current(ui);
        accent = dark ? 0xff80f3d0 : skin.accent;
        contrast = dark ? 0xff102838 : skin.onAccent;
        ink = dark ? Color.WHITE : skin.ink;
        muted = dark ? 0xffb4c8d9 : skin.muted;
        wash = dark ? 0xff234755 : skin.wash;
        paper = dark ? 0xff0e1b2e : skin.paper;
        card = dark ? 0xff192c42 : skin.card;
        line = dark ? 0xff294058 : skin.line;
        warning = dark ? 0xffffac96 : skin.warning;

        Window window = getWindow();
        window.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        window.setDimAmount(.46f);
        window.addFlags(WindowManager.LayoutParams.FLAG_DIM_BEHIND);
        if (Build.VERSION.SDK_INT >= 30) window.setDecorFitsSystemWindows(false);
        else window.getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION);
        if (Build.VERSION.SDK_INT < 35) {
            window.setNavigationBarColor(Color.TRANSPARENT);
            window.setStatusBarColor(Color.TRANSPARENT);
        }

        FrameLayout root = new FrameLayout(ui);
        root.setOnClickListener(v -> cancel());
        root.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        root.setOnApplyWindowInsetsListener((v, insets) -> {
            int margin = dp(10);
            if (Build.VERSION.SDK_INT >= 30) {
                android.graphics.Insets bars = insets.getInsets(WindowInsets.Type.systemBars()
                        | WindowInsets.Type.displayCutout() | WindowInsets.Type.ime());
                v.setPadding(bars.left + margin, bars.top + margin, bars.right + margin, bars.bottom + margin);
            } else v.setPadding(insets.getSystemWindowInsetLeft() + margin, insets.getSystemWindowInsetTop() + margin,
                    insets.getSystemWindowInsetRight() + margin, insets.getSystemWindowInsetBottom() + margin);
            return insets;
        });
        panel = new LinearLayout(ui) {
            @Override protected void onMeasure(int w, int h) {
                int width = Math.min(MeasureSpec.getSize(w), dp(560));
                super.onMeasure(MeasureSpec.makeMeasureSpec(width, MeasureSpec.EXACTLY), h);
            }
        };
        panel.setClickable(true); // Blank space inside the panel never dismisses it.
        panel.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        panel.setOrientation(LinearLayout.VERTICAL);
        panel.setBackground(round(paper, 25));
        panel.setPadding(dp(16), dp(12), dp(16), dp(14));
        root.addView(panel, new FrameLayout.LayoutParams(-2, -2, Gravity.CENTER_HORIZONTAL | Gravity.BOTTOM));
        header = row();
        panel.addView(header, -1, -2);
        scroll = new ScrollView(ui);
        scroll.setVerticalScrollBarEnabled(false);
        body = column();
        scroll.addView(body, -1, -2);
        panel.addView(scroll, new LinearLayout.LayoutParams(-1, -2, 1));
        setContentView(root);
        window.setLayout(-1, -1);
    }

    @Override public void show() {
        super.show();
        MiniService.protect(this);
    }

    int scrollPosition() { return scroll.getScrollY(); }

    void restorePosition(int position) {
        scroll.post(() -> scroll.scrollTo(0, position));
    }

    void title(String name, String info, boolean back) {
        header.removeAllViews();
        body.removeAllViews();
        if (panel.getChildCount() > 2) panel.removeViewAt(2);
        if (back) header.addView(iconButton(R.drawable.home_back, "返回", this::cancel));
        LinearLayout copy = column();
        copy.setPadding(dp(2), dp(3), 0, dp(8));
        TextView heading = text(name, 20, ink, true);
        heading.setMaxLines(2);
        heading.setEllipsize(TextUtils.TruncateAt.END);
        if (Build.VERSION.SDK_INT >= 28) heading.setAccessibilityHeading(true);
        copy.addView(heading);
        if (!info.isEmpty()) add(copy, text(info, 13, muted, false), 3);
        header.addView(copy, flex(0));
        header.addView(iconButton(android.R.drawable.ic_menu_close_clear_cancel, "关闭", this::dismiss));
        scroll.scrollTo(0, 0);
    }

    void primary(String name, Runnable action) {
        Button key = button(name, true, action);
        key.setTextSize(16);
        key.setMinHeight(dp(50));
        footer(key);
    }

    void footer(View key) {
        // Retain the whole scroll range on short landscape displays.
        add(ui.getResources().getConfiguration().screenHeightDp < 440 ? body : panel, key, 12);
    }

    LinearLayout group() {
        LinearLayout box = column();
        GradientDrawable surface = round(card, 17);
        surface.setStroke(dp(1), line);
        box.setBackground(surface);
        box.setPadding(dp(3), dp(3), dp(3), dp(3));
        add(body, box, 6);
        return box;
    }

    LinearLayout item(LinearLayout group) {
        if (group.getChildCount() > 0) {
            View divider = new View(ui);
            divider.setBackgroundColor(line);
            LinearLayout.LayoutParams layout = new LinearLayout.LayoutParams(-1, 1);
            layout.setMargins(dp(12), 0, dp(12), 0);
            group.addView(divider, layout);
        }
        LinearLayout row = row();
        row.setPadding(0, dp(2), dp(6), dp(2));
        group.addView(row, -1, -2);
        return row;
    }

    LinearLayout link(LinearLayout row, View art, String label, String detail, Runnable action) {
        LinearLayout link = row();
        link.setPadding(dp(9), dp(9), dp(6), dp(9));
        link.setMinimumHeight(dp(50));
        if (art != null) link.addView(art);
        LinearLayout copy = column();
        TextView name = text(label, 15, ink, true);
        name.setMaxLines(2);
        name.setEllipsize(TextUtils.TruncateAt.END);
        copy.addView(name);
        if (!detail.isEmpty()) add(copy, text(detail, 12, muted, false), 2);
        link.addView(copy, flex(art == null ? 0 : 10));
        link.addView(icon(R.drawable.home_next, muted, 15));
        clickable(link, Color.TRANSPARENT, action);
        row.addView(link, flex(0));
        return link;
    }

    void section(String title, String hint) {
        LinearLayout head = row();
        head.setPadding(dp(2), 0, dp(2), 0);
        head.addView(text(title, 15, ink, true));
        TextView secondary = text(hint, 12, muted, false);
        secondary.setGravity(Gravity.END);
        head.addView(secondary, flex(6));
        add(body, head, 15);
    }

    void note(String value) {
        TextView copy = text(value, 12, muted, false);
        copy.setPadding(dp(3), 0, dp(3), 0);
        add(body, copy, 10);
    }

    TextView text(String value, int size, int color, boolean bold) {
        TextView t = new TextView(ui);
        t.setText(value);
        t.setTextSize(size);
        t.setTextColor(color);
        if (bold) t.setTypeface(Typeface.DEFAULT_BOLD);
        return t;
    }

    private ImageView iconButton(int image, String label, Runnable action) {
        ImageView key = icon(image, muted, 44);
        key.setPadding(dp(11), dp(11), dp(11), dp(11));
        key.setContentDescription(label);
        clickable(key, Color.TRANSPARENT, action);
        return key;
    }

    ImageView icon(int image, int color, int size) {
        ImageView mark = new ImageView(ui);
        mark.setImageResource(image);
        mark.setColorFilter(color);
        mark.setLayoutParams(new LinearLayout.LayoutParams(dp(size), dp(size)));
        mark.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        return mark;
    }

    Button button(String name, boolean primary, Runnable action) {
        Button key = new Button(ui, null, android.R.attr.borderlessButtonStyle);
        key.setText(name);
        key.setAllCaps(false);
        key.setTextSize(14);
        key.setTypeface(Typeface.DEFAULT_BOLD);
        key.setTextColor(primary ? contrast : accent);
        key.setMinHeight(dp(44));
        key.setMinimumHeight(dp(44));
        key.setMinWidth(0);
        key.setMinimumWidth(0);
        key.setStateListAnimator(null);
        key.setPadding(dp(11), dp(6), dp(11), dp(6));
        clickable(key, primary ? accent : wash, action);
        return key;
    }

    void clickable(View key, int color, Runnable action) {
        key.setBackground(new RippleDrawable(ColorStateList.valueOf(0x25000000 | ((color == accent ? contrast : accent) & 0xffffff)),
                round(color, 13), round(Color.WHITE, 13)));
        key.setFilterTouchesWhenObscured(true);
        key.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_YES);
        key.setOnClickListener(v -> action.run());
    }

    GradientDrawable round(int color, int radius) {
        GradientDrawable shape = new GradientDrawable();
        shape.setColor(color);
        shape.setCornerRadius(dp(radius));
        return shape;
    }

    LinearLayout row() {
        LinearLayout line = new LinearLayout(ui);
        line.setGravity(Gravity.CENTER_VERTICAL);
        return line;
    }

    private LinearLayout column() {
        LinearLayout line = new LinearLayout(ui);
        line.setOrientation(LinearLayout.VERTICAL);
        return line;
    }

    void add(LinearLayout parent, View child, int top) {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, -2);
        lp.topMargin = dp(top);
        parent.addView(child, lp);
    }

    LinearLayout.LayoutParams flex(int margin) {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, -2, 1);
        lp.setMarginStart(dp(margin));
        return lp;
    }

    int dp(int size) { return Math.round(size * density); }
}
