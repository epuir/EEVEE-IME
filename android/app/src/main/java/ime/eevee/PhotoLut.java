package ime.eevee;

import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.util.StringTokenizer;

/** An RGB .cube volume, red index varying fastest. Samples and domains are normalized sRGB. */
final class PhotoLut {
    static final int MAX_BYTES = 16 * 1024 * 1024;
    static final PhotoLut WARM = preset(0), COOL = preset(1), SILVER = preset(2);
    final int size;
    private final float[] rgb;
    private final float[] min = {0, 0, 0}, max = {1, 1, 1};

    private PhotoLut(int size) {
        this.size = size;
        rgb = new float[3 * size * size * size];
    }

    private static PhotoLut preset(int style) {
        PhotoLut table = new PhotoLut(17);
        int i = 0;
        for (int z = 0; z < 17; z++) for (int y = 0; y < 17; y++) for (int x = 0; x < 17; x++) {
            float r = x / 16f, g = y / 16f, b = z / 16f;
            float luma = .2126f * r + .7152f * g + .0722f * b;
            float shadow = (1 - luma) * (1 - luma);
            if (style == 0) {
                table.rgb[i++] = r * 1.03f + luma * .08f + .055f;
                table.rgb[i++] = g * .90f + luma * .1f + .028f;
                table.rgb[i++] = b * .82f + shadow * .12f;
            } else if (style == 1) {
                table.rgb[i++] = r * .94f - shadow * .08f;
                table.rgb[i++] = g * .94f + .07f;
                table.rgb[i++] = b * .96f + .075f + shadow * .08f;
            } else {
                float silver = luma * 1.15f - .075f;
                table.rgb[i++] = silver;
                table.rgb[i++] = silver;
                table.rgb[i++] = silver;
            }
        }
        return table;
    }

    int apply(int color) {
        float r = index((color >> 16) & 255, 0), g = index((color >> 8) & 255, 1), b = index(color & 255, 2);
        int x = Math.min((int) r, size - 2), y = Math.min((int) g, size - 2), z = Math.min((int) b, size - 2);
        int base = ((z * size + y) * size + x) * 3;
        float dr = r - x, dg = g - y, db = b - z;
        int result = color & 0xff000000;
        for (int c = 0; c < 3; c++) {
            float low = plane(base + c, dr, dg);
            float high = plane(base + c + size * size * 3, dr, dg);
            int value = Math.round((low + db * (high - low)) * 255);
            result |= Math.max(0, Math.min(255, value)) << (16 - c * 8);
        }
        return result;
    }

    private float index(int value, int channel) {
        float coord = (value / 255f - min[channel]) / (max[channel] - min[channel]);
        return Math.max(0f, Math.min(1f, coord)) * (size - 1);
    }

    private float plane(int base, float dr, float dg) {
        float a = rgb[base] + dr * (rgb[base + 3] - rgb[base]);
        base += size * 3;
        float b = rgb[base] + dr * (rgb[base + 3] - rgb[base]);
        return a + dg * (b - a);
    }

    static PhotoLut read(InputStream input) throws IOException {
        // Bound both total input and individual lines, including comments, before allocating strings.
        Parser parser = new Parser();
        byte[] buf = new byte[8192], line = new byte[1024];
        int used = 0, total = 0;
        for (int n; (n = input.read(buf)) != -1;) {
            total += n;
            if (n == 0 || total > MAX_BYTES || Thread.currentThread().isInterrupted()) throw new IOException();
            for (int j = 0; j < n; j++) {
                byte c = buf[j];
                if (c == '\n' || c == '\r') {
                    if (used > 0) parser.line(line, used);
                    used = 0;
                } else {
                    if (used >= line.length || c == 0) throw new IOException();
                    line[used++] = c;
                }
            }
        }
        if (used > 0) parser.line(line, used);
        return parser.finish();
    }

    private static final class Parser {
        PhotoLut table;
        int count;
        boolean hasMin, hasMax;
        final float[] lo = {0, 0, 0}, hi = {1, 1, 1};

        void line(byte[] bytes, int length) throws IOException {
            String value = new String(bytes, 0, length, StandardCharsets.UTF_8);
            if (value.startsWith("\ufeff")) value = value.substring(1);
            int comment = value.indexOf('#');
            if (comment >= 0) value = value.substring(0, comment);
            StringTokenizer tokens = new StringTokenizer(value);
            if (!tokens.hasMoreTokens()) return;
            String first = tokens.nextToken();
            try {
                switch (first) {
                    case "TITLE" -> {
                        if (count != 0) throw new IOException();
                    }
                    case "LUT_3D_SIZE" -> {
                        if (table != null || tokens.countTokens() != 1) throw new IOException();
                        int size = Integer.parseInt(tokens.nextToken());
                        if (size < 2 || size > 65) throw new IOException();
                        table = new PhotoLut(size);
                    }
                    case "DOMAIN_MIN", "DOMAIN_MAX" -> {
                        boolean lower = first.equals("DOMAIN_MIN");
                        if (count != 0 || tokens.countTokens() != 3 || (lower ? hasMin : hasMax))
                            throw new IOException();
                        float[] domain = lower ? lo : hi;
                        for (int i = 0; i < 3; i++) domain[i] = number(tokens.nextToken());
                        if (lower) hasMin = true; else hasMax = true;
                    }
                    case "LUT_3D_INPUT_RANGE" -> {
                        if (count != 0 || hasMin || hasMax || tokens.countTokens() != 2) throw new IOException();
                        lo[0] = lo[1] = lo[2] = number(tokens.nextToken());
                        hi[0] = hi[1] = hi[2] = number(tokens.nextToken());
                        hasMin = hasMax = true;
                    }
                    default -> {
                        if (table == null || count >= table.rgb.length || tokens.countTokens() != 2)
                            throw new IOException();
                        table.rgb[count++] = number(first);
                        table.rgb[count++] = number(tokens.nextToken());
                        table.rgb[count++] = number(tokens.nextToken());
                    }
                }
            } catch (NumberFormatException malformed) {
                throw new IOException(malformed);
            }
        }

        PhotoLut finish() throws IOException {
            if (table == null || count != table.rgb.length) throw new IOException();
            for (int i = 0; i < 3; i++) {
                if (lo[i] >= hi[i]) throw new IOException();
                table.min[i] = lo[i];
                table.max[i] = hi[i];
            }
            return table;
        }

        private static float number(String text) throws IOException {
            if (text.length() > 32) throw new IOException();
            float n = Float.parseFloat(text);
            if (!Float.isFinite(n) || Math.abs(n) > 65536) throw new IOException();
            return n;
        }
    }
}
