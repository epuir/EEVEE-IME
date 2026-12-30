package ime.eevee;

import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.drawable.GradientDrawable;
import android.view.View;
import android.widget.LinearLayout;

/** A theme-coloured landscape behind the greeting and the action panel. */
@android.annotation.SuppressLint("ViewConstructor") // Created with a live portrait, never inflated from XML.
final class HomeSky extends LinearLayout {
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Path shape = new Path();
    private final Skin skin;
    private final View portrait;

    HomeSky(Page page, View portrait) {
        super(page);
        this.portrait = portrait;
        skin = page.skin;
        setOrientation(VERTICAL);
        setPadding(page.dp(19), page.dp(7), page.dp(19), page.dp(39));
        GradientDrawable sky = new GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM,
                new int[]{skin.soft, skin.blend(skin.soft, 47), skin.blend(skin.selected, 61)});
        setBackground(sky);
        setClipToOutline(true);
        setWillNotDraw(false);
    }

    private void fill(Canvas canvas, int color, int alpha) {
        paint.setColor(color);
        paint.setAlpha(alpha);
        canvas.drawPath(shape, paint);
        shape.reset();
    }

    @Override protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        canvas.save();
        canvas.scale(getWidth() / 612f, getHeight() / 216f);
        shape.moveTo(0, 153);
        shape.cubicTo(138, 204, 223, 170, 294, 138);
        shape.cubicTo(391, 98, 432, 198, 612, 85);
        shape.lineTo(612, 216);
        shape.lineTo(0, 216);
        fill(canvas, skin.border, 76);
        shape.moveTo(0, 180);
        shape.cubicTo(164, 141, 244, 206, 339, 167);
        shape.cubicTo(447, 122, 528, 178, 612, 125);
        shape.lineTo(612, 216);
        shape.lineTo(0, 216);
        fill(canvas, skin.border, 125);
        shape.moveTo(0, 178);
        shape.cubicTo(191, 226, 399, 134, 612, 179);
        shape.lineTo(612, 216);
        shape.lineTo(0, 216);
        fill(canvas, skin.soft, 204);
        shape.moveTo(0, 196);
        shape.cubicTo(206, 162, 435, 233, 612, 151);
        shape.lineTo(612, 216);
        shape.lineTo(0, 216);
        fill(canvas, skin.paper, 255);
        canvas.restore();

        // Anchor the ornaments to the artwork, not the width of the screen.
        View row = (View) portrait.getParent();
        float x = row.getLeft() + portrait.getLeft() + portrait.getWidth() / 2f;
        float y = row.getTop() + portrait.getTop() + portrait.getHeight() / 2f;
        float scale = Math.min(portrait.getWidth(), portrait.getHeight()) / 174f;
        canvas.save();
        canvas.translate(x, y);
        canvas.scale(scale, scale);
        paint.setColor(skin.dark ? skin.highlight : 0x88FFFFFF);
        canvas.drawCircle(0, -4, 80, paint);
        paint.setStyle(Paint.Style.STROKE);
        paint.setStrokeWidth(1.8f);
        paint.setColor(skin.dark ? skin.border : 0xBCFFFFFF);
        canvas.drawCircle(0, -4, 88, paint);
        paint.setStyle(Paint.Style.FILL);
        shape.moveTo(-145, -17);
        shape.quadTo(-146, -28, -131, -28);
        shape.cubicTo(-127, -49, -96, -53, -91, -31);
        shape.quadTo(-77, -32, -75, -17);
        shape.close();
        shape.moveTo(61, -56);
        shape.quadTo(62, -64, 71, -64);
        shape.cubicTo(75, -80, 96, -80, 100, -66);
        shape.quadTo(112, -67, 113, -56);
        if (skin.dark) {
            shape.reset();
            paint.setColor(skin.accent);
            shape.moveTo(-108, -49);
            shape.cubicTo(-125, -35, -103, -12, -88, -27);
            shape.cubicTo(-95, -9, -120, -12, -124, -31);
            shape.quadTo(-125, -46, -108, -49);
            fill(canvas, skin.accent, 235);
            spark(canvas, -130, 6, 4);
            spark(canvas, 79, -62, 6);
            spark(canvas, 99, -43, 4);
        } else fill(canvas, Color.WHITE, 184);
        shape.moveTo(-111, -80);
        shape.quadTo(-110, -70, -101, -69);
        shape.quadTo(-110, -68, -111, -58);
        shape.quadTo(-112, -68, -121, -69);
        shape.quadTo(-112, -70, -111, -80);
        fill(canvas, skin.dark ? skin.accent : skin.highlight, 255);
        spark(canvas, -83, -52, 6);
        spark(canvas, 80, 16, 10);
        spark(canvas, 92, 4, 5);
        shape.moveTo(-94, 74);
        shape.quadTo(-117, 58, -118, 46);
        shape.quadTo(-96, 48, -94, 74);
        shape.moveTo(-92, 74);
        shape.quadTo(-100, 44, -85, 33);
        shape.quadTo(-78, 53, -92, 74);
        fill(canvas, skin.accent, 58);
        canvas.restore();
    }

    private void spark(Canvas canvas, float x, float y, float radius) {
        shape.moveTo(x, y - radius);
        shape.quadTo(x, y, x + radius, y);
        shape.quadTo(x, y, x, y + radius);
        shape.quadTo(x, y, x - radius, y);
        shape.quadTo(x, y, x, y - radius);
        fill(canvas, skin.dark ? skin.accent : skin.highlight, 255);
    }
}
