package ime.eevee.player;

import android.content.Context;
import android.graphics.PixelFormat;
import android.graphics.drawable.GradientDrawable;
import android.hardware.input.InputManager;
import android.os.Build;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.view.WindowManager;
import android.view.WindowManager.LayoutParams;
import android.widget.LinearLayout;
import android.widget.TextView;

import org.json.JSONObject;

/** One pass-through visual layer OR a bounded interactive panel with a native drag/close bar. */
final class Panel {
    private final Context context;
    private final WindowManager wm;
    private final boolean effect;
    private final WorkView work;
    private final View root;
    private final Runnable stop;
    private final LayoutParams params;
    private boolean collapsed, closed;
    private int width, height, startX, startY;
    private float touchX, touchY;
    private TextView minimize;

    Panel(Context context, boolean effect, Runnable stop) {
        this.context = context;
        this.stop = stop;
        this.effect = effect;
        wm = context.getSystemService(WindowManager.class);
        work = new WorkView(context, true, false);
        params = new LayoutParams(-1, -1, LayoutParams.TYPE_APPLICATION_OVERLAY,
                LayoutParams.FLAG_NOT_FOCUSABLE | LayoutParams.FLAG_NOT_TOUCH_MODAL
                        | LayoutParams.FLAG_HARDWARE_ACCELERATED, PixelFormat.TRANSLUCENT);
        params.setTitle(context.getApplicationInfo().loadLabel(context.getPackageManager()) + " · 悬浮");
        if (effect) {
            params.flags |= LayoutParams.FLAG_NOT_TOUCHABLE | LayoutParams.FLAG_LAYOUT_IN_SCREEN;
            params.alpha = Build.VERSION.SDK_INT >= 31
                    ? Math.min(.65f, context.getSystemService(InputManager.class).getMaximumObscuringOpacityForTouch() * .85f)
                    : .65f;
            if (Build.VERSION.SDK_INT >= 30) {
                params.setFitInsetsTypes(0);
                params.layoutInDisplayCutoutMode = LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS;
            }
            root = work;
        } else {
            params.gravity = Gravity.TOP | Gravity.START;
            params.x = dp(18);
            params.y = dp(80);
            params.softInputMode = LayoutParams.SOFT_INPUT_ADJUST_RESIZE;
            width = dp(314);
            height = dp(410);
            LinearLayout box = new LinearLayout(context) {
                @Override public boolean dispatchTouchEvent(MotionEvent event) {
                    // A script focusing its own editor must not steal focus from another app.
                    int action = event.getActionMasked();
                    if (action == MotionEvent.ACTION_OUTSIDE) Panel.this.focus(false);
                    else if (action == MotionEvent.ACTION_DOWN && !collapsed && event.getY() >= dp(44))
                        Panel.this.focus(true);
                    return super.dispatchTouchEvent(event);
                }
            };
            box.setOrientation(LinearLayout.VERTICAL);
            GradientDrawable bg = new GradientDrawable();
            bg.setColor(0xffebeffe);
            bg.setCornerRadius(dp(15));
            box.setBackground(bg);
            box.setClipToOutline(true);
            LinearLayout bar = new LinearLayout(context);
            TextView handle = item("  ⠿  " + context.getApplicationInfo().loadLabel(context.getPackageManager()));
            handle.setGravity(Gravity.CENTER_VERTICAL);
            handle.setSingleLine(true);
            handle.setEllipsize(android.text.TextUtils.TruncateAt.END);
            handle.setOnTouchListener(this::drag);
            bar.addView(handle, new LinearLayout.LayoutParams(0, -1, 1));
            minimize = item("−");
            minimize.setContentDescription("收起");
            minimize.setOnClickListener(v -> collapse());
            bar.addView(minimize, dp(44), -1);
            TextView close = item("×");
            close.setContentDescription("关闭悬浮窗");
            close.setOnClickListener(v -> stop.run());
            bar.addView(close, dp(44), -1);
            box.addView(bar, -1, dp(44));
            box.addView(work, new LinearLayout.LayoutParams(-1, 0, 1));
            work.windowCommands((op, data) -> {
                if ("close".equals(op)) stop.run();
                else if ("bounds".equals(op)) bounds(data);
            });
            root = box;
            dimensions();
        }
    }

