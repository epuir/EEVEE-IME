package ime.eevee;

import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.drawable.GradientDrawable;
import android.view.View;
import android.widget.LinearLayout;

/** Desktop HomePage landscape from src/Main.xaml, fitted around the mobile portrait. */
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
        setPadding(page.dp(14), page.dp(10), page.dp(14), page.dp(14));
        GradientDrawable sky = new GradientDrawable(GradientDrawable.Orientation.LEFT_RIGHT,
                new int[]{Skin.tint(skin.soft, 66), Skin.tint(skin.border, 57)});
        sky.setCornerRadius(page.dp(18));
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
        shape.moveTo(150, 216);
        shape.quadTo(259, 204, 333, 141);
        shape.quadTo(385, 100, 439, 137);
        shape.quadTo(539, 170, 612, 103);
        shape.lineTo(612, 216);
        fill(canvas, skin.border, 82);
        shape.moveTo(0, 188);
        shape.quadTo(100, 167, 264, 191);
        shape.quadTo(381, 209, 489, 154);
        shape.quadTo(562, 132, 612, 152);
        shape.lineTo(612, 216);
        shape.lineTo(0, 216);
        fill(canvas, skin.paper, 194);
        shape.moveTo(202, 216);
        shape.cubicTo(319, 208, 343, 156, 450, 161);
        shape.quadTo(532, 166, 612, 135);
        shape.lineTo(612, 216);
        fill(canvas, skin.accent, 43);
        canvas.restore();

        // The portrait sits in the first row. Keep its moon circular on wide screens.
        View row = (View) portrait.getParent();
        float x = row.getLeft() + portrait.getLeft() + portrait.getWidth() / 2f;
        float y = row.getTop() + portrait.getTop() + portrait.getHeight() / 2f;
        float scale = Math.min(portrait.getWidth(), portrait.getHeight()) / 174f;
        canvas.save();
        canvas.translate(x, y);
        canvas.scale(scale, scale);
        paint.setColor(0x77FFFFFF);
        canvas.drawCircle(0, -5, 73, paint);
        paint.setStyle(Paint.Style.STROKE);
        paint.setStrokeWidth(1.8f);
        paint.setColor(0xBCFFFFFF);
        canvas.drawCircle(0, -5, 87, paint);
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
        fill(canvas, Color.WHITE, 184);
        shape.moveTo(-111, -80);
        shape.quadTo(-110, -70, -101, -69);
        shape.quadTo(-110, -68, -111, -58);
        shape.quadTo(-112, -68, -121, -69);
        shape.quadTo(-112, -70, -111, -80);
        fill(canvas, skin.highlight, 255);
        shape.moveTo(-94, 74);
        shape.quadTo(-117, 58, -118, 46);
        shape.quadTo(-96, 48, -94, 74);
        shape.moveTo(-92, 74);
        shape.quadTo(-100, 44, -85, 33);
        shape.quadTo(-78, 53, -92, 74);
        fill(canvas, skin.accent, 58);
        canvas.restore();
    }
}
