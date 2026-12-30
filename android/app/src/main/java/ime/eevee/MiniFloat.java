package ime.eevee;

import android.content.Context;
import android.content.Intent;
import android.graphics.Color;
import android.graphics.PixelFormat;
import android.graphics.Point;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.hardware.display.DisplayManager;
import android.os.Build;
import android.text.TextUtils;
import android.view.Display;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewConfiguration;
import android.view.WindowManager;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import static android.view.WindowManager.LayoutParams;

/** A small, touchable window with no full-screen parent and no access to outside gestures. */
final class MiniFloat {
    private final Context app;
    private final String id;
    private final MiniSpec spec;
    private final String code;
    private final int color;
    private final java.util.EnumSet<Signal> allowed = java.util.EnumSet.noneOf(Signal.class);
    private CodeView program;
    private SensorFeed sensors;
    private final Runnable stop;
    private WindowManager windows;
    private LayoutParams params;
    private LinearLayout root;
    private MiniPanel panel;
    private ScrollView content;
    private TextView title, fold;
    private int width, height, x = -1, y = -1;
    private boolean folded;

    MiniFloat(Context context, String id, MiniSpec spec, String code, int mask, Runnable stop) {
        app = context.getApplicationContext();
        this.id = code == null ? id : id.substring(5);
        this.spec = spec;
        this.code = code;
        color = code == null ? spec.color : 0xff203b57;
        for (Signal s : Signal.values())
            if (!s.sensitive() && (mask & (1 << s.ordinal())) != 0 && s.supported(app)) allowed.add(s);
        this.stop = stop;
    }