    private int dp(int n) { return Math.round(n * context.getResources().getDisplayMetrics().density); }
    private int screenWidth() { return context.getResources().getDisplayMetrics().widthPixels; }
    private int screenHeight() { return context.getResources().getDisplayMetrics().heightPixels; }
    private static int clamp(int v, int low, int high) { return Math.min(high, Math.max(low, v)); }

    private TextView item(String text) {
        TextView item = new TextView(context);
        item.setGravity(Gravity.CENTER);
        item.setTextColor(0xff25375f);
        item.setTextSize(text.length() == 1 ? 24 : 14);
        item.setText(text);
        return item;
    }

    private void dimensions() {
        params.width = clamp(collapsed ? dp(194) : width, dp(158), screenWidth() - dp(12));
        params.height = collapsed ? dp(44) : clamp(height, dp(105), screenHeight() * 3 / 4);
        params.x = clamp(params.x, 0, screenWidth() - params.width);
        params.y = clamp(params.y, 0, Math.max(0, screenHeight() - params.height - dp(22)));
    }

    private void bounds(JSONObject data) {
        if (closed || collapsed) return;
        float density = context.getResources().getDisplayMetrics().density;
        int oldW = params.width, oldH = params.height, oldX = params.x, oldY = params.y;
        if (data.has("width")) width = dp(clamp(data.optInt("width", 314), 158, 560));
        if (data.has("height")) height = dp(clamp(data.optInt("height", 366), 60, 780) + 44);
        dimensions();
        int x = dp(clamp(data.optInt("x", 0), -1600, 1600));
        String anchor = data.optString("anchor");
        if (anchor.equals("right")) params.x = screenWidth() - params.width - x;
        else if (anchor.equals("left") || data.has("x")) params.x = x;
        if (data.has("y")) params.y = dp(clamp(data.optInt("y", 0), -1600, 1600));
        dimensions();
        if (oldW == params.width && oldH == params.height && oldX == params.x && oldY == params.y) return;
        update();
        try {
            work.windowBounds(new JSONObject().put("width", Math.round(params.width / density))
                    .put("height", Math.round(params.height / density) - 44)
                    .put("x", Math.round(params.x / density)).put("y", Math.round(params.y / density)));
        } catch (org.json.JSONException ignored) { }
    }

    private void focus(boolean on) {
        if (closed || !root.isAttachedToWindow() || on == ((params.flags & LayoutParams.FLAG_NOT_FOCUSABLE) == 0)) return;
        if (on) {
            params.flags &= ~LayoutParams.FLAG_NOT_FOCUSABLE;
            params.flags |= LayoutParams.FLAG_WATCH_OUTSIDE_TOUCH;
        } else {
            params.flags |= LayoutParams.FLAG_NOT_FOCUSABLE;
            params.flags &= ~LayoutParams.FLAG_WATCH_OUTSIDE_TOUCH;
        }
        update();
    }

    private boolean drag(View v, MotionEvent e) {
        if (e.getActionMasked() == MotionEvent.ACTION_DOWN) {
            focus(false);
            touchX = e.getRawX(); touchY = e.getRawY();
            startX = params.x; startY = params.y;
        } else if (e.getActionMasked() == MotionEvent.ACTION_MOVE) {
            params.x = startX + Math.round(e.getRawX() - touchX);
            params.y = startY + Math.round(e.getRawY() - touchY);
            resize();
        }
        return true;
    }

    private void collapse() {
        collapsed = !collapsed;
        minimize.setText(collapsed ? "+" : "−");
        minimize.setContentDescription(collapsed ? "展开" : "收起");
        if (collapsed) { focus(false); work.pauseWork(); }
        work.setVisibility(collapsed ? View.GONE : View.VISIBLE);
        resize();
        if (!collapsed) work.resumeWork();
    }

    private void update() {
        if (closed || !root.isAttachedToWindow()) return;
        try { wm.updateViewLayout(root, params); }
        catch (RuntimeException denied) { stop.run(); }
    }

    void resize() { if (!effect) { dimensions(); update(); } }
    void settingsChanged() { work.settingsChanged(); }
    void show() {
        wm.addView(root, params);
        work.resumeWork();
    }

    void close() {
        closed = true;
        work.closeWork();
        try { wm.removeViewImmediate(root); }
        catch (IllegalArgumentException ignored) { /* Permission revoked. */ }
    }
}
