package ime.eevee;

import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextClock;
import android.widget.TextView;

/** Native preview and recovery controls. A running home program has no dock. */
final class DesktopChrome {
    private static final int MINT = 0xff80f3d0, PALE = 0xffd1e6f0;
    final FrameLayout root, canvas;
    final LauncherGrid grid;
    private final LauncherActivity ui;
    private final TextView rhythm, caption, apply, work;
    private final Badge record;
    private final LinearLayout top, dock;
    private final boolean small;
    private boolean inherited, immersive;

    DesktopChrome(LauncherActivity ui) {
        this.ui = ui;
        small = ui.getResources().getConfiguration().screenHeightDp < 545;
        root = new FrameLayout(ui);
        root.setFitsSystemWindows(true);

        // Do not give the HTML background touch, focus or accessibility ownership of any icon.
        canvas = new FrameLayout(ui) {
            @Override public boolean dispatchTouchEvent(android.view.MotionEvent event) { return false; }
        };
        canvas.setDescendantFocusability(FrameLayout.FOCUS_BLOCK_DESCENDANTS);
        canvas.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS);
        root.addView(canvas, -1, -1);
        LinearLayout column = new LinearLayout(ui);
        column.setOrientation(LinearLayout.VERTICAL);
        root.addView(column, -1, -1);
        top = new LinearLayout(ui);
        top.setGravity(Gravity.CENTER_VERTICAL);
        top.setPadding(dp(21), dp(small ? 2 : 12), dp(17), 0);
        column.addView(top, -1, dp(small ? 60 : 110));
        LinearLayout clockSide = new LinearLayout(ui);
        clockSide.setOrientation(LinearLayout.VERTICAL);
        TextClock clock = clock("HH:mm", small ? 29 : 54, Color.WHITE);
        clock.setTypeface(Typeface.create("sans-serif-light", Typeface.NORMAL));
        clockSide.addView(clock);
        clockSide.addView(clock("M月d日", small ? 11 : 14, PALE));
        top.addView(clockSide, new LinearLayout.LayoutParams(0, -2, 1));
        LinearLayout modes = new LinearLayout(ui);
        modes.setGravity(Gravity.END);
        modes.setOrientation(LinearLayout.VERTICAL);
        LinearLayout chip = new LinearLayout(ui);
        chip.setGravity(Gravity.CENTER_VERTICAL);
        chip.setPadding(dp(8), 0, dp(14), 0);
        chip.setBackground(pill(0xdf11293c, 23, 0x444ffff2));
        chip.setOnClickListener(v -> ui.pickMusic());
        record = new Badge();
        chip.addView(record, dp(32), dp(32));
        rhythm = label("", 14, MINT);
        rhythm.setPadding(dp(5),0,0,0);
        chip.addView(rhythm);
        modes.addView(chip, -2, dp(small ? 34 : 46));
        caption = label("", 12, PALE);
        caption.setGravity(Gravity.END);
        caption.setMaxWidth(dp(161));
        caption.setPadding(0,dp(small ? 1 : 6),dp(6),0);
        modes.addView(caption);
        top.addView(modes);

