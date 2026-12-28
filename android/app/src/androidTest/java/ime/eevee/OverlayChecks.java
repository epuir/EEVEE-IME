package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.PixelFormat;
import android.view.MotionEvent;
import android.view.WindowManager.LayoutParams;

/** Does not add any actual windows or change special app access. */
final class OverlayChecks {
    static void run(Context context) {
        int passive = LayoutParams.FLAG_NOT_TOUCHABLE | LayoutParams.FLAG_NOT_FOCUSABLE;
        for (float threshold : new float[]{.5f, .8f, 1}) {
            LayoutParams options = OverlayService.windowParams(threshold, false);
            if ((options.flags & passive) != passive || options.type != LayoutParams.TYPE_APPLICATION_OVERLAY
                    || options.format != PixelFormat.TRANSLUCENT || options.alpha <= 0
                    || options.alpha > threshold || options.alpha > .75f) {
                throw new AssertionError("Overlay could block input");
            }
            int watch = LayoutParams.FLAG_WATCH_OUTSIDE_TOUCH;
            LayoutParams feedback = OverlayService.windowParams(threshold, true);
            if ((options.flags & watch) != 0 || (feedback.flags & (passive | watch)) != (passive | watch)
                    || feedback.alpha != options.alpha) throw new AssertionError("Feedback window must stay passive");
        }
        OverlayService.TapPulse pulse = new OverlayService.TapPulse();
        if (pulse.accept(MotionEvent.ACTION_DOWN, 100) || pulse.accept(MotionEvent.ACTION_MOVE, 110)
                || !pulse.accept(MotionEvent.ACTION_OUTSIDE, 150) || pulse.accept(MotionEvent.ACTION_OUTSIDE, 200)
                || !pulse.accept(MotionEvent.ACTION_OUTSIDE, 320)) throw new AssertionError("Outside signal filter");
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
                Bitmap before = frame.copy(frame.getConfig(), false);
                view.setPaused(false);
                view.reactToTap();
                frame.eraseColor(0);
                view.draw(new Canvas(frame));
                if (frame.sameAs(before)) throw new AssertionError("No response to tap for " + i);
                before.recycle();
                checkWallpaper(context, i, frame);
            }
        } finally {
            frame.recycle();
        }
    }

    private static void checkWallpaper(Context context, int scene, Bitmap frame) {
        EffectView view = EffectView.wallpaper(context, scene);
        Canvas canvas = new Canvas(frame);
        view.drawWallpaper(canvas, 360, 720, 100, false);
        Bitmap resting = frame.copy(frame.getConfig(), false);
        if ((frame.getPixel(0, 0) >>> 24) != 255) throw new AssertionError("Missing wallpaper background");
        view.drawWallpaper(canvas, 360, 720, 200, true);
        Bitmap running = frame.copy(frame.getConfig(), false);
        if (resting.sameAs(running)) throw new AssertionError("Missing subject " + scene);
        view.wallpaperTouch(MotionEvent.ACTION_DOWN, 140, 420);
        view.wallpaperTouch(MotionEvent.ACTION_MOVE, 262, 480);
        // Freeze time so differences have to come from input.
        view.drawWallpaper(canvas, 360, 720, 200, true);
        if (running.sameAs(frame)) throw new AssertionError("No response to launcher gesture " + scene);
        view.wallpaperTouch(MotionEvent.ACTION_CANCEL, 0, 0);
        view.drawWallpaper(canvas, 360, 720, 300, false);
        if (!resting.sameAs(frame)) throw new AssertionError("Pause did not restore background");
        resting.recycle();
        running.recycle();
    }
}
