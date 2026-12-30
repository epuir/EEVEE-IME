package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.PixelFormat;
import android.os.Build;
import android.view.MotionEvent;
import android.view.WindowInsets;
import android.view.WindowManager.LayoutParams;

/** Does not add any actual windows or change special app access. */
final class OverlayChecks {
    static void run(Context context) {
        int passive = LayoutParams.FLAG_NOT_TOUCHABLE | LayoutParams.FLAG_NOT_FOCUSABLE
                | LayoutParams.FLAG_NOT_TOUCH_MODAL;
        if (OverlayService.filterOpacity(0) != 0) throw new AssertionError("Zero touch threshold");
        for (float threshold : new float[]{.1f, .5f, .8f, 1}) {
            float alpha = OverlayService.filterOpacity(threshold);
            if (alpha <= 0 || alpha > .48f || 1 - (1 - alpha) * (1 - alpha) >= threshold) {
                throw new AssertionError("Filter transition could block input");
            }
            LayoutParams options = OverlayService.windowParams(threshold, false);
            if ((options.flags & passive) != passive || options.type != LayoutParams.TYPE_APPLICATION_OVERLAY
                    || options.format != PixelFormat.TRANSLUCENT || options.alpha <= 0
                    || options.alpha > threshold || options.alpha > .75f) {
                throw new AssertionError("Overlay could block input");
            }
            int watch = LayoutParams.FLAG_WATCH_OUTSIDE_TOUCH;
            LayoutParams trial = TouchTrialService.window(threshold);
            if ((trial.flags & (passive | watch)) != passive
                    || (trial.flags & LayoutParams.FLAG_HARDWARE_ACCELERATED) == 0
                    || trial.type != LayoutParams.TYPE_APPLICATION_OVERLAY || trial.format != PixelFormat.TRANSLUCENT
                    || trial.alpha <= 0 || trial.alpha > threshold || trial.alpha > .65f) {
                throw new AssertionError("Trial needs one passive, touch-through window");
            }
            LayoutParams feedback = OverlayService.windowParams(threshold, true);
            if ((options.flags & watch) != 0 || (feedback.flags & (passive | watch)) != (passive | watch)
                    || feedback.alpha != options.alpha) throw new AssertionError("Feedback window must stay passive");
            checkFilterBounds(options);
            checkFilterBounds(feedback);
        }
        try {
            TouchTrialService.window(0);
            throw new AssertionError("Must refuse a window that cannot pass touches");
        } catch (IllegalArgumentException expected) { }
        if (TouchTrialService.running()) throw new AssertionError("Trial must be opt-in");
        OverlayService.TapPulse pulse = new OverlayService.TapPulse();
        if (pulse.accept(MotionEvent.ACTION_DOWN, 100) || pulse.accept(MotionEvent.ACTION_MOVE, 110)
                || !pulse.accept(MotionEvent.ACTION_OUTSIDE, 150) || pulse.accept(MotionEvent.ACTION_OUTSIDE, 200)
                || !pulse.accept(MotionEvent.ACTION_OUTSIDE, 320)) throw new AssertionError("Outside signal filter");
        Bitmap frame = Bitmap.createBitmap(360, 720, Bitmap.Config.ARGB_8888);
        int[] pixels = new int[360 * 720];
        try {
            checkSignalMode();
            checkFractureDrag(context);
            for (int i = 0; i < 4 + EffectDesigns.NAMES.length; i++) {
                TaskBook.Entry task = i < 4 ? TaskBook.sample(i) : EffectDesigns.example(i - 4);
                EffectView view = new EffectView(context, task, true, false);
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
                checkWallpaper(context, task, frame);
            }
        } finally {
            frame.recycle();
        }
    }

    private static void checkFilterBounds(LayoutParams params) {
        int original = params.flags;
        float alpha = params.alpha;
        int legacy = LayoutParams.FLAG_LAYOUT_IN_SCREEN | LayoutParams.FLAG_LAYOUT_NO_LIMITS;
        for (boolean filter : new boolean[]{true, false}) {
            OverlayService.fitFilterWindow(params, filter);
            int expected = filter && Build.VERSION.SDK_INT < 30 ? original | legacy : original;
            if (params.width != LayoutParams.MATCH_PARENT || params.height != LayoutParams.MATCH_PARENT
                    || params.flags != expected || params.alpha != alpha) {
                throw new AssertionError("Filter layout changed window size or input policy");
            }
            if (Build.VERSION.SDK_INT >= 30 && params.getFitInsetsTypes()
                    != (filter ? 0 : WindowInsets.Type.systemBars())) {
                throw new AssertionError("Only the filter should extend behind system bars");
            }
            if (Build.VERSION.SDK_INT >= 28) {
                int mode = Build.VERSION.SDK_INT >= 30 ? LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
                        : LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
                if (params.layoutInDisplayCutoutMode != (filter ? mode : LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_DEFAULT))
                    throw new AssertionError("Wrong cutout policy after switching filter");
            }
        }
    }

