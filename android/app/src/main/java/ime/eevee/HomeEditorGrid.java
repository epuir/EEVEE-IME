package ime.eevee;

import android.view.View;
import android.view.ViewGroup;

/** A fixed-track preview. A multi-cell widget is a single accessible target. */
@android.annotation.SuppressLint("ViewConstructor")
final class HomeEditorGrid extends ViewGroup {
    private final int columns, rows, rowHeight, gap;

    HomeEditorGrid(Page ui, int columns, int rows, int rowHeightDp) {
        super(ui);
        this.columns = columns;
        this.rows = rows;
        rowHeight = ui.dp(rowHeightDp);
        gap = ui.dp(2);
    }

    private static final class Slot extends LayoutParams {
        final int x, y, w, h;

        Slot(int x, int y, int w, int h) {
            super(0, 0);
            this.x = x;
            this.y = y;
            this.w = w;
            this.h = h;
        }
    }

    void place(View v, int x, int y, int w, int h) {
        addView(v, new Slot(x, y, w, h));
    }

    @Override protected void onMeasure(int widthSpec, int heightSpec) {
        int width = MeasureSpec.getSize(widthSpec);
        setMeasuredDimension(width, resolveSize(rows * rowHeight, heightSpec));
        for (int i = 0; i < getChildCount(); i++) {
            View child = getChildAt(i);
            Slot s = (Slot) child.getLayoutParams();
            int w = (s.x + s.w) * width / columns - s.x * width / columns - 2 * gap;
            child.measure(MeasureSpec.makeMeasureSpec(Math.max(0, w), MeasureSpec.EXACTLY),
                    MeasureSpec.makeMeasureSpec(s.h * rowHeight - 2 * gap, MeasureSpec.EXACTLY));
        }
    }

    @Override protected void onLayout(boolean changed, int left, int top, int right, int bottom) {
        for (int i = 0; i < getChildCount(); i++) {
            View child = getChildAt(i);
            Slot s = (Slot) child.getLayoutParams();
            int x = s.x * (right - left) / columns + gap;
            int y = s.y * rowHeight + gap;
            child.layout(x, y, x + child.getMeasuredWidth(), y + child.getMeasuredHeight());
        }
    }
}
