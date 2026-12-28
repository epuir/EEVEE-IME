package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.PixelFormat;
import android.view.WindowManager.LayoutParams;

/** Does not add any actual windows or change special app access. */
final class OverlayChecks {
    static void run(Context context) {
        int passive = LayoutParams.FLAG_NOT_TOUCHABLE | LayoutParams.FLAG_NOT_FOCUSABLE;
        for (float threshold : new float[]{.5f, .8f, 1}) {
            LayoutParams options = OverlayService.windowParams(threshold);
            if ((options.flags & passive) != passive || options.type != LayoutParams.TYPE_APPLICATION_OVERLAY
                    || options.format != PixelFormat.TRANSLUCENT || options.alpha <= 0
                    || options.alpha > threshold || options.alpha > .75f) {
                throw new AssertionError("Overlay could block input");
            }
        }
        Bitmap frame = Bitmap.createBitmap(360, 720, Bitmap.Config.ARGB_8888);
        int[] pixels = new int[360 * 720];
        try {
            for (int i = 0; i < 4; i++) {
                EffectView view = new EffectView(context, i, true);
                if (view.isFocusable() || view.isClickable()) throw new AssertionError("Interactive overlay");
                view.setPaused(true);
                view.layout(0, 0, 360, 720);
                frame.eraseColor(0);
                view.draw(new Canvas(frame));
                frame.getPixels(pixels, 0, 360, 0, 0, 360, 720);
                int visible = 0;
                for (int pixel : pixels) if (pixel >>> 24 > 0) visible++;
                if (visible < 10 || visible > pixels.length / 2) {
                    throw new AssertionError("Bad transparent frame " + i + ", visible pixels " + visible);
                }
            }
        } finally {
            frame.recycle();
        }
    }
}