    // Drag uses physical screen coordinates and delegates taps to title.performClick().
    @android.annotation.SuppressLint({"RtlHardcoded", "ClickableViewAccessibility"})
    @SuppressWarnings("deprecation")
    void show() {
        if (root != null) return;
        Display display = app.getSystemService(DisplayManager.class).getDisplay(Display.DEFAULT_DISPLAY);
        Context ui = Build.VERSION.SDK_INT >= 30
                ? app.createDisplayContext(display).createWindowContext(LayoutParams.TYPE_APPLICATION_OVERLAY, null) : app;
        windows = ui.getSystemService(WindowManager.class);
        root = new LinearLayout(ui);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setClipToOutline(true);
        root.setElevation(dp(6));
        GradientDrawable frame = new GradientDrawable();
        frame.setCornerRadius(dp(18));
        frame.setColor(Skin.tint(color, 12));
        root.setBackground(frame);
        if (Build.VERSION.SDK_INT >= 30) {
            android.view.WindowMetrics metrics = windows.getCurrentWindowMetrics();
            android.graphics.Insets bars = metrics.getWindowInsets().getInsetsIgnoringVisibility(
                    android.view.WindowInsets.Type.systemBars() | android.view.WindowInsets.Type.displayCutout());
            width = metrics.getBounds().width() - bars.left - bars.right;
            height = metrics.getBounds().height() - bars.top - bars.bottom;
        } else {
            Point size = new Point();
            display.getSize(size);
            width = size.x;
            height = size.y - dp(24);
        }
        if (width < dp(160) || height < dp(100)) throw new IllegalStateException("Screen too small");
        if (x < 0) x = width - cardWidth() - dp(10);
        if (y < 0) y = height / 5;
        params = new LayoutParams(cardWidth(), LayoutParams.WRAP_CONTENT, LayoutParams.TYPE_APPLICATION_OVERLAY,
                LayoutParams.FLAG_NOT_FOCUSABLE | LayoutParams.FLAG_NOT_TOUCH_MODAL, PixelFormat.TRANSLUCENT);
        params.setTitle("EEVEE mini component");
        params.gravity = Gravity.TOP | Gravity.LEFT;
        clamp(0);
        LinearLayout bar = new LinearLayout(ui);
        bar.setGravity(Gravity.CENTER_VERTICAL);
        bar.setPadding(dp(12), 0, dp(4), 0);
        String name = code == null ? spec.title : CodeBook.title(code);
        title = label(ui, name, "拖动位置，点按打开「" + name + "」");
        title.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
        title.setTextSize(14);
        // Preserve the title for accessibility and add a visible grip to the actual drag target.
        GradientDrawable handle = new GradientDrawable();
        handle.setColor(Skin.tint(title.getCurrentTextColor(), 50));
        handle.setCornerRadius(dp(2));
        handle.setBounds(0, 0, dp(4), dp(18));
        title.setCompoundDrawablesRelative(handle, null, null, null);
        title.setCompoundDrawablePadding(dp(8));
        title.setOnClickListener(v -> {
            try {
                Intent intent = code == null ? MiniRunActivity.intent(app, id) : CodeRunActivity.intent(app, id);
                app.startActivity(intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
                if (!folded) fold();
            } catch (RuntimeException blocked) {
                Toast.makeText(app, "可在伊布的小应用列表中打开", Toast.LENGTH_SHORT).show();
            }
        });
        title.setOnTouchListener(new Drag());
        bar.addView(title, new LinearLayout.LayoutParams(0, -1, 1));
        fold = label(ui, "", "");
        fold.setOnClickListener(v -> fold());
        bar.addView(fold, dp(42), -1);
        TextView close = label(ui, "×", "关闭悬浮组件");
        close.setOnClickListener(v -> stop.run());
        bar.addView(close, dp(42), -1);
        root.addView(bar, -1, dp(44));
        content = new ScrollView(ui) {
            @Override protected void onMeasure(int w, int h) {
                int max = Math.min(dp(320), height - dp(60));
                super.onMeasure(w, MeasureSpec.makeMeasureSpec(max, MeasureSpec.AT_MOST));
            }
        };
        content.setVerticalScrollBarEnabled(true);
        root.addView(content, -1, -2);
        populate();
        root.addOnLayoutChangeListener((v, left, top, right, bottom, ol, ot, or, ob) -> {
            if (v != root || bottom - top == ob - ot) return;
            if (clamp(bottom - top)) update();
        });
        windows.addView(root, params);
    }

    private TextView label(Context ui, String text, String description) {
        TextView view = new TextView(ui);
        view.setText(text);
        view.setContentDescription(description);
        view.setTextColor(Color.luminance(color) > .26f ? 0xff203045 : color);
        view.setGravity(Gravity.CENTER);
        view.setTypeface(Typeface.DEFAULT_BOLD);
        view.setSingleLine(true);
        view.setEllipsize(TextUtils.TruncateAt.END);
        view.setTextSize(22);
        return view;
    }

    private int dp(int value) { return Math.round(value * root.getResources().getDisplayMetrics().density); }
    private int cardWidth() { return Math.min(width - dp(8), dp(folded ? 188 : 310)); }

    private void populate() {
        fold.setText(folded ? "＋" : "−");
        fold.setContentDescription(folded ? "展开悬浮组件" : "收起悬浮组件");
        if (code != null) {
            content.setVisibility(View.GONE);
            if (folded) detachCode();
            else attachCode();
            return;
        }
        content.setVisibility(folded ? View.GONE : View.VISIBLE);
        if (folded) {
            // Detach rather than just hide animated views and sensor listeners.
            content.removeAllViews();
            panel = null;
        } else {
            MiniState state = MiniStore.state(app, id);
            panel = new MiniPanel(root.getContext(), spec, state, true,
                    () -> MiniStore.saveState(app, id, state));
            content.addView(panel, -1, -2);
        }
    }

    private void attachCode() {
        CodeView view = new CodeView(root.getContext(), error -> {
            Toast.makeText(app, "程序已停止，请在完整页面查看错误", Toast.LENGTH_LONG).show();
            if (root != null) root.post(stop);
        }, value -> CodeBook.save(app, id, value));
        program = view;
        root.addView(view,-1, Math.min(dp(482),height-dp(60)));
        view.load(code, CodeBook.data(app,id));
        if (!allowed.isEmpty()) {
            SensorFrame frame = new SensorFrame();
            class Delivery implements Runnable {
                boolean queued;
                @Override public void run() {
                    queued = false;
                    if (program == view) view.sensors(frame.json());
                }
            }
            Delivery send = new Delivery();
            sensors = new SensorFeed(view, (s,v) -> {
                frame.sample(s,v);
                if (!send.queued) {
                    // Limit delivery independently of the sampling rates of each physical sensor.
                    send.queued = true;
                    view.postDelayed(send, 40);
                }
            });
            sensors.start(allowed);
        }
    }

    private void detachCode() {
        if (sensors != null) sensors.stop();
        sensors = null;
        if (program != null) {
            program.close();
            root.removeView(program);
            program = null;
        }
    }

    private void fold() {
        if (root == null) return;
        folded = !folded;
        int oldWidth = params.width;
        params.width = cardWidth();
        if (x + oldWidth / 2 > width / 2) x += oldWidth - params.width;
        clamp(0);
        populate();
        update();
    }

    void refresh() { if (panel != null) panel.refresh(); }

    private boolean clamp(int measuredHeight) {
        x = Math.max(0, Math.min(x, width - params.width));
        y = Math.max(0, Math.min(y, height - Math.max(measuredHeight, dp(44))));
        boolean changed = params.x != x || params.y != y;
        params.x = x;
        params.y = y;
        return changed;
    }

    private void update() {
        if (root == null || !root.isAttachedToWindow()) return;
        try { windows.updateViewLayout(root, params); }
        catch (RuntimeException denied) { stop.run(); }
    }

    void hide() {
        if (root == null) return;
        detachCode();
        LinearLayout old = root;
        root = null;
        panel = null;
        title = fold = null;
        content = null;
        try { windows.removeViewImmediate(old); }
        catch (RuntimeException detached) { /* Permission may already have been revoked. */ }
        windows = null;
    }

    private final class Drag implements View.OnTouchListener {
        private final int slop = ViewConfiguration.get(root.getContext()).getScaledTouchSlop();
        private int startX, startY;
        private float downX, downY;
        private boolean dragging;

        @Override public boolean onTouch(View view, MotionEvent event) {
            if (root == null || view != title) return false;
            float dx = event.getRawX() - downX;
            float dy = event.getRawY() - downY;
            switch (event.getActionMasked()) {
                case MotionEvent.ACTION_DOWN -> {
                    dragging = false;
                    startX = x;
                    startY = y;
                    downX = event.getRawX();
                    downY = event.getRawY();
                }
                case MotionEvent.ACTION_MOVE -> {
                    if (Math.hypot(dx, dy) > slop) dragging = true;
                    if (dragging) {
                        x = startX + Math.round(dx);
                        y = startY + Math.round(dy);
                        if (clamp(root.getHeight())) update();
                    }
                }
                case MotionEvent.ACTION_UP -> { if (!dragging) view.performClick(); }
                case MotionEvent.ACTION_CANCEL -> dragging = false;
            }
            return true;
        }
    }
}
