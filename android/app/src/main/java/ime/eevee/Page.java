package ime.eevee;

import android.app.Activity;
import android.app.Dialog;
import android.content.res.ColorStateList;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.graphics.drawable.StateListDrawable;
import android.os.Build;
import android.os.Bundle;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.view.Window;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.view.WindowManager;
import android.view.inputmethod.EditorInfo;
import android.widget.Button;
import android.widget.EditText;
import android.widget.ImageButton;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

abstract class Page extends Activity {
    Skin skin;
    ScreenPrivacy privacy;
    int INK, CLAY, PAPER, SAND, MUTED, CARD, ON_ACCENT, SAGE, WASH, SELECTED, BORDER;
    ScrollView scroll;
    LinearLayout page;

    @SuppressWarnings("deprecation")
    static void fullscreen(Dialog window) {
        Window surface = window.getWindow();
        if (Build.VERSION.SDK_INT >= 28) {
            WindowManager.LayoutParams attrs = surface.getAttributes();
            attrs.layoutInDisplayCutoutMode = Build.VERSION.SDK_INT >= 30
                    ? WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
                    : WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
            surface.setAttributes(attrs);
        }
        window.show();
        surface.setLayout(-1, -1);
        if (Build.VERSION.SDK_INT >= 30) {
            surface.setDecorFitsSystemWindows(false);
            WindowInsetsController bars = surface.getInsetsController();
            if (bars != null) {
                bars.setSystemBarsBehavior(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);
                bars.hide(WindowInsets.Type.systemBars());
            }
        } else {
            surface.getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_FULLSCREEN
                    | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY);
        }
    }

    @Override protected void onCreate(Bundle state) {
        // Apply the platform theme before inflating any controls, dialogs or menus.
        if (Skin.current(this).dark) setTheme(R.style.AppThemeDark);
        super.onCreate(state);
        privacy = new ScreenPrivacy(getWindow());
    }

    void setup() {
        skin = Skin.current(this);
        INK = skin.ink;
        CLAY = SAGE = skin.accent;
        PAPER = skin.paper;
        SAND = skin.soft;
        MUTED = skin.muted;
        CARD = skin.card;
        ON_ACCENT = skin.onAccent;
        WASH = skin.wash;
        SELECTED = skin.selected;
        BORDER = skin.border;

        getWindow().setBackgroundDrawable(new android.graphics.drawable.ColorDrawable(PAPER));
        if (Build.VERSION.SDK_INT < 35) {
            getWindow().setStatusBarColor(PAPER);
            getWindow().setNavigationBarColor(skin.dark || Build.VERSION.SDK_INT >= 27 ? PAPER : INK);
        }
        scroll = new ScrollView(this);
        scroll.setFitsSystemWindows(true);
        scroll.setBackgroundColor(PAPER);
        scroll.setVerticalScrollBarEnabled(false);
        page = column();
        int padding = dp(Math.max(16, (getResources().getConfiguration().screenWidthDp - 680) / 2));
        page.setPadding(padding, dp(10), padding, dp(28));
        page.setFocusableInTouchMode(true);
        scroll.addView(page);
        setContentView(scroll);
    }

    @Override protected void onStart() {
        super.onStart();
        TaskSession.pageVisible(true);
    }

    @Override protected void onStop() {
        TaskSession.pageVisible(false);
        super.onStop();
    }

    @Override protected void onResume() {
        super.onResume();
        if (skin != null && skin != Skin.current(this)) recreate();
    }

    LinearLayout header(String title) {
        LinearLayout bar = row();
        ImageButton back = new ImageButton(this);
        back.setContentDescription("返回");
        back.setImageDrawable(icon(R.drawable.home_back, CLAY, 21));
        back.setPadding(dp(10), dp(10), dp(10), dp(10));
        surface(back, WASH, 13);
        back.setOnClickListener(v -> finish());
        bar.addView(back, dp(44), dp(44));
        flex(bar, text(title, 20, INK, true), 12);
        add(page, bar, 0);
        return bar;
    }

    int dp(int value) { return Math.round(value * getResources().getDisplayMetrics().density); }

    boolean compactLabels() {
        android.content.res.Configuration config = getResources().getConfiguration();
        return config.screenWidthDp < 305 * config.fontScale;
    }

    LinearLayout column() {
        LinearLayout layout = new LinearLayout(this);
        layout.setOrientation(LinearLayout.VERTICAL);
        return layout;
    }

    LinearLayout row() {
        LinearLayout layout = new LinearLayout(this);
        layout.setGravity(Gravity.CENTER_VERTICAL);
        return layout;
    }

    Drawable icon(int drawable, int tint, int sizeDp) {
        Drawable icon = getDrawable(drawable).mutate();
        icon.setTint(tint);
        icon.setBounds(0, 0, dp(sizeDp), dp(sizeDp));
        return icon;
    }

    GradientDrawable round(int color, int radius) {
        GradientDrawable shape = new GradientDrawable();
        shape.setColor(color);
        shape.setCornerRadius(dp(radius));
        return shape;
    }

    void surface(View view, int color, int radius) {
        int tint = color == CLAY ? 0x33FFFFFF : 0x22000000 | (CLAY & 0x00FFFFFF);
        view.setBackground(new RippleDrawable(ColorStateList.valueOf(tint), round(color, radius), null));
    }

    void card(View view) {
        GradientDrawable shape = round(CARD, 14);
        shape.setStroke(dp(1), skin.line);
        int tint = 0x1A000000 | (CLAY & 0x00FFFFFF);
        view.setBackground(new RippleDrawable(ColorStateList.valueOf(tint), shape, null));
    }

    /** Quiet surfaces for the main screens. Use a single surface for related actions. */
    void panel(View view) {
        surface(view, CARD, 20);
        view.setElevation(dp(1));
        if (Build.VERSION.SDK_INT >= 28) {
            view.setOutlineAmbientShadowColor(skin.border);
            view.setOutlineSpotShadowColor(skin.border);
        }
    }

    ImageView badge(int drawable, int color, int fill, int size, int inset) {
        ImageView mark = new ImageView(this);
        mark.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        mark.setImageDrawable(icon(drawable, color, size - inset * 2));
        mark.setPadding(dp(inset), dp(inset), dp(inset), dp(inset));
        mark.setBackground(round(fill, size / 3));
        mark.setLayoutParams(new LinearLayout.LayoutParams(dp(size), dp(size)));
        return mark;
    }

    void shortcut(LinearLayout parent, String name, int drawable, int color, int fill, View.OnClickListener action) {
        if (skin.dark && color != CLAY) {
            color = Skin.tint(color, 42);
            fill = skin.blend(color, 14);
        }
        LinearLayout box = column();
        box.setGravity(Gravity.CENTER_HORIZONTAL);
        box.setPadding(0, dp(8), 0, dp(8));
        surface(box, android.graphics.Color.TRANSPARENT, 16);
        box.addView(badge(drawable, color, fill, 46, 11));
        TextView label = text(name, 13, INK, true);
        label.setGravity(Gravity.CENTER);
        add(box, label, 7);
        box.setOnClickListener(action);
        flex(parent, box, 0);
    }

    void divider(LinearLayout group, int inset) {
        View divider = new View(this);
        divider.setBackgroundColor(skin.blend(INK, 9));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, Math.max(1, dp(1) / 2));
        lp.setMarginStart(dp(inset));
        lp.setMarginEnd(dp(16));
        group.addView(divider, lp);
    }

    void add(LinearLayout parent, View child, int top) {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, -2);
        lp.topMargin = dp(top);
        parent.addView(child, lp);
    }

    void flex(LinearLayout parent, View child, int start) {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, -2, 1f);
        lp.setMarginStart(dp(start));
        parent.addView(child, lp);
    }

    TextView text(String value, int size, int color, boolean bold) {
        TextView item = new TextView(this);
        item.setText(value);
        item.setTextSize(size);
        item.setTextColor(color);
        if (bold) item.setTypeface(Typeface.DEFAULT_BOLD);
        item.setLineSpacing(dp(2), 1);
        return item;
    }

    Button button(String label, int fg, int bg, View.OnClickListener action) {
        Button button = new Button(this);
        button.setText(label);
        button.setAllCaps(false);
        button.setTextSize(14);
        button.setTextColor(fg);
        button.setTypeface(Typeface.DEFAULT_BOLD);
        button.setPadding(dp(10), dp(7), dp(10), dp(7));
        button.setMinWidth(0);
        button.setMinimumWidth(0);
        button.setMinHeight(dp(44));
        button.setMinimumHeight(dp(44));
        button.setStateListAnimator(null);
        surface(button, bg, 11);
        button.setOnClickListener(action);
        return button;
    }

    EditText editor(String hint, int min, int max, boolean code) {
        EditText edit = new EditText(this);
        edit.setTextSize(code ? 14 : 16);
        edit.setTextColor(INK);
        edit.setHintTextColor(MUTED);
        edit.setHint(hint);
        edit.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_MULTI_LINE
                | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        edit.setGravity(Gravity.TOP | Gravity.START);
        edit.setImeOptions(EditorInfo.IME_FLAG_NO_EXTRACT_UI | (code
                ? EditorInfo.IME_FLAG_FORCE_ASCII | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING : 0));
        edit.setMinLines(min);
        edit.setMaxLines(max);
        GradientDrawable idle = round(CARD, 12), focus = round(CARD, 12);
        idle.setStroke(dp(1), skin.line);
        focus.setStroke(dp(2), CLAY);
        StateListDrawable borders = new StateListDrawable();
        borders.addState(new int[]{android.R.attr.state_focused}, focus);
        borders.addState(new int[]{}, idle);
        edit.setBackground(borders);
        edit.setPadding(dp(14), dp(12), dp(14), dp(12));
        if (code) edit.setTypeface(Typeface.MONOSPACE);
        edit.setSaveEnabled(false);
        return edit;
    }
}
