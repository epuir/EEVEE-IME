package ime.eevee;

import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Rect;
import android.graphics.drawable.GradientDrawable;
import android.view.Gravity;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;

import ime.eevee.HomeLayout.Widget;

/** Native editing chrome over a hosted widget. RemoteViews keep normal taps outside editing. */
@android.annotation.SuppressLint("ViewConstructor")
final class WidgetFrame extends FrameLayout {
    static final int LEFT = 1, RIGHT = 2, TOP = 4, BOTTOM = 8, OUTSIDE = -1;
    private static final int MINT = 0xff89f6d5;
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Rect box;
    private final LinearLayout bar;
    final View tile;

    WidgetFrame(LauncherGrid grid, View tile, Runnable more, Runnable done) {
        super(grid.getContext());
        this.tile = tile;
        // Use the same physical cell coordinates as LauncherGrid.newSheet().
        setLayoutDirection(LAYOUT_DIRECTION_LTR);
        setWillNotDraw(false);
        LayoutParams lp = (LayoutParams)tile.getLayoutParams();
        box = new Rect(lp.leftMargin, lp.topMargin, lp.leftMargin+lp.width, lp.topMargin+lp.height);
        bar = new LinearLayout(getContext());
        bar.setGravity(Gravity.CENTER);
        bar.setElevation(dp(6));
        GradientDrawable pill = new GradientDrawable();
        pill.setCornerRadius(dp(23));
        pill.setColor(0xf510233a);
        pill.setStroke(dp(1), 0x604dddc1);
        bar.setBackground(pill);
        button("更多", more);
        TextView hint = new TextView(getContext());
        hint.setText("拖动边框调大小");
        hint.setSingleLine();
        hint.setGravity(Gravity.CENTER);
        hint.setTextColor(Color.WHITE);
        hint.setTextSize(13);
        bar.addView(hint, new LinearLayout.LayoutParams(0,-1,1));
        button("完成", done);
        int width = Math.min(dp(256), grid.getWidth()-dp(16)), height = dp(44);
        LayoutParams params = new LayoutParams(width, height, Gravity.TOP | Gravity.START);
        params.leftMargin = Math.max(dp(8), Math.min(grid.getWidth()-width-dp(8), box.centerX()-width/2));
        int above = box.top - dp(12) - height, below = box.bottom + dp(12);
        params.topMargin = above >= 0 ? above : below + height <= grid.getHeight() ? below : box.top + dp(16);
        addView(bar, params);
    }

    private void button(String text, Runnable action) {
        TextView b = new TextView(getContext());
        b.setText(text);
        b.setTextColor(MINT);
        b.setTextSize(15);
        b.setGravity(Gravity.CENTER);
        b.setOnClickListener(v -> action.run());
        bar.addView(b, dp(64), -1);
    }

    boolean inMenu(float x, float y) {
        return x >= bar.getLeft() && x < bar.getRight() && y >= bar.getTop() && y < bar.getBottom();
    }

    int hit(float x, float y) {
        int pad = dp(15);
        if (x < box.left-pad || x > box.right+pad || y < box.top-pad || y > box.bottom+pad) return OUTSIDE;
        int horizontal = Math.min(pad, box.width()/3), vertical = Math.min(pad, box.height()/3);
        int side = x <= box.left+horizontal ? LEFT : x >= box.right-horizontal ? RIGHT : 0;
        return side | (y <= box.top+vertical ? TOP : y >= box.bottom-vertical ? BOTTOM : 0);
    }

    static Widget resize(Widget w, int edges, int dx, int dy, int columns, int rows) {
        int l = w.col, t = w.row, r = l + w.spanX, b = t + w.spanY;
        if ((edges & LEFT) != 0) l = Math.max(0, Math.min(l+dx,r-1));
        if ((edges & RIGHT) != 0) r = Math.min(columns, Math.max(r+dx,l+1));
        if ((edges & TOP) != 0) t = Math.max(0, Math.min(t+dy,b-1));
        if ((edges & BOTTOM) != 0) b = Math.min(rows, Math.max(b+dy,t+1));
        return w.moved(w.page,l,t).resized(r-l,b-t);
    }

    @Override protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        paint.setStyle(Paint.Style.STROKE);
        paint.setColor(0xb0082033);
        paint.setStrokeWidth(dp(4));
        outline(canvas);
        paint.setColor(MINT);
        paint.setStrokeWidth(dp(2));
        outline(canvas);
        paint.setStyle(Paint.Style.FILL);
        for (int i=0; i<3; i++) for (int j=0; j<3; j++) {
            if (i==1 && j==1) continue;
            int inset = dp(5);
            float x = box.centerX() + (i-1)*(box.width()/2f-inset);
            float y = box.centerY() + (j-1)*(box.height()/2f-inset);
            paint.setColor(0xff10293d);
            canvas.drawCircle(x,y,dp(6),paint);
            paint.setColor(MINT);
            canvas.drawCircle(x,y,dp(4),paint);
        }
    }

    private void outline(Canvas canvas) {
        canvas.drawRoundRect(box.left, box.top, box.right, box.bottom, dp(16), dp(16), paint);
    }
    private int dp(int value) { return Math.round(value*getResources().getDisplayMetrics().density); }
}