    private static void checkSignalMode() {
        Bitmap image = Bitmap.createBitmap(320, 712, Bitmap.Config.ARGB_8888);
        Bitmap blank = image.copy(image.getConfig(), false);
        try {
            Canvas canvas = new Canvas(image);
            EffectPainter fx = new EffectPainter(EffectDesigns.example(0).program, true, false);
            fx.waitForPulse();
            fx.resize(320, 712);
            fx.draw(canvas, 0, 1, 0);
            for (int i = 0; i < 85; i++) fx.draw(canvas, .05f, 1, 0);
            if (!image.sameAs(blank) || fx.needsFrame()) throw new AssertionError("Phantom outside tap");
            for (int i = 0; i < 7; i++) {
                image.eraseColor(0);
                fx.pulse();
                fx.draw(canvas, .03f, 1, 0);
                if (!fx.needsFrame() || !changedNear(blank, image, 160, 114)
                        || changedNear(blank, image, 160, 356)) throw new AssertionError("Misplaced overlay pulse");
            }
            for (int i = 0; i < 55; i++) {
                image.eraseColor(0);
                fx.draw(canvas, .05f, 1, 0);
            }
            if (!image.sameAs(blank) || fx.needsFrame()) throw new AssertionError("Pulse didn't finish");
            EffectPainter mixed = new EffectPainter(EffectDesigns.example(1).program, true, false);
            mixed.waitForPulse();
            mixed.resize(320, 712);
            mixed.draw(canvas, .03f, 1, 0);
            if (image.sameAs(blank) || !mixed.needsFrame()) throw new AssertionError("Ambient layers stopped");
        } finally {
            image.recycle();
            blank.recycle();
        }
    }

    private static boolean changedNear(Bitmap a, Bitmap b, int cx, int cy) {
        for (int y = cy - 6; y <= cy + 6; y++) for (int x = cx - 6; x <= cx + 6; x++) {
            if (a.getPixel(x, y) != b.getPixel(x, y)) return true;
        }
        return false;
    }

    private static void checkFractureDrag(Context context) {
        int w = 1200, h = 2670;
        Bitmap image = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(image);
        EffectView view = new EffectView(context, EffectDesigns.example(0), false, true);
        view.drawWallpaper(canvas, w, h, 0, true);
        Bitmap base = image.copy(image.getConfig(), false);
        try {
            if (view.needsWallpaperFrame()) throw new AssertionError("Idle wallpaper still running");
            view.wallpaperTouch(MotionEvent.ACTION_DOWN, 175, 720);
            view.drawWallpaper(canvas, w, h, 16, true);
            if (!view.needsWallpaperFrame() || !changedNear(base, image, 175, 720)) throw new AssertionError("Missed initial tap");
            // Several moves and the lift may be delivered before one frame, even at 120 Hz.
            view.wallpaperTouch(MotionEvent.ACTION_MOVE, 321, 782);
            view.wallpaperTouch(MotionEvent.ACTION_MOVE, 890, 1762);
            view.drawWallpaper(canvas, w, h, 32, true);
            if (!changedNear(base, image, 890, 1762)) throw new AssertionError("Missed latest move");
            view.wallpaperTouch(MotionEvent.ACTION_UP, 926, 1970);
            view.drawWallpaper(canvas, w, h, 48, true);
            if (!changedNear(base, image, 926, 1970)) throw new AssertionError("Missed final position");
            for (int i = 1; i <= 53; i++) view.drawWallpaper(canvas, w, h, 48 + i * 50, true);
            if (view.needsWallpaperFrame() || !image.sameAs(base)) throw new AssertionError("Stale fracture after lift");
            view.wallpaperTouch(MotionEvent.ACTION_DOWN, 590, 1090);
            view.drawWallpaper(canvas, w, h, 5500, true);
            view.wallpaperTouch(MotionEvent.ACTION_CANCEL, 0, 0);
            for (int i = 1; i <= 53; i++) view.drawWallpaper(canvas, w, h, 5500 + i * 50, true);
            if (view.needsWallpaperFrame() || !image.sameAs(base)) throw new AssertionError("Stale fracture after cancel");
        } finally {
            base.recycle();
            image.recycle();
        }
    }

    private static void checkWallpaper(Context context, TaskBook.Entry scene, Bitmap frame) {
        EffectView view = new EffectView(context, scene, false, true);
        Canvas canvas = new Canvas(frame);
        view.drawWallpaper(canvas, 360, 720, 100, false);
        Bitmap resting = frame.copy(frame.getConfig(), false);
        if ((frame.getPixel(0, 0) >>> 24) != 255) throw new AssertionError("Missing wallpaper background");
        view.drawWallpaper(canvas, 360, 720, 200, true);
        Bitmap running = frame.copy(frame.getConfig(), false);
        if (resting.sameAs(running) != scene.id.equals("design-0")) throw new AssertionError("Unexpected idle scene " + scene);
        view.wallpaperTouch(MotionEvent.ACTION_DOWN, 140, 420);
        view.wallpaperTouch(MotionEvent.ACTION_MOVE, 262, 480);
        // Freeze time so differences have to come from input.
        view.drawWallpaper(canvas, 360, 720, 200, true);
        if (running.sameAs(frame)) throw new AssertionError("No response to launcher gesture " + scene);
        if (scene.program != null) {
            boolean changed = false;
            for (int y = 413; y <= 427; y++) for (int x = 133; x <= 147; x++) {
                if (running.getPixel(x, y) != frame.getPixel(x, y)) changed = true;
            }
            if (!changed) throw new AssertionError("No effect at the actual contact point");
        }
        view.wallpaperTouch(MotionEvent.ACTION_CANCEL, 0, 0);
        view.drawWallpaper(canvas, 360, 720, 300, false);
        if (!resting.sameAs(frame)) throw new AssertionError("Pause did not restore background");
        resting.recycle();
        running.recycle();
    }
}
