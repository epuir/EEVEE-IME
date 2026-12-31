package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;

import java.util.Arrays;
import java.util.Collections;

/** Software canvas only. No overlay permission or real sensor samples needed. */
final class FilterRenderChecks {
    private static final int W = 192, H = 320;

    static void run(Context context) {
        check(ScreenFilterView.frameDelay(120, true, false) == 0, "hardware tracks vsync");
        check(ScreenFilterView.frameDelay(120, true, true) == 29, "battery saver");
        check(ScreenFilterView.frameDelay(Float.NaN, false, false) == 25, "software fallback");
        check(ScreenFilterView.frameDelay(30, false, true) == 0, "already slow display");
        ScreenFilterView view = new ScreenFilterView(context);
        view.layout(0, 0, W, H);
        Bitmap bitmap = Bitmap.createBitmap(W, H, Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(bitmap);
        FilterDesign.Layer red = layer("tint", Color.RED, 0);
        FilterDesign.Layer blue = layer("tint", Color.BLUE, 0);
        try {
            view.setFilter(design(100, red));
            check(draw(view, canvas, bitmap) == 0, "inactive");
            view.setActive(true);
            int solid = draw(view, canvas, bitmap);
            check(Color.red(solid) > 245 && Color.alpha(solid) > 0, "tint");
            view.setFilter(design(45, red));
            int weak = draw(view, canvas, bitmap);
            check(Color.alpha(weak) > 0 && Color.alpha(weak) < Color.alpha(solid), "strength");
            view.setFilter(design(0, red));
            check(draw(view, canvas, bitmap) == 0, "zero strength");
            view.setFilter(design(100, blue, red));
            int stacked = draw(view, canvas, bitmap);
            check(Color.red(stacked) > Color.blue(stacked) && Color.blue(stacked) > 0, "layer order");
            view.setFilter(new FilterDesign("叠加", 100, Collections.nCopies(FilterDesign.MAX_LAYERS, blue)));
            check(Color.alpha(draw(view, canvas, bitmap)) <= 165, "bounded overlay");

            int[] pixels = new int[W * H], repeated = new int[W * H];
            for (String type : FilterDesign.TYPES) {
                if ("tint".equals(type)) continue;
                view.setFilter(design(100, layer(type, Color.RED, 0)));
                draw(view, canvas, bitmap);
                bitmap.getPixels(pixels, 0, W, 0, 0, W, H);
                int visible = 0;
                boolean varied = false;
                for (int pixel : pixels) {
                    if (Color.alpha(pixel) > 0) visible++;
                    if (pixel != pixels[0]) varied = true;
                }
                check(visible > 20 && varied, type);
                if ("gradient".equals(type)) {
                    check(Color.red(pixels[0]) > Color.red(pixels[W - 1]), "gradient axis");
                } else if ("vignette".equals(type)) {
                    check(Color.alpha(pixels[0]) > Color.alpha(bitmap.getPixel(W / 2, H / 2)), "edge");
                }
                draw(view, canvas, bitmap);
                bitmap.getPixels(repeated, 0, W, 0, 0, W, H);
                check(Arrays.equals(pixels, repeated), type + " static");
            }
            view.setFilter(design(100, layer("gradient", Color.RED, 90)));
            draw(view, canvas, bitmap);
            check(Color.red(bitmap.getPixel(W / 2, 0)) > Color.red(bitmap.getPixel(W / 2, H - 1)),
                    "rotated gradient");
            FilterPaint rain = new FilterPaint(FilterDesign.defaultLayer("rain"), 0, null);
            rain.setStrength(1);
            bitmap.eraseColor(0);
            rain.draw(canvas, W, H, 0, null);
            bitmap.getPixels(pixels, 0, W, 0, 0, W, H);
            bitmap.eraseColor(0);
            rain.draw(canvas, W, H, 1, null);
            bitmap.getPixels(repeated, 0, W, 0, 0, W, H);
            check(!Arrays.equals(pixels, repeated), "rain motion");
            check(light(canvas, bitmap, 100, 0) < light(canvas, bitmap, 100, 10000), "light");
            check(light(canvas, bitmap, -100, 0) > light(canvas, bitmap, -100, 10000), "inverse light");
            view.setActive(false);
            check(draw(view, canvas, bitmap) == 0, "pause");
            view.setActive(true);
            view.release();
            view.setFilter(design(100, red));
            view.setActive(true);
            check(draw(view, canvas, bitmap) == 0, "released");
        } finally {
            view.release();
            bitmap.recycle();
        }
    }

    private static int light(Canvas canvas, Bitmap bitmap, int react, float lux) {
        FilterPaint tint = new FilterPaint(new FilterDesign.Layer("tint", Color.RED, Color.BLUE,
                100, 50, 0, 0, Signal.LIGHT, react), 0, null);
        tint.setStrength(1);
        bitmap.eraseColor(0);
        tint.draw(canvas, W, H, 0, new float[]{lux});
        return Color.alpha(bitmap.getPixel(W / 2, H / 2));
    }

    private static int draw(ScreenFilterView view, Canvas canvas, Bitmap bitmap) {
        bitmap.eraseColor(0);
        view.draw(canvas);
        return bitmap.getPixel(W / 2, H / 2);
    }

    private static FilterDesign.Layer layer(String type, int color, int angle) {
        return new FilterDesign.Layer(type, color, Color.BLUE, 100, 50, angle, 0, null, 0);
    }

    private static FilterDesign design(int strength, FilterDesign.Layer... layers) {
        return new FilterDesign("滤镜", strength, Arrays.asList(layers));
    }

    private static void check(boolean ok, String detail) {
        if (!ok) throw new AssertionError("Filter render " + detail);
    }
}
