package ime.eevee;

import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

/** Horizontal scroll until a long press. Dragging stays inside the keyboard, with no system drag payload. */
@android.annotation.SuppressLint("ViewConstructor")
final class KeyboardImageStrip extends HorizontalScrollView {
    private final KeyboardService ime;
    private final LinearLayout row;
    private final int step;
    private int from = -1, to;
    private float origin, finger;
    private final Runnable edgeScroll = this::place;

    KeyboardImageStrip(KeyboardService ime, KeyboardImages images, Skin skin, int height) {
        super(ime);
        this.ime = ime;
        step = height + dp(2);
        setHorizontalScrollBarEnabled(false);
        setOverScrollMode(OVER_SCROLL_NEVER);
        row = new LinearLayout(ime);
        addView(row, LayoutParams.WRAP_CONTENT, LayoutParams.MATCH_PARENT);
        for (int index = 0; index < images.size(); index++) {
            addThumbnail(images.get(index), index, images.selected() == index, skin);
        }
        int center = images.selected() * step + step / 2;
        post(() -> scrollTo(center - getWidth() / 2, 0));
    }

    private int dp(int x) {
        return Math.round(x * getResources().getDisplayMetrics().density);
    }

    private GradientDrawable rounded(int color, int radius) {
        GradientDrawable bg = new GradientDrawable();
        bg.setCornerRadius(dp(radius));
        bg.setColor(color);
        return bg;
    }

    private void addThumbnail(KeyboardImages.Item item, int index, boolean selected, Skin skin) {
        FrameLayout tile = new FrameLayout(ime);
        tile.setSelected(selected);
        tile.setContentDescription("第 " + (index + 1) + " 张" + (item.gallery ? "相册图片" : "截图") + "，长按拖动排序");
        tile.setBackground(rounded(selected ? skin.accent : skin.soft, 9));
        int border = dp(3);
        tile.setPadding(border, border, border, border);
        ImageView thumb = new ImageView(ime);
        thumb.setBackground(rounded(skin.wash, 6));
        thumb.setClipToOutline(true);
        thumb.setImageBitmap(item.bitmap);
        thumb.setScaleType(ImageView.ScaleType.CENTER_CROP);
        tile.addView(thumb, -1, -1);
        TextView number = new TextView(ime);
        number.setText(String.valueOf(index + 1));
        number.setTextSize(12);
        number.setTypeface(Typeface.DEFAULT_BOLD);
        number.setGravity(Gravity.CENTER);
        number.setTextColor(selected ? skin.onAccent : Color.WHITE);
        number.setBackground(rounded(selected ? skin.accent : 0xBB151622, 6));
        number.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
        tile.addView(number, new FrameLayout.LayoutParams(dp(20), dp(20), Gravity.TOP | Gravity.START));
        tile.setOnClickListener(v -> ime.selectImage(index));
        tile.setOnLongClickListener(v -> {
            from = to = index;
            requestDisallowInterceptTouchEvent(true);
            tile.setTranslationZ(dp(5));
            tile.setAlpha(.86f);
            return true;
        });
        LinearLayout.LayoutParams box = new LinearLayout.LayoutParams(step - dp(6), -1);
        box.setMargins(dp(3), dp(3), dp(3), dp(3));
        row.addView(tile, box);
    }

    @Override public boolean dispatchTouchEvent(MotionEvent event) {
        int action = event.getActionMasked();
        if (action == MotionEvent.ACTION_DOWN) origin = event.getX() + getScrollX();
        if (from < 0) return super.dispatchTouchEvent(event);
        if (action == MotionEvent.ACTION_MOVE || action == MotionEvent.ACTION_UP) {
            finger = event.getX();
            place();
            if (action == MotionEvent.ACTION_MOVE) return true;
        }
        // End the original click without also selecting its old index. Commit only on release.
        int source = from;
        from = -1;
        removeCallbacks(edgeScroll);
        MotionEvent cancel = MotionEvent.obtain(event);
        cancel.setAction(MotionEvent.ACTION_CANCEL);
        super.dispatchTouchEvent(cancel);
        cancel.recycle();
        requestDisallowInterceptTouchEvent(false);
        if (action == MotionEvent.ACTION_UP) ime.moveImage(source, to);
        else {
            for (int i = 0; i < row.getChildCount(); i++) row.getChildAt(i).setTranslationX(0);
            row.getChildAt(source).setAlpha(1f);
            row.getChildAt(source).setTranslationZ(0);
        }
        return true;
    }

    private void place() {
        removeCallbacks(edgeScroll);
        if (from < 0) return;
        int dx = finger < step / 2f ? -dp(5) : finger > getWidth() - step / 2f ? dp(5) : 0;
        if (dx != 0 && canScrollHorizontally(dx)) {
            scrollBy(dx, 0);
            postOnAnimation(edgeScroll);
        }
        int last = row.getChildCount() - 1;
        float drag = Math.max(-from * step, Math.min((last - from) * step, finger + getScrollX() - origin));
        to = from + Math.round(drag / step);
        for (int i = 0; i <= last; i++) {
            float shift = i == from ? drag : from < i && i <= to ? -step : to <= i && i < from ? step : 0;
            row.getChildAt(i).setTranslationX(shift);
        }
    }

    @Override protected void onDetachedFromWindow() {
        removeCallbacks(edgeScroll);
        super.onDetachedFromWindow();
    }
}
