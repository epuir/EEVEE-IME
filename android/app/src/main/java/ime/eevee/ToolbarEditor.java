package ime.eevee;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.widget.GridLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.function.Consumer;

/** A private working copy and local touch stream. Only Done changes the keyboard. */
@android.annotation.SuppressLint("ViewConstructor")
final class ToolbarEditor extends LinearLayout {
    private static final int COLUMNS = KeyboardTool.PINNED;
    private final List<KeyboardTool> tools;
    private final Skin skin;
    private final GridLayout grid;
    private final TextView hint;
    private final GradientDrawable outline;
    private int selected = -1, drag = -1, target = -1;
    private float downX, downY;
    private boolean touching;

    ToolbarEditor(Context context, Skin skin, List<KeyboardTool> original,
                  Consumer<List<KeyboardTool>> save, Runnable cancel) {
        super(context);
        this.skin = skin;
        tools = new ArrayList<>(original);
        setOrientation(VERTICAL);
        setMotionEventSplittingEnabled(false);
        outline = shape(skin.soft);
        outline.setStroke(dp(2), skin.accent);

        LinearLayout head = new LinearLayout(context);
        head.setGravity(Gravity.CENTER_VERTICAL);
        addView(head, new LayoutParams(-1, 0, 1));
        action(head, "取消", false, cancel);
        hint = label();
        hint.setTextColor(skin.muted);
        hint.setAccessibilityLiveRegion(ACCESSIBILITY_LIVE_REGION_POLITE);
        head.addView(hint, new LayoutParams(0, -1, 1));
        action(head, "恢复默认", false, () -> {
            selected = -1;
            tools.clear();
            tools.addAll(KeyboardTool.defaults());
            refresh();
        });
        action(head, "完成", true, () -> save.accept(new ArrayList<>(tools)));

        grid = new GridLayout(context);
        grid.setColumnCount(COLUMNS);
        grid.setRowCount((tools.size() + COLUMNS - 1) / COLUMNS);
        grid.setMotionEventSplittingEnabled(false);
        addView(grid, new LayoutParams(-1, 0, 4.6f));
        for (int i = 0; i < tools.size(); i++) {
            GridLayout.LayoutParams slot = new GridLayout.LayoutParams(
                    GridLayout.spec(i / COLUMNS, GridLayout.FILL, 1f),
                    GridLayout.spec(i % COLUMNS, GridLayout.FILL, 1f));
            slot.width = slot.height = 0;
            int gap = dp(2);
            slot.setMargins(gap, gap, gap, i < COLUMNS ? dp(5) : gap);
            grid.addView(new Tile(i), slot);
        }
        refresh();
    }

    private int dp(int n) { return Math.round(n * getResources().getDisplayMetrics().density); }

    private GradientDrawable shape(int color) {
        GradientDrawable shape = new GradientDrawable();
        shape.setCornerRadius(dp(10));
        shape.setColor(color);
        return shape;
    }

    private TextView label() {
        TextView text = new TextView(getContext());
        text.setGravity(Gravity.CENTER);
        text.setMaxLines(1);
        text.setAutoSizeTextTypeUniformWithConfiguration(10, 13, 1, TypedValue.COMPLEX_UNIT_SP);
        return text;
    }

    private void action(LinearLayout head, String name, boolean primary, Runnable click) {
        TextView button = label();
        button.setText(name);
        button.setTextColor(primary ? skin.onAccent : skin.accent);
        if (primary) {
            button.setBackground(shape(skin.accent));
            button.setTypeface(Typeface.DEFAULT_BOLD);
        }
        button.setFocusable(true);
        button.setOnClickListener(v -> click.run());
        LayoutParams size = new LayoutParams(dp(name.length() > 2 ? 72 : 50), -1);
        size.setMargins(dp(2), dp(3), dp(2), dp(3));
        head.addView(button, size);
    }

    private final class Tile extends LinearLayout {
        private final ImageView icon;
        private final TextView title;

        Tile(int index) {
            super(ToolbarEditor.this.getContext());
            setGravity(Gravity.CENTER);
            setPadding(dp(3), 0, dp(3), 0);
            setFocusable(true);
            icon = new ImageView(getContext());
            addView(icon, dp(18), dp(18));
            title = label();
            title.setPadding(dp(5), 0, 0, 0);
            addView(title, -2, -1);
            setOnClickListener(v -> pick(index));
            setOnLongClickListener(v -> {
                if (!touching) {
                    pick(index);
                    return true;
                }
                selected = -1;
                drag = target = index;
                refresh();
                setTranslationZ(dp(6));
                setAlpha(.92f);
                requestDisallowInterceptTouchEvent(true);
                return true;
            });
        }

