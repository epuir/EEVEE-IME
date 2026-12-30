package ime.eevee;

import android.graphics.Bitmap;
import android.graphics.Color;

import java.util.concurrent.CancellationException;

/** Immutable render request. Work always starts with the original, never the previous preview. */
final class PhotoFilters {
    final int from, to, radius, block, ink, strength;
    final PhotoLut lut;

    PhotoFilters(int from, int to, int radius, PhotoLut lut, int block, int ink, int strength) {
        this.from = from;
        this.to = to;
        this.radius = radius;
        this.lut = lut;
        this.block = block;
        this.ink = ink;
        this.strength = strength;
    }

    Bitmap render(Bitmap source) {
        int w = source.getWidth(), h = source.getHeight();
        int[] pixels = new int[w * h];
        source.getPixels(pixels, 0, w, 0, 0, w, h);
        float[] hsv = new float[3];
        if (strength > 0) {
            if (radius > 0 || lut != null) {
                for (int i = 0; i < pixels.length; i++) {
                    if ((i & 4095) == 0) checkCancelled();
                    int color = pixels[i];
                    if (Color.alpha(color) == 0) continue;
                    if (radius > 0 && from != to) color = shift(color, hsv);
                    pixels[i] = lut == null ? color : lut.apply(color);
                }
            }
            if (block >= 2) pixelate(pixels, w, h);
            if (ink > 0) comic(pixels, w, h);
            if (strength < 100) {
                int[] row = new int[w];
                for (int y = 0; y < h; y++) {
                    checkCancelled();
                    source.getPixels(row, 0, w, 0, y, w, 1);
                    for (int x = 0; x < w; x++) {
                        int p = y * w + x;
                        pixels[p] = mix(row[x], pixels[p], strength);
                    }
                }
            }
        }
        checkCancelled();
        return Bitmap.createBitmap(pixels, w, h, Bitmap.Config.ARGB_8888);
    }

    private static void checkCancelled() {
        if (Thread.currentThread().isInterrupted()) throw new CancellationException();
    }

    private int shift(int color, float[] hsv) {
        Color.colorToHSV(color, hsv);
        float distance = Math.abs(hsv[0] - from);
        distance = Math.min(distance, 360 - distance);
        if (distance >= radius || hsv[1] < .04f) return color;
        // Keep hue variation within the band. Feather only its outer third across the 0° seam too.
        hsv[0] = (hsv[0] + 360 + to - from) % 360;
        int shifted = Color.HSVToColor(Color.alpha(color), hsv);
        float t = Math.min(1, (radius - distance) * 3 / radius);
        return t == 1 ? shifted : mix(color, shifted, Math.round(100 * t * t * (3 - 2 * t)));
    }

    private static int mix(int a, int b, int percent) {
        int result = a & 0xff000000;
        for (int shift = 0; shift <= 16; shift += 8) {
            int u = (a >> shift) & 255, v = (b >> shift) & 255;
            result |= ((u * (100 - percent) + v * percent + 50) / 100) << shift;
        }
        return result;
    }

    private void pixelate(int[] pixels, int w, int h) {
        for (int y = 0; y < h; y += block) {
            checkCancelled();
            for (int x = 0; x < w; x += block) {
                int right = Math.min(w, x + block), bottom = Math.min(h, y + block);
                int sum = 0, r = 0, g = 0, b = 0;
                for (int j = y; j < bottom; j++) for (int i = x; i < right; i++) {
                    int c = pixels[j * w + i], a = Color.alpha(c);
                    sum += a;
                    r += Color.red(c) * a;
                    g += Color.green(c) * a;
                    b += Color.blue(c) * a;
                }
                if (sum == 0) continue;
                int rgb = Color.rgb(r / sum, g / sum, b / sum) & 0xffffff;
                for (int j = y; j < bottom; j++) for (int i = x; i < right; i++) {
                    int pos = j * w + i;
                    pixels[pos] = (pixels[pos] & 0xff000000) | rgb;
                }
            }
        }
    }

    private void comic(int[] pixels, int w, int h) {
        byte[] light = new byte[pixels.length];
        for (int i = 0; i < pixels.length; i++) {
            int c = pixels[i];
            light[i] = (byte) ((54 * Color.red(c) + 183 * Color.green(c) + 19 * Color.blue(c)) >> 8);
        }
        for (int y = 0; y < h; y++) {
            checkCancelled();
            for (int x = 0; x < w; x++) {
                int i = y * w + x, c = pixels[i];
                int dx = (light[x == 0 ? i : i - 1] & 255) - (light[x == w - 1 ? i : i + 1] & 255);
                int dy = (light[y == 0 ? i : i - w] & 255) - (light[y == h - 1 ? i : i + w] & 255);
                int edge = Math.max(0, Math.min(100, (Math.abs(dx) + Math.abs(dy) - 20) * 2));
                int flat = Color.rgb(tone(Color.red(c)), tone(Color.green(c)), tone(Color.blue(c)));
                pixels[i] = mix(c, mix(flat, 0xff1b182a, edge), ink);
            }
        }
    }

    private static int tone(int c) { return Math.round(Math.round(c * (7f / 255)) * (255f / 7)); }
}
