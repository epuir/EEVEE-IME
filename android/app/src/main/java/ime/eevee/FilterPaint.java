package ime.eevee;

import android.graphics.Bitmap;
import android.graphics.BitmapShader;
import android.graphics.Canvas;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.RadialGradient;
import android.graphics.Shader;

import java.util.Random;

import static android.graphics.Shader.TileMode.CLAMP;
import static android.graphics.Shader.TileMode.REPEAT;

/** Each layer draws exactly once. A shader samples its own small tile or gradient,
 * never the underlying application. Transforming the canvas keeps the shaders reusable. */
final class FilterPaint {
    final FilterDesign.Layer spec;
    final float density;
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.DITHER_FLAG | Paint.FILTER_BITMAP_FLAG);
    private final float size, cos, sin;
    private int alpha;

    FilterPaint(FilterDesign.Layer layer, int index, FilterPaint previous) {
        spec = layer;
        size = spec.size * .01f;
        cos = (float) Math.cos(Math.toRadians(spec.angle));
        sin = (float) Math.sin(Math.toRadians(spec.angle));
        density = spec.opacity * .01f * switch (spec.type) {
            case "tint", "gradient" -> .72f;
            case "lines", "grain" -> .5f;
            default -> 1f;
        };
        paint.setColor(spec.color);
        // Slider and sensor edits do not require new textures.
        boolean reuse = previous != null && spec.type.equals(previous.spec.type)
                && spec.color == previous.spec.color && spec.color2 == previous.spec.color2;
        paint.setShader(reuse ? previous.paint.getShader() : shader(index));
    }

    boolean setStrength(float strength) {
        alpha = (int) (255 * (1 - Math.exp(-density * strength)));
        return alpha > 0;
    }

    void draw(Canvas canvas, int width, int height, float seconds, float[] values) {
        float opacity = alpha, dx = 0, dy = 0;
        if (values != null) {
            float response = spec.react * .01f;
            float level = spec.signal.level(values);
            opacity *= 1 - Math.abs(response) * (response < 0 ? level : 1 - level);
            if (spec.signal == Signal.TILT) {
                dx = values[0] * response;
                dy = values[1] * response;
            } else if (spec.signal == Signal.GYRO) {
                dx = (float) Math.tanh(values[1] * .4f) * response;
                dy = (float) Math.tanh(values[0] * .4f) * response;
            }
        }
        if (opacity < .5f) return;
        float t = seconds * spec.speed * .01f;
        float sx = width * .5f, sy = height * .5f;
        float shortSide = Math.min(width, height);
        float span = Math.abs(cos) * sx + Math.abs(sin) * sy;
        float drift = (float) Math.sin(t * .8f);
        int saved = canvas.save();
        canvas.clipRect(0, 0, width, height);
        canvas.translate(sx, sy);
        switch (spec.type) {
            case "tint" -> opacity *= .92f + .08f * (float) Math.cos(t);
            case "gradient", "glass" -> {
                canvas.rotate(spec.angle);
                canvas.translate(span * (.18f * drift + .22f * (cos * dx + sin * dy)), 0);
                canvas.scale(span * (.45f + 1.1f * size), 1);
            }
            case "vignette" -> {
                canvas.translate(sx * dx * .12f, sy * dy * .12f);
                float spread = 1.29f - .63f * size + .03f * drift;
                canvas.scale(sx * spread, sy * spread);
            }
            case "glow", "leak" -> {
                boolean edge = spec.type.equals("leak");
                float offset = edge ? 1.02f : .55f;
                canvas.translate(sx * (cos * offset + .36f * dx + .18f * drift),
                        sy * (sin * offset + .36f * dy + .13f * (float) Math.sin(t * .51f)));
                canvas.rotate(spec.angle);
                float radius = shortSide * (.18f + size * .95f);
                canvas.scale(edge ? radius * .67f : radius, edge ? radius * 1.9f : radius);
            }
            case "lines" -> {
                float period = Math.max(3, shortSide * (.004f + .018f * size));
                canvas.rotate(spec.angle);
                canvas.scale(1, period);
                canvas.translate(0, t % 1);
            }
            case "rain", "grain", "mist", "scratches" -> {
                canvas.rotate(spec.angle);
                float scale = switch (spec.type) {
                    case "grain" -> Math.max(1, shortSide * (.0008f + .003f * size));
                    case "rain" -> shortSide * (.46f + 1.08f * size) / 384;
                    case "mist" -> shortSide * (.84f + 1.5f * size) / 256;
                    default -> shortSide * (.64f + 1.04f * size) / 512;
                };
                canvas.scale(scale, scale);
                switch (spec.type) {
                    case "rain" -> canvas.translate(0, (t * 128) % 512);
                    case "grain" -> canvas.translate((t * 13) % 128, (t * 7) % 128);
                    case "mist" -> canvas.translate((t * 20) % 256, drift * 14);
                    default -> canvas.translate((t * 15) % 512, 0);
                }
            }
        }
        paint.setAlpha(Math.round(opacity));
        canvas.drawPaint(paint);
        canvas.restoreToCount(saved);
    }

    private static int fade(int color, int alpha) {
        return (color & 0x00ffffff) | (alpha << 24);
    }

    private Shader shader(int index) {
        int a = spec.color, b = spec.color2;
        return switch (spec.type) {
            case "tint" -> null;
            case "gradient" -> new LinearGradient(-1, 0, 1, 0, a, b, CLAMP);
            case "vignette" -> new RadialGradient(0, 0, 1.42f,
                    new int[]{fade(b, 0), fade(b, 0), fade(b, 40), fade(a, 160), a},
                    new float[]{0, .27f, .55f, .8f, 1}, CLAMP);
            case "glow", "leak" -> new RadialGradient(0, 0, 1,
                    new int[]{a, fade(a, 203), fade(b, 94), fade(b, 16), fade(b, 0)},
                    new float[]{0, .18f, .47f, .8f, 1}, CLAMP);
            case "lines" -> new LinearGradient(0, 0, 0, 1,
                    new int[]{fade(a, 0), a, fade(a, 145), fade(b, 0), fade(b, 55), fade(a, 0)},
                    new float[]{0, .1f, .23f, .34f, .46f, 1}, REPEAT);
            case "glass" -> new LinearGradient(-1, 0, 1, 0,
                    new int[]{fade(b, 55), fade(a, 0), fade(a, 130), a, fade(a, 23), fade(a, 0),
                            fade(b, 0), fade(b, 110), fade(a, 190), fade(a, 0), fade(b, 50)},
                    new float[]{0, .08f, .23f, .24f, .247f, .31f, .49f, .63f, .66f, .7f, 1}, CLAMP);
            default -> {
                Random random = new Random(0x45455645L + 31L * index);
                Bitmap tile = switch (spec.type) {
                    case "rain" -> rain(random, a, b);
                    case "mist" -> mist(random, a, b);
                    case "scratches" -> scratches(random, a, b);
                    default -> grain(random, a, b);
                };
                yield new BitmapShader(tile, REPEAT, REPEAT);
            }
        };
    }

    private static Bitmap grain(Random random, int a, int b) {
        int[] noise = new int[128 * 128];
        for (int i = 0; i < noise.length; i++) {
            int value = random.nextInt(256) - random.nextInt(256);
            noise[i] = fade(value > 0 ? a : b, Math.abs(value));
        }
        return Bitmap.createBitmap(noise, 128, 128, Bitmap.Config.ARGB_8888);
    }

    private static Bitmap scratches(Random random, int a, int b) {
        Bitmap tile = Bitmap.createBitmap(512, 512, Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(tile);
        Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        for (int i = 0; i < 130; i++) {
            float x = random.nextFloat() * 512, y = random.nextFloat() * 512;
            int color = random.nextBoolean() ? a : b;
            if (i < 27) {
                float length = 18 + random.nextFloat() * 200;
                p.setShader(new LinearGradient(x, 0, x + length, 0,
                        new int[]{fade(color, 0), color, fade(color, 0)}, null, CLAMP));
                p.setStrokeWidth(.4f + random.nextFloat());
                c.drawLine(x, y, x + length, y + random.nextFloat() * 5 - 2.5f, p);
            } else {
                p.setShader(null);
                p.setColor(fade(color, 65 + random.nextInt(160)));
                c.drawCircle(x, y, .35f + random.nextFloat(), p);
            }
        }
        return tile;
    }

    private static Bitmap mist(Random random, int a, int b) {
        Bitmap tile = Bitmap.createBitmap(256, 256, Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(tile);
        Paint p = new Paint();
        // Wrap soft clouds at the tile edges so that scrolling never exposes a seam.
        for (int i = 0; i < 56; i++) {
            float x = random.nextInt(256), y = random.nextInt(256);
            float radius = i < 12 ? 106 : 20 + random.nextInt(50);
            int color = random.nextBoolean() ? a : b;
            p.setShader(new RadialGradient(0, 0, 1, fade(color, i < 12 ? 140 : 85), fade(color, 0), CLAMP));
            for (int u = -1; u <= 1; u++) for (int v = -1; v <= 1; v++) {
                c.save();
                c.translate(x + u * 256, y + v * 256);
                c.scale(radius, radius * .62f);
                c.drawRect(-1, -1, 1, 1, p);
                c.restore();
            }
        }
        return tile;
    }

    private static Bitmap rain(Random random, int a, int b) {
        Bitmap tile = Bitmap.createBitmap(384, 512, Bitmap.Config.ARGB_8888);
        Canvas c = new Canvas(tile);
        Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        Shader lens = new RadialGradient(.15f, .23f, 1.2f,
                new int[]{fade(a, 110), fade(a, 6), fade(b, 115), fade(b, 235)},
                new float[]{0, .57f, .8f, 1}, CLAMP);
        Shader trail = new LinearGradient(0, -12, 0, 0, fade(a, 0), fade(a, 85), CLAMP);
        for (int i = 0; i < 81; i++) {
            float r = 1.1f + 6.5f * (float) Math.pow(random.nextFloat(), 3);
            c.save();
            c.translate(9 + random.nextFloat() * 366, 14 + random.nextFloat() * 484);
            c.scale(r, r * (1 + .55f * random.nextFloat()));
            if (r > 5) {
                p.setShader(trail);
                c.drawOval(-.35f, -12, .35f, .4f, p);
            }
            p.setShader(lens);
            c.drawCircle(0, 0, 1, p);
            p.setShader(null);
            p.setColor(a);
            c.drawOval(-.69f, -.65f, -.22f, -.34f, p);
            p.setStyle(Paint.Style.STROKE);
            p.setStrokeWidth(.13f);
            c.drawArc(-.84f, -.84f, .84f, .84f, 18, 56, false, p);
            p.setStyle(Paint.Style.FILL);
            c.restore();
        }
        return tile;
    }
}