        void bind(int index) {
            KeyboardTool tool = tools.get(index);
            boolean pinned = index < COLUMNS, active = index == selected || index == drag;
            int tint = active ? skin.onAccent : pinned ? skin.accent : skin.ink;
            icon.setImageResource(tool.icon);
            icon.setColorFilter(tint);
            title.setText(tool.title);
            title.setTextColor(tint);
            setSelected(active);
            setBackground(shape(active ? skin.accent : pinned ? skin.selected : skin.card));
            setContentDescription((pinned ? "常用" : "更多") + "第 " + (pinned ? index + 1 : index + 1 - COLUMNS)
                    + " 位，" + tool.title + (selected < 0 ? "，长按拖动或点选交换" : "，点击交换"));
        }
    }

    private void pick(int index) {
        if (selected < 0) selected = index;
        else {
            Collections.swap(tools, selected, index);
            selected = -1;
        }
        refresh();
    }

    private void refresh() {
        hint.setText(selected >= 0 ? "再点一项交换" : drag >= 0 ? "松手放置" : "首行常用 · 长按拖动");
        for (int i = 0; i < tools.size(); i++) ((Tile) grid.getChildAt(i)).bind(i);
        invalidate();
    }

    private boolean acrossRows() { return (drag < COLUMNS) != (target < COLUMNS); }

    // Reorder by insertion within a section. Pinning a tool exchanges only the two chosen slots.
    private void move(float x, float y) {
        float localX = x - grid.getLeft(), localY = y - grid.getTop();
        int next = -1;
        if (localX >= 0 && localX < grid.getWidth() && localY >= 0 && localY < grid.getHeight()) {
            int row = (int) (localY * grid.getRowCount() / grid.getHeight());
            next = row * COLUMNS + (int) (localX * COLUMNS / grid.getWidth());
            if (next >= tools.size()) next = -1;
        }
        if (next != target) {
            target = next;
            hint.setText(target < 0 ? "松手取消" : acrossRows() ? "松手交换" : "松手放置");
            for (int i = 0; i < tools.size(); i++) {
                if (i == drag) continue;
                int at = i;
                if (target >= 0) {
                    if (acrossRows()) at = i == target ? drag : i;
                    else if (drag < i && i <= target) at--;
                    else if (target <= i && i < drag) at++;
                }
                View tile = grid.getChildAt(i), dest = grid.getChildAt(at);
                tile.setTranslationX(dest.getLeft() - tile.getLeft());
                tile.setTranslationY(dest.getTop() - tile.getTop());
            }
            invalidate();
        }
        View source = grid.getChildAt(drag);
        source.setTranslationX(x - downX);
        source.setTranslationY(y - downY - dp(9));
    }

    @Override protected void dispatchDraw(Canvas canvas) {
        if (target >= 0) {
            View dest = grid.getChildAt(target);
            outline.setBounds(grid.getLeft() + dest.getLeft(), grid.getTop() + dest.getTop(),
                    grid.getLeft() + dest.getRight(), grid.getTop() + dest.getBottom());
            outline.draw(canvas);
        }
        super.dispatchDraw(canvas);
    }

    @Override public boolean dispatchTouchEvent(MotionEvent event) {
        int action = event.getActionMasked();
        if (action == MotionEvent.ACTION_DOWN) {
            touching = true;
            downX = event.getX();
            downY = event.getY();
        } else if (action != MotionEvent.ACTION_MOVE) touching = false;
        if (drag < 0) return super.dispatchTouchEvent(event);
        if (action == MotionEvent.ACTION_MOVE || action == MotionEvent.ACTION_UP) {
            move(event.getX(), event.getY());
            if (action == MotionEvent.ACTION_MOVE) return true;
            if (target >= 0 && target != drag) {
                if (acrossRows()) Collections.swap(tools, drag, target);
                else tools.add(target, tools.remove(drag));
            }
        }
        MotionEvent cancel = MotionEvent.obtain(event);
        cancel.setAction(MotionEvent.ACTION_CANCEL);
        super.dispatchTouchEvent(cancel);
        cancel.recycle();
        requestDisallowInterceptTouchEvent(false);
        for (int i = 0; i < tools.size(); i++) {
            View tile = grid.getChildAt(i);
            tile.setTranslationX(0);
            tile.setTranslationY(0);
            tile.setTranslationZ(0);
            tile.setAlpha(1);
        }
        drag = target = -1;
        refresh();
        return true;
    }
}