        grid = new LauncherGrid(ui, ui::gridChanged, ui::iconGesture);
        LinearLayout.LayoutParams body = new LinearLayout.LayoutParams(-1,0,1);
        body.topMargin = dp(small ? 12 : 46);
        column.addView(grid, body);
        // The native two-finger recovery path remains outside the scene.
        View.OnLongClickListener controls = v -> {
            if (!ui.customHold(-1)) ui.blankHold();
            return true;
        };
        grid.setOnLongClickListener(controls);
        column.setOnLongClickListener(controls);
        dock = new LinearLayout(ui);
        dock.setBackground(pill(0xf010233a,22,0x3868bbcf));
        dock.setGravity(Gravity.CENTER_VERTICAL);
        dock.setPadding(dp(14),dp(6),dp(6),dp(6));
        LinearLayout.LayoutParams rail = new LinearLayout.LayoutParams(-1, dp(62));
        rail.setMargins(dp(12),dp(2),dp(12),dp(small ? 4 : 12));
        column.addView(dock, rail);
        work = label("", 14, Color.WHITE);
        work.setTypeface(Typeface.DEFAULT_BOLD);
        work.setGravity(Gravity.CENTER_VERTICAL);
        dock.addView(work, new LinearLayout.LayoutParams(0, -1, 1));
        TextView manage = label("管理", 14, PALE);
        manage.setGravity(Gravity.CENTER);
        manage.setOnClickListener(v -> ui.manage());
        dock.addView(manage, dp(60), -1);
        apply = label("", 14, 0xff12343d);
        apply.setGravity(Gravity.CENTER);
        apply.setTypeface(Typeface.DEFAULT_BOLD);
        apply.setAutoSizeTextTypeUniformWithConfiguration(11, 14, 1, android.util.TypedValue.COMPLEX_UNIT_SP);
        apply.setBackground(pill(MINT, 17, 0));
        apply.setOnClickListener(v -> ui.primary());
        apply.setFilterTouchesWhenObscured(true);
        dock.addView(apply, dp(100), -1);
    }

    void inherited(boolean value) {
        if (inherited == value && root.getBackground() != null) return;
        inherited = value;
        root.setBackground(new GradientDrawable(GradientDrawable.Orientation.TL_BR,
                value ? new int[]{0x15000000,0x08000000,0x18000000}
                      : new int[]{0xdd09363e,0xdf10213d,0xdf192441,0xf10d142b}));
        immersive(immersive);
    }

    void immersive(boolean value) {
        immersive = value;
        value |= inherited;
        if ((top.getVisibility() == View.GONE) == value) return;
        top.setVisibility(value ? View.GONE : View.VISIBLE);
        ((LinearLayout.LayoutParams)grid.getLayoutParams()).topMargin = dp(value ? 0 : small ? 12 : 46);
        grid.requestLayout();
    }

    private TextClock clock(String pattern, int size, int color) {
        TextClock label = new TextClock(ui);
        label.setTextLocale(java.util.Locale.SIMPLIFIED_CHINESE);
        label.setFormat12Hour(pattern);
        label.setFormat24Hour(pattern);
        label.setTextSize(size);
        label.setTextColor(color);
        label.setIncludeFontPadding(false);
        label.setSingleLine(true);
        return label;
    }

    private TextView label(String text, int size, int color) {
        TextView t = new TextView(ui);
        t.setTextSize(size);
        t.setTextColor(color);
        t.setText(text);
        t.setIncludeFontPadding(false);
        t.setSingleLine(true);
        t.setEllipsize(TextUtils.TruncateAt.END);
        return t;
    }

    void update(String title, String state, String primaryText, boolean controls) {
        dock.setVisibility(controls ? View.VISIBLE : View.GONE);
        if (!TextUtils.equals(work.getText(), title)) work.setText(title);
        if (!TextUtils.equals(rhythm.getText(), state)) rhythm.setText(state);
        if (!TextUtils.equals(caption.getText(), title)) caption.setText(title);
        if (!TextUtils.equals(apply.getText(), primaryText)) apply.setText(primaryText);
    }

    void level(float level) {
        float v = .91f + Math.min(1f,Math.max(0,level))*.18f;
        record.setScaleY(v);
        record.setScaleX(v);
    }

    private int dp(int value) { return Math.round(ui.getResources().getDisplayMetrics().density*value); }

    private GradientDrawable pill(int fill, int radius, int stroke) {
        GradientDrawable drawable = new GradientDrawable();
        drawable.setColor(fill);
        drawable.setCornerRadius(dp(radius));
        if (stroke != 0) drawable.setStroke(dp(1),stroke);
        return drawable;
    }

    private final class Badge extends View {
        private final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        Badge() {
            super(ui);
            p.setStrokeCap(Paint.Cap.ROUND);
        }
        @Override protected void onDraw(Canvas c) {
            c.scale(getWidth()/24f, getHeight()/24f);
            p.setStyle(Paint.Style.FILL);
            p.setColor(0xff0b1124); c.drawCircle(12,12,11.8f,p);
            p.setStyle(Paint.Style.STROKE);
            p.setStrokeWidth(.65f); p.setColor(0x80569baf);
            for(int r=6;r<=10;r+=2) c.drawCircle(12,12,r,p);
            p.setColor(MINT); c.drawArc(1,1,23,23,193,85,false,p);
            p.setStyle(Paint.Style.FILL);
            p.setColor(0xffffa47c); c.drawCircle(12,12,4.5f,p);
            p.setColor(0xff091734); c.drawCircle(12,12,1.6f,p);
        }
    }
}
