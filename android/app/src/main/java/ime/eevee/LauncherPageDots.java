package ime.eevee;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.view.View;
import android.widget.LinearLayout;

import java.util.function.IntConsumer;

/** One moving selection, with separate native targets for taps and accessibility. */
@android.annotation.SuppressLint("ViewConstructor")
final class LauncherPageDots extends LinearLayout {
    private static final int LIMIT = 7;
    private final Paint dot = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint current = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final float unit;
    private final int pitch;
    private final IntConsumer jump;
    private int count, selected, target;
    private boolean custom;
    private float position;

    LauncherPageDots(Context context, IntConsumer jump) {
        super(context);
        this.jump = jump;
        unit = getResources().getDisplayMetrics().density;
        pitch = Math.round(15 * unit);
        setLayoutDirection(LAYOUT_DIRECTION_LTR); // Same direction as the page sheets.
        setWillNotDraw(false);
        current.setColor(0xffffffff);
        current.setShadowLayer(unit, 0, .4f * unit, 0x55121c30);
    }

    private static float start(float page, int count) {
        return Math.max(0, Math.min(page - LIMIT / 2, count - LIMIT));
    }

    void bind(int pages, int page) {
        count = pages;
        selected = target = page;
        position = page;
        int slots = count <= 1 ? 0 : Math.min(count, LIMIT);
        if (slots != getChildCount()) {
            removeAllViews();
            for (int i = 0; i < slots; i++) {
                View target = new View(getContext());
                target.setOnClickListener(v -> jump.accept((Integer)v.getTag()));
                // Expand the two outer hit areas without spreading the artwork.
                int width = pitch + (i == 0 || i == slots - 1 ? Math.round(12 * unit) : 0);
                addView(target, new LayoutParams(width, -1));
            }
        }
        int first = (int)start(page, count);
        for (int i = 0; i < slots; i++) {
            View target = getChildAt(i);
            int index = first + i;
            target.setTag(index);
            target.setContentDescription("第 " + (index + 1) + " 页，共 " + count + " 页");
            target.setSelected(index == page);
        }
        invalidate();
    }

    void follow(Object incoming, float fraction) {
        if (count <= 1) return;
        target = fraction != 0 && incoming instanceof Integer to && to >= 0 && to < count ? to : selected;
        float next = selected + (target - selected) * Math.min(1, Math.abs(fraction));
        if (next == position) return;
        position = next;
        invalidate();
    }

    void custom(boolean value) {
        if (custom == value) return;
        custom = value;
        invalidate(); // Keep the real tap targets and accessibility nodes in place.
    }

    // Only previews may use synthetic progress. No new sheets, gestures or saved layout.
    void appendFrame(StringBuilder out, int left, int top, int width, int height, double time, boolean preview) {
        appendFrame(out,left,top,width,height,time,preview,Float.NaN);
    }

    void appendFrame(StringBuilder out, int left, int top, int width, int height, double time, boolean preview, float swipe) {
        boolean demo = count <= 1 && preview;
        if ((!demo && count <= 1) || width <= 0 || height <= 0) return;
        int pages = count, from = selected, to = target;
        float pos = position;
        if (demo && Float.isFinite(swipe)) {
            // When previewing both callbacks, follow the user's swipe instead of a timer.
            pages = 3;
            from = 1;
            to = from + (int)Math.signum(swipe);
            pos = from + swipe;
        } else if (demo) {
            pages = 3;
            double phase = time / 1.45 % 4;
            int leg = (int)phase;
            from = leg < 2 ? leg : 4-leg;
            to = from + (leg < 2 ? 1 : -1);
            float t = (float)Math.max(0, Math.min(1, (phase-leg-.32)/.65));
            pos = from + (to-from)*t*t*(3-2*t);
        }
        int slots = Math.min(pages,LIMIT);
        float first = start(pos,pages);
        float x0 = (width-(slots-1)*pitch)*.5f;
        out.append(",\"pager\":{\"x\":").append(left/unit).append(",\"y\":").append(top/unit)
                .append(",\"w\":").append(width/unit).append(",\"h\":").append(height/unit)
                .append(",\"cy\":").append(height*.5f/unit).append(",\"step\":").append(pitch/unit)
                .append(",\"page\":").append(from).append(",\"target\":").append(to)
                .append(",\"count\":").append(pages).append(",\"demo\":").append(demo)
                .append(",\"position\":").append(pos).append(",\"progress\":").append(from==to ? 0f : (pos-from)/(to-from))
                .append(",\"activeX\":").append((x0+(pos-first)*pitch)/unit).append(",\"dots\":[");
        for (int i=(int)first; i<pages && i<first+slots; i++) {
            float offset=i-first;
            if (i!=(int)first) out.append(',');
            out.append("{\"index\":").append(i).append(",\"x\":").append((x0+offset*pitch)/unit)
                    .append(",\"alpha\":").append(fade(offset,slots)).append('}');
        }
        out.append("]}");
    }

    private static float fade(float offset, int slots) {
        return Math.max(0, Math.min(1, Math.min(offset+1,slots-offset)));
    }

    @Override protected void onDraw(Canvas canvas) {
        if (count <= 1 || custom) return;
        float y = getHeight() * .5f;
        int slots = getChildCount();
        float first = start(position,count);
        float x = getWidth() * .5f - (slots - 1) * pitch * .5f;
        // A pale grey still shows up on light wallpaper without a dark outline.
        dot.setColor(0xffc2cbd9);
        // Scroll the strip continuously when there are more than seven pages.
        for (int i = (int)first; i < count && i < first + slots; i++) {
            float offset = i - first;
            float edge = Math.min(offset, slots - 1 - offset);
            float fade = fade(offset,slots);
            float separation = Math.min(1, Math.abs(i - position));
            float size = count > slots && i > 0 && i < count - 1
                    ? .72f + .28f * Math.min(1, Math.max(0, edge)) : 1;
            dot.setAlpha(Math.round(166 * fade * separation));
            canvas.drawCircle(x + offset * pitch, y, 2.35f * unit * size * fade * separation, dot);
        }
        float active = x + (position - first) * pitch;
        dot.setColor(0x568a99b2);
        canvas.drawCircle(active, y, 4.9f * unit, dot);
        canvas.drawCircle(active, y, 3.15f * unit, current);
    }
}
