package ime.eevee;

import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RadialGradient;
import android.graphics.Shader;

import java.util.Random;

/** Static night scenery, rasterized once per size. Distances are in the view's scene units. */
final class EffectLandscape {
    private final Canvas canvas;
    private final Paint brush = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Path path = new Path();
    private final Random random = new Random(472);
    private final float w, h;
    private final int mode;

    static Bitmap create(int mode, float w, float h, float scale) {
        float density = Math.min(scale, Math.min(3f, 1600f / Math.max(w, h)));
        Bitmap bitmap = Bitmap.createBitmap(Math.max(1, Math.round(w * density)),
                Math.max(1, Math.round(h * density)), Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(bitmap);
        canvas.scale(bitmap.getWidth() / w, bitmap.getHeight() / h);
        new EffectLandscape(canvas, w, h, mode).paint();
        return bitmap;
    }

    private EffectLandscape(Canvas canvas, float w, float h, int mode) {
        this.canvas = canvas;
        this.w = w;
        this.h = h;
        this.mode = mode;
    }

    private void paint() {
        float horizon = h * (mode == 1 ? 0.46f : mode == 2 ? 0.83f : 0.72f);
        int upper = mode == 0 ? 0xff142344 : 0xff101530;
        int lower = switch (mode) {
            case 0 -> 0xff658aa5;
            case 1 -> 0xff755b80;
            case 2 -> 0xff4f417d;
            default -> 0xff8d98c4;
        };
        brush.setShader(new LinearGradient(0, 0, 0, horizon,
                new int[]{upper, 0xff2b3969, lower}, null, Shader.TileMode.CLAMP));
        canvas.drawRect(0, 0, w, h, brush);
        brush.setShader(null);
        float moonX = w * (mode == 0 ? 0.23f : 0.77f);
        float moonY = horizon * 0.34f;
        for (int i = 0; i < w * horizon / (mode == 2 ? 250 : 570); ++i) {
            float x = random.nextFloat() * w;
            float y = random.nextFloat() * horizon * 0.8f;
            float size = 0.29f + random.nextFloat() * 0.48f;
            brush.setColor(i % 7 == 0 ? 0xfffce7c8 : 0x96ccdffb);
            canvas.drawCircle(x, y, size, brush);
            if (i % 15 == 0) {
                brush.setColor(0xa8fff0d0);
                brush.setStrokeWidth(0.37f);
                canvas.drawLine(x - 1.8f, y, x + 1.8f, y, brush);
                canvas.drawLine(x, y - 2.7f, x, y + 2.7f, brush);
            }
        }
        float radius = Math.min(19f, horizon * 0.11f);
        glow(moonX, moonY, radius * 5, 0x75ffcf8f);
        glow(moonX, moonY, radius * 1.6f, 0xafffe6bb);
        dot(moonX, moonY, radius, 0xffffefce);
        dot(moonX + radius * 0.39f, moonY + 0.17f * radius, radius * 0.22f, 0x29c2a7a5);
        dot(moonX + radius * 0.15f, moonY + 0.47f * radius, radius * 0.1f, 0x26c2a7a5);
        dot(moonX - radius * 0.38f, moonY - 0.45f * radius, radius * 0.16f, 0x1bb1a7a5);
        for (int i = 0; i < (mode == 0 ? 22 : 7); i++) {
            float x = random.nextFloat() * (w + 50) - 25;
            float y = horizon * (0.2f + random.nextFloat() * 0.49f);
            float width = 12 + random.nextFloat() * 56;
            brush.setColor(mode == 0 ? 0x44495279 : 0x1bbfa9cc);
            canvas.drawOval(x - width, y, x + width, y + 1.3f + random.nextFloat() * 3, brush);
        }
        ridge(horizon, 0.47f, 0xff485583, 0xff8d98bc);
        ridge(horizon, 0.32f, 0xff313d67, 0xff637299);
        for (float x = -8; x < w + 8; x += 3 + random.nextFloat() * 3) {
            float tree = 5 + random.nextFloat() * 14;
            pine(canvas, brush, path, x, horizon + 2, tree, 0xff222d51, 0xff222d51);
        }
        if (mode == 1) {
            gradient(horizon, 0xff39416b, 0xff151c40);
            for (int i = 0; i < w * h / 280; ++i) {
                float y = horizon + (h - horizon) * random.nextFloat();
                float x = w * random.nextFloat();
                brush.setColor(i % 2 == 0 ? 0x306680a7 : 0x29272c5a);
                canvas.drawOval(x, y, x + random.nextFloat() * 4, y + 0.9f, brush);
            }
        } else if (mode == 3) {
            gradient(horizon, 0xff8697c9, 0xff414d80);
            house(w * 0.34f, horizon + 3, true);
            for (float x : new float[]{0.035f, 0.16f, 0.64f, 0.72f, 0.9f, 0.98f}) {
                float size = 30 + random.nextFloat() * 32;
                pine(canvas, brush, path, w * x, horizon + 6, size, 0xff15213e, 0xffabbce1);
            }
        } else {
            gradient(horizon, 0xff2a4063, 0xff121931);
            if (mode == 0) house(w * 0.77f, horizon, false);
            for (int i = 0; i < 90; ++i) {
                float dy = random.nextFloat() * (h - horizon);
                float x = moonX + (random.nextFloat() - 0.5f) * (dy + 20);
                brush.setColor(i % 4 == 0 ? 0x75f6ca95 : 0x45537aa8);
                canvas.drawRect(x, horizon + dy, x + 0.7f + random.nextFloat() * 9, horizon + dy + 0.65f, brush);
            }
        }
    }

    private void gradient(float y, int top, int bottom) {
        brush.setShader(new LinearGradient(0, y, 0, h, top, bottom, Shader.TileMode.CLAMP));
        canvas.drawRect(0, y, w, h, brush);
        brush.setShader(null);
    }

    private void ridge(float base, float ratio, int color, int ice) {
        float height = Math.min(base * ratio, 100f);
        for (float x = -20; x < w + 100; x += 43 + random.nextFloat() * 57) {
            float y = base - (0.42f + random.nextFloat() * 0.58f) * height;
            float left = x - 86;
            float right = x + 87;
            path.rewind();
            path.moveTo(left, base);
            path.lineTo(x - 37, (y + base) / 2 + 4);
            path.lineTo(x - 28, (y + base) / 2 + 2);
            path.lineTo(x, y);
            path.lineTo(x + 24, y + (base - y) * 0.38f);
            path.lineTo(x + 33, y + (base - y) * 0.41f);
            path.lineTo(right, base);
            brush.setColor(color);
            canvas.drawPath(path, brush);
            float cap = (base - y) / 6f;
            path.rewind();
            path.moveTo(x - 14, y + cap * 1.5f + 1);
            path.lineTo(x, y);
            path.lineTo(x + 16, y + cap * 1.52f);
            path.lineTo(x + 6, y + cap * 0.86f);
            path.lineTo(x + 5, y + cap * 1.6f);
            path.lineTo(x, y + cap * 0.72f);
            path.lineTo(x - 7, y + cap * 1.36f);
            path.lineTo(x - 8, y + cap);
            brush.setColor(ice);
            canvas.drawPath(path, brush);
        }
    }

    private void house(float x, float y, boolean snow) {
        brush.setColor(0xff4d3851);
        canvas.drawRect(x - 20, y - 18, x + 17, y, brush);
        brush.setColor(0xff20213c);
        canvas.drawRect(x + 7, y - 31, x + 11, y - 19, brush);
        path.rewind();
        path.moveTo(x - 25, y - 16);
        path.lineTo(x - 9, y - 30);
        path.lineTo(x + 5, y - 16);
        path.lineTo(x + 22, y - 16);
        path.lineTo(x + 10, y - 30);
        path.lineTo(x - 9, y - 30);
        brush.setColor(snow ? 0xffb0c9e9 : 0xff293455);
        canvas.drawPath(path, brush);
        path.rewind();
        path.moveTo(x - 23, y - 16);
        path.lineTo(x - 9, y - 28);
        path.lineTo(x + 4, y - 16);
        brush.setColor(0xff372b45);
        canvas.drawPath(path, brush);
        for (float dx : new float[]{-12, -7, 5, 10}) {
            glow(x + dx, y - 10, 13, 0x8aff9d42);
            brush.setColor(0xffffdc91);
            canvas.drawRoundRect(x + dx - 1.7f, y - 13, x + dx + 1.7f, y - 6, 0.6f, 0.6f, brush);
        }
        brush.setStrokeWidth(1.5f);
        brush.setColor(snow ? 0xffd9e9fc : 0xff111d37);
        canvas.drawLine(x - 24, y - 16, x - 9, y - 30, brush);
        canvas.drawLine(x - 9, y - 30, x + 5, y - 16, brush);
    }

    static void pine(Canvas c, Paint brush, Path path, float x, float y, float size, int base, int top) {
        brush.setColor(base);
        c.drawRect(x - size * .033f, y - size * .2f, x + size * .033f, y, brush);
        for (int i = 2; i >= 0; i--) {
            float apex = y - size * (1 - i * 0.21f);
            float radius = size * (0.145f + i * 0.043f);
            float bottom = apex + size * 0.43f;
            path.rewind();
            path.moveTo(x, apex);
            path.lineTo(x - radius, bottom);
            path.quadTo(x, bottom - .075f * size, x + radius, bottom);
            brush.setColor(base);
            c.drawPath(path, brush);
            if (top != base) {
                path.rewind();
                path.moveTo(x, apex);
                path.lineTo(x - radius, bottom);
                path.lineTo(x - radius * .35f, bottom - .1f * size);
                path.lineTo(x, bottom - .14f * size);
                path.lineTo(x + radius * .7f, bottom - .13f * size);
                brush.setColor(top);
                c.drawPath(path, brush);
            }
        }
    }

    private void dot(float x, float y, float r, int color) {
        brush.setColor(color);
        canvas.drawCircle(x, y, r, brush);
    }

    private void glow(float x, float y, float r, int color) {
        brush.setShader(new RadialGradient(x, y, r, color, color & 0xffffff, Shader.TileMode.CLAMP));
        canvas.drawCircle(x, y, r, brush);
        brush.setShader(null);
    }
}
