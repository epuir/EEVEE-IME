package ime.eevee.player;

import android.app.Presentation;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Matrix;
import android.graphics.Paint;
import android.graphics.PixelFormat;
import android.graphics.Rect;
import android.hardware.display.DisplayManager;
import android.hardware.display.VirtualDisplay;
import android.media.Image;
import android.media.ImageReader;
import android.os.Handler;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.view.WindowManager;
import android.widget.Toast;

import java.nio.ByteBuffer;

/** Draw only this work's private, hardware-accelerated Presentation into the wallpaper surface. */
final class WallpaperStage {
    private final Context context;
    private final Handler main;
    private final Runnable redraw;
    private final Paint paint = new Paint(Paint.FILTER_BITMAP_FLAG);
    private final Rect source = new Rect(), target = new Rect();
    private final Matrix transform = new Matrix();
    private ImageReader reader;
    private VirtualDisplay display;
    private Presentation window;
    private WorkView view;
    private Bitmap frame;
    private ByteBuffer padded;
    private long lastFrame;
    private boolean failed;

    WallpaperStage(Context context, Handler main, Runnable redraw) {
        this.context = context;
        this.main = main;
        this.redraw = redraw;
    }

    void start(int width, int height) {
        if (failed || width <= 0 || height <= 0) return;
        // Cap composition and readback costs independently of the launcher's resolution.
        float scale = Math.min(1f, 1080f / Math.max(width, height));
        int w = Math.max(1, Math.round(width * scale)), h = Math.max(1, Math.round(height * scale));
        if (reader != null && reader.getWidth() == w && reader.getHeight() == h) return;
        stop();
        int dpi = Math.max(120, Math.round(context.getResources().getDisplayMetrics().densityDpi * scale));
        try {
            reader = ImageReader.newInstance(w, h, PixelFormat.RGBA_8888, 2);
            ImageReader owner = reader;
            reader.setOnImageAvailableListener(this::present, main);
            display = context.getSystemService(DisplayManager.class).createVirtualDisplay(
                    "Wallpaper", w, h, dpi, reader.getSurface(), DisplayManager.VIRTUAL_DISPLAY_FLAG_OWN_CONTENT_ONLY
                            | DisplayManager.VIRTUAL_DISPLAY_FLAG_PRESENTATION);
            if (display == null) { fail(); return; }
            window = new Presentation(context, display.getDisplay(), android.R.style.Theme_Material_NoActionBar_Fullscreen);
            window.getWindow().addFlags(WindowManager.LayoutParams.FLAG_HARDWARE_ACCELERATED
                    | WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE | WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE);
            window.setOnDismissListener(d -> { if (reader == owner) fail(); });
            view = new WorkView(window.getContext(), false, true);
            window.setContentView(view);
            window.show();
            window.getWindow().setLayout(-1, -1);
            view.resumeWork();
        } catch (RuntimeException unavailable) { fail(); }
    }

    private void present(ImageReader owner) {
        if (owner != reader || view == null) return;
        if (view.failedWallpaper()) { fail(); return; }
        try (Image image = owner.acquireLatestImage()) {
            long now = SystemClock.uptimeMillis();
            if (image == null || !view.readyForWallpaper() || now - lastFrame < 30) return;
            Image.Plane plane = image.getPlanes()[0];
            int stride = plane.getRowStride(), rows = image.getHeight();
            if (plane.getPixelStride() != 4 || stride % 4 != 0 || stride < image.getWidth() * 4)
                throw new IllegalStateException("Invalid display format");
            if (frame == null || frame.getWidth() != stride / 4 || frame.getHeight() != rows)
                frame = Bitmap.createBitmap(stride / 4, rows, Bitmap.Config.ARGB_8888);
            ByteBuffer pixels = plane.getBuffer();
            // Some devices omit the trailing row padding in the mapped buffer.
            if (pixels.remaining() < stride * rows) {
                if (padded == null || padded.capacity() != stride * rows)
                    padded = ByteBuffer.allocateDirect(stride * rows);
                padded.clear();
                padded.put(pixels);
                padded.rewind();
                pixels = padded;
            }
            frame.copyPixelsFromBuffer(pixels);
            source.set(0, 0, image.getWidth(), rows);
            lastFrame = now;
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

    void touch(MotionEvent input, Rect surface) {
        if (view == null || !view.readyForWallpaper() || surface.isEmpty()) return;
        MotionEvent event = MotionEvent.obtain(input);
        try {
            // Preserve batched historical MOVE points and pointer IDs at the reduced display size.
            transform.setScale(view.getWidth() / (float) surface.width(), view.getHeight() / (float) surface.height());
            event.transform(transform);
            view.dispatchTouchEvent(event);
        } finally { event.recycle(); }
    }

    void cancelTouch() {
        if (view == null) return;
        long now = SystemClock.uptimeMillis();
        MotionEvent cancel = MotionEvent.obtain(now, now, MotionEvent.ACTION_CANCEL, 0, 0, 0);
        try { view.dispatchTouchEvent(cancel); }
        finally { cancel.recycle(); }
    }

    private void fail() {
        failed = true;
        stop();
        Toast.makeText(context, "这台设备暂时无法运行画布壁纸，请在应用内打开作品。", Toast.LENGTH_LONG).show();
        redraw.run();
    }

    void stop() {
        ImageReader owner = reader;
        reader = null;
        if (owner == null) return;
        if (view != null) {
            view.pauseWork();
            view.closeWork();
            view = null;
        }
        if (window != null) {
            try { window.dismiss(); }
            catch (IllegalArgumentException detached) { /* The display has been removed. */ }
            window = null;
        }
        if (display != null) {
            display.release();
            display = null;
        }
        owner.close();
        padded = null;
        lastFrame = 0;
    }

    void release() {
        stop();
        frame = null;
        source.setEmpty();
    }
}
