package ime.eevee;

import android.app.Activity;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.content.res.ColorStateList;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.view.inputmethod.EditorInfo;

abstract class Page extends Activity {
    static final int PAPER = 0xFFFFF8EF, WHITE = 0xFFFFFFFF, INK = 0xFF382922,
            MUTED = 0xFF705D51, CLAY = 0xFFA54D28, SAGE = 0xFF41634E, SAND = 0xFFF3E9DE;
    ScrollView scroll;
    LinearLayout page;

    void setup() {
        scroll = new ScrollView(this);
        scroll.setFitsSystemWindows(true);
        scroll.setBackgroundColor(PAPER);
        page = column();
        page.setPadding(dp(20), dp(12), dp(20), dp(32));
        page.setFocusableInTouchMode(true);
        scroll.addView(page);
        setContentView(scroll);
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

    GradientDrawable round(int color, int radius) {
        GradientDrawable shape = new GradientDrawable();
        shape.setColor(color);
        shape.setCornerRadius(dp(radius));
        return shape;
    }

    void surface(View v, int color, int radius) {
        v.setBackground(new RippleDrawable(ColorStateList.valueOf(0x305A3D2A), round(color, radius), null));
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
        button.setTextSize(15);
        button.setTextColor(fg);
        button.setTypeface(Typeface.DEFAULT_BOLD);
        button.setPadding(dp(10), dp(8), dp(10), dp(8));
        button.setMinWidth(0);
        button.setMinimumWidth(0);
        button.setMinHeight(dp(48));
        button.setStateListAnimator(null);
        surface(button, bg, 14);
        button.setOnClickListener(action);
        return button;
    }

    EditText editor(String hint, int min, int max, boolean code) {
        EditText edit = new EditText(this);
        edit.setTextSize(16);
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
        edit.setBackground(round(WHITE, 15));
        edit.setPadding(dp(16), dp(14), dp(16), dp(14));
        if (code) edit.setTypeface(Typeface.MONOSPACE);
        edit.setSaveEnabled(false);
        return edit;
    }
}
