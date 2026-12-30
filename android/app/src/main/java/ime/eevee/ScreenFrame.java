package ime.eevee;

import android.app.KeyguardManager;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Insets;
import android.graphics.Paint;
import android.graphics.Rect;
import android.os.Build;
import android.util.DisplayMetrics;
import android.view.Display;
import android.view.View;
import android.view.WindowInsets;
import android.view.WindowManager;

import java.nio.ByteBuffer;

/** Only the visible strip above the IME is retained, regardless of capture source. */
final class ScreenFrame {
    // Keep phone-sized text at native resolution. Bound both dimensions and RGBA memory on tablets.
    private static final int MAX_EDGE = 3200;
    private static final int MAX_PIXELS = 3_600_000;
    final int width, height, density, top, bottom, rotation;
    private final int nativeWidth, nativeHeight, statusBar, keyboardTop;

    static double scaleFor(int w, int h) {
        return Math.min(1.0, Math.min((double) MAX_EDGE / Math.max(w, h),
                Math.sqrt(MAX_PIXELS / ((double) w * h))));
    }

    ScreenFrame(int w, int h, int dpi, int inset, int keyboardY, int rotation) {
        nativeWidth = w;
        nativeHeight = h;
        statusBar = inset;
        keyboardTop = keyboardY;
        double scale = scaleFor(w, h);
        width = Math.max(1, (int) Math.floor(w * scale));
        height = Math.max(1, (int) Math.floor(h * scale));
        density = Math.max(1, (int) Math.round(dpi * scale));
        top = (int) Math.ceil((double) inset * height / h);
        bottom = (int) Math.floor((double) keyboardY * height / h);
        this.rotation = rotation;
    }

    @SuppressWarnings("deprecation") // Projection coordinates include system bars even when the IME is inset.
    static ScreenFrame above(View panel) {
        if (panel == null || !panel.isShown() || !panel.isLaidOut() || panel.getHeight() == 0
                || !panel.getContext().getSystemService(android.os.PowerManager.class).isInteractive()
                || panel.getContext().getSystemService(KeyguardManager.class).isKeyguardLocked()) return null;
        Display display = panel.getDisplay();
        if (display == null || display.getDisplayId() != Display.DEFAULT_DISPLAY) return null;
        DisplayMetrics metrics = new DisplayMetrics();
        display.getRealMetrics(metrics);
        int[] xy = new int[2];
        panel.getLocationOnScreen(xy);
        WindowInsets insets = panel.getRootWindowInsets();
        int status = 0;
        if (Build.VERSION.SDK_INT >= 30) {
            // The IME's own window starts below the cutout, so its inset can be zero.
            insets = panel.getContext().getSystemService(WindowManager.class)
                    .getMaximumWindowMetrics().getWindowInsets();
            Insets bars = insets.getInsetsIgnoringVisibility(WindowInsets.Type.statusBars() | WindowInsets.Type.displayCutout());
            status = bars.top;
        } else if (insets != null) {
            status = insets.getStableInsetTop();
        }
        if (Build.VERSION.SDK_INT >= 29 && display.getCutout() != null) {
            status = Math.max(status, display.getCutout().getSafeInsetTop());
        }
        if (status == 0) status = Math.round(24 * metrics.density);
        int bottom = xy[1];
        if (bottom <= status + 32 || bottom >= metrics.heightPixels) return null;
        return new ScreenFrame(metrics.widthPixels, metrics.heightPixels, metrics.densityDpi,
                status, bottom, display.getRotation());
    }

    boolean matches(ScreenFrame other) {
        return other != null && width == other.width && height == other.height && top == other.top
                && bottom == other.bottom && rotation == other.rotation && density == other.density
                && nativeWidth == other.nativeWidth && nativeHeight == other.nativeHeight
                && statusBar == other.statusBar && keyboardTop == other.keyboardTop;
    }

    Bitmap crop(Bitmap raw) {
        if (raw.getWidth() != nativeWidth || raw.getHeight() != nativeHeight || statusBar < 0
                || keyboardTop > nativeHeight || bottom <= top) return null;
        Bitmap preview = Bitmap.createBitmap(width, bottom - top, Bitmap.Config.ARGB_8888);
        new Canvas(preview).drawBitmap(raw, new Rect(0, statusBar, nativeWidth, keyboardTop),
                new Rect(0, 0, width, bottom - top), new Paint(Paint.FILTER_BITMAP_FLAG));
        return preview;
    }

    Bitmap crop(ByteBuffer pixels, int rowStride, int pixelStride) {
        if (pixelStride != 4 || rowStride < width * 4 || rowStride % 4 != 0
                || top < 0 || bottom > height || bottom <= top || (long) bottom * rowStride > pixels.limit()) {
            throw new IllegalArgumentException("Invalid screenshot plane");
        }
        // ImageReader can append padding to every row. Never copy the status bar or keyboard.
        ByteBuffer rows = pixels.duplicate();
        rows.position(top * rowStride).limit(bottom * rowStride);
        Bitmap padded = Bitmap.createBitmap(rowStride / 4, bottom - top, Bitmap.Config.ARGB_8888);
        padded.copyPixelsFromBuffer(rows);
        if (width == padded.getWidth()) return padded;
        Bitmap image = Bitmap.createBitmap(padded, 0, 0, width, padded.getHeight());
        padded.recycle();
        return image;
    }

    // Protected surfaces are normally returned as black. A blank frame is never useful as context.
    static boolean isBlank(Bitmap image) {
        int w = image.getWidth(), h = image.getHeight();
        int first = image.getPixel(0, 0) & 0xffffff;
        for (int y = 0; y < h; y += Math.max(1, h / 90)) {
            for (int x = 0; x < w; x += Math.max(1, w / 64)) {
                if ((image.getPixel(x, y) & 0xffffff) != first) return false;
            }
        }
        return true;
    }

    // A chat normally contains high-contrast strokes on multiple rows. This is just a
    // preview hint. A photo or almost empty page may legitimately have no sharp text.
    static boolean lacksDetail(Bitmap image) {
        int w = image.getWidth(), h = image.getHeight();
        if (w < 64 || h < 64) return false;
        int[] row = new int[w];
        int sharpRows = 0;
        for (int y = h / 16; y < h - h / 16; y += Math.max(1, h / 128)) {
            image.getPixels(row, 0, w, 0, y, w, 1);
            int previous = brightness(row[w / 32]);
            int edges = 0;
            for (int x = w / 32 + 1; x < w - w / 32; x++) {
                int value = brightness(row[x]);
                if (Math.abs(value - previous) >= 32 && ++edges >= 4) {
                    if (++sharpRows >= 2) return false;
                    break;
                }
                previous = value;
            }
        }
        return true;
    }

    private static int brightness(int pixel) {
        return (77 * ((pixel >> 16) & 255) + 150 * ((pixel >> 8) & 255) + 29 * (pixel & 255)) >> 8;
    }
}
