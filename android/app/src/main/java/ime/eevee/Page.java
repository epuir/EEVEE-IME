package ime.eevee;

import android.app.Activity;
import android.content.res.ColorStateList;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.graphics.drawable.StateListDrawable;
import android.os.Build;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.view.inputmethod.EditorInfo;
import android.widget.Button;
import android.widget.EditText;
import android.widget.ImageButton;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

abstract class Page extends Activity {
    Skin skin;
    int INK, CLAY, PAPER, SAND, MUTED, WHITE, SAGE, WASH, SELECTED, BORDER;
    ScrollView scroll;
    LinearLayout page;

    void setup() {
        skin = Skin.current(this);
        INK = skin.ink;
        CLAY = SAGE = skin.accent;
        PAPER = skin.paper;
        SAND = skin.soft;
        MUTED = skin.muted;
        WHITE = 0xFFFFFFFF;
        WASH = skin.wash;
        SELECTED = skin.selected;
        BORDER = skin.border;

        if (Build.VERSION.SDK_INT < 35) {
            getWindow().setStatusBarColor(PAPER);
            getWindow().setNavigationBarColor(Build.VERSION.SDK_INT >= 27 ? PAPER : INK);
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
        if (skin != null && skin.id != Skin.current(this).id) recreate();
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
        GradientDrawable shape = round(WHITE, 14);
        shape.setStroke(dp(1), skin.line);
        int tint = 0x1A000000 | (CLAY & 0x00FFFFFF);
        view.setBackground(new RippleDrawable(ColorStateList.valueOf(tint), shape, null));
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
        GradientDrawable idle = round(WHITE, 12), focus = round(WHITE, 12);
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
