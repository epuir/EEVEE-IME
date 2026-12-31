package ime.eevee;

import android.app.Presentation;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.PixelFormat;
import android.graphics.Rect;
import android.hardware.display.DisplayManager;
import android.hardware.display.VirtualDisplay;
import android.media.Image;
import android.media.ImageReader;
import android.os.Handler;
import android.view.WindowManager;
import android.widget.Toast;

import java.nio.ByteBuffer;

import ime.eevee.TaskBook.Entry;

/**
 * A private display owns only the creative view. The wallpaper Surface already uses
 * lockCanvas(), so it cannot also serve as a virtual display's producer buffer.
 * Keep the last rendered frame for a paused wallpaper, without keeping the worker alive.
 */
final class CreativeWallpaper {
    private final Context context;
    private final Handler main;
    private final Runnable redraw;
    private final Paint paint = new Paint(Paint.FILTER_BITMAP_FLAG);
    private final Rect source = new Rect(), target = new Rect();
    private Entry task;
    private ImageReader reader;
    private VirtualDisplay display;
    private Presentation presentation;
    private CreativeView view;
    private Bitmap frame;
    private ByteBuffer padded;
    private final EeveeWallpaper.Pacer pacer;
    private final long pixelBudget;
    private long drawCost;
    private boolean failed, dragging;

    CreativeWallpaper(Context context, Handler main, Entry task, Runnable redraw) {
        this.context = context;
        this.main = main;
        this.task = task;
        this.redraw = redraw;
        pacer = new EeveeWallpaper.Pacer(context);
        // Allow for the virtual display, renderer buffers, padded readback and retained
        // wallpaper bitmap. Keep these six RGBA surfaces within a sixth of heap class.
        long scratch = Runtime.getRuntime().maxMemory() / (6 * 6 * 4);
        pixelBudget = Math.min(CodeView.pixelBudget(context), Math.max(410_000L, scratch));
    }

    boolean matches(Entry other) {
        return task.creative.engine.equals(other.creative.engine)
                && task.creative.source.equals(other.creative.source);
    }

    void tune(Entry next) {
        task = next;
        if (view != null) {
            view.tune(task);
            applySensors();
        }
    }

    private void applySensors() {
        int mask = TaskSession.desktop && !TaskSession.paused && TaskSession.same(task, TaskSession.effect)
                ? TaskSession.sensorMask : 0;
        view.enableSensors(Signal.overlaySignals(task.creative, mask));
    }

    void touch(float x, float y, boolean down, boolean tap) {
        dragging = down;
        if (view != null) view.touch(x, y, down, tap);
    }

    void presentationCost(long cost) { drawCost = cost; }

    void start(int width, int height) {
        if (failed || width <= 0 || height <= 0) return;
        float scale = (float)Math.min(1, Math.sqrt((double)pixelBudget / width / height));
        int w = Math.max(1, Math.round(width * scale));
        int h = Math.max(1, Math.round(height * scale));
        if (reader != null && reader.getWidth() == w && reader.getHeight() == h) return;
        stop();
        int density = Math.max(120, Math.round(context.getResources().getDisplayMetrics().densityDpi * scale));
        try {
            reader = ImageReader.newInstance(w, h, PixelFormat.RGBA_8888, 2);
            ImageReader current = reader;
            reader.setOnImageAvailableListener(this::imageAvailable, main);
            display = context.getSystemService(DisplayManager.class).createVirtualDisplay(
                    "EEVEE wallpaper", w, h, density, reader.getSurface(),
                    DisplayManager.VIRTUAL_DISPLAY_FLAG_OWN_CONTENT_ONLY
                            | DisplayManager.VIRTUAL_DISPLAY_FLAG_PRESENTATION);
            if (display == null) { fail(); return; }
            presentation = new Presentation(context, display.getDisplay(),
                    android.R.style.Theme_Material_NoActionBar_Fullscreen);
            presentation.getWindow().addFlags(WindowManager.LayoutParams.FLAG_HARDWARE_ACCELERATED
                    | WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE | WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE);
            Runnable error = () -> { if (reader == current) fail(); };
            presentation.setOnDismissListener(d -> error.run());
            view = new CreativeView(presentation.getContext(), task, false, reason -> main.post(error));
            applySensors();
            view.setClipToOutline(false);
            presentation.setContentView(view);
            presentation.show();
            presentation.getWindow().setLayout(-1, -1);
            view.setPaused(false);
        } catch (RuntimeException unsupported) {
            fail();
        }
    }

    private void imageAvailable(ImageReader owner) {
        if (reader != owner) return;
        try (Image image = owner.acquireLatestImage()) {
            long now = System.nanoTime();
            if (image == null || view == null || !view.ready() || !pacer.ready(now)) return;
            Image.Plane plane = image.getPlanes()[0];
            int stride = plane.getRowStride();
            if (plane.getPixelStride() != 4 || stride % 4 != 0 || stride < image.getWidth() * 4) {
                throw new IllegalStateException("Unsupported virtual display format");
            }
            int rows = image.getHeight();
            if (frame == null || frame.getWidth() != stride / 4 || frame.getHeight() != rows) {
                frame = Bitmap.createBitmap(stride / 4, rows, Bitmap.Config.ARGB_8888);
            }
            ByteBuffer data = plane.getBuffer();
            // Some drivers omit the last row's trailing padding from the mapped buffer.
            if (data.remaining() < stride * rows) {
                if (padded == null || padded.capacity() != stride * rows) {
                    padded = ByteBuffer.allocateDirect(stride * rows);
                }
                padded.clear();
                padded.put(data);
                padded.rewind();
                data = padded;
            }
            frame.copyPixelsFromBuffer(data);
            source.set(0, 0, image.getWidth(), rows);
            pacer.record(now, drawCost, dragging);
        } catch (RuntimeException unavailable) {
            fail();
            return;
        }
        redraw.run();
    }

    boolean draw(Canvas canvas) {
        if (frame == null || source.isEmpty()) return false;
        target.set(0, 0, canvas.getWidth(), canvas.getHeight());
        canvas.drawBitmap(frame, source, target, paint);
        return true;
    }

    private void fail() {
        failed = true;
        release();
        Toast.makeText(context, "画布壁纸无法播放，已切换到静态背景。可在伊布中更换特效。", Toast.LENGTH_LONG).show();
        redraw.run();
    }

    void stop() {
        ImageReader owner = reader;
        reader = null;
        if (owner == null) return;
        if (presentation != null) {
            try { presentation.dismiss(); }
            catch (IllegalArgumentException detached) { /* The display was already removed. */ }
        }
        if (view != null) view.release();
        if (display != null) display.release();
        owner.close();
        presentation = null;
        view = null;
        display = null;
        padded = null;
        pacer.reset();
        drawCost = 0;
        dragging = false;
    }

    void release() {
        stop();
        frame = null;
        source.setEmpty();
    }
}
