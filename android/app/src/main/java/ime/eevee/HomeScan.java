package ime.eevee;

import android.content.Context;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Rect;
import android.graphics.drawable.Drawable;
import android.net.Uri;

import java.io.IOException;
import java.io.InterruptedIOException;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.HashSet;
import java.util.List;

/** Local-only matching against the launchable components of the current user. No OCR or image uploads.
 *  The caller owns document grants and runs this on a cancellable worker. */
final class HomeScan {
    private static final int ICON = 80, WIDTH = 320;

    static HomeLayout scan(Context app, List<Uri> screenshots, List<LocalOpen.App> apps, HomeLayout template)
            throws IOException {
        if (screenshots.isEmpty() || screenshots.size() > 12) throw new IOException("请选择 1 至 12 张桌面截图。");
        Session session = new Session(app, apps, template);
        for (int i = 0; i < screenshots.size(); i++) {
            check();
            Bitmap image;
            try {
                image = PhotoImages.read(app.getContentResolver(), screenshots.get(i));
            } catch (IOException | RuntimeException error) {
                throw new IOException("无法读取第 " + (i + 1) + " 张图片，请重新选择。");
            }
            try { session.add(image); }
            finally { image.recycle(); }
        }
        return session.finish();
    }

    /** A caller may release each frame immediately after add. Nothing is written until finish. */
    static final class Session {
        private final Context app;
        private final Palette icons;
        private final HomeLayout template;
        private final List<Hit> hits = new ArrayList<>();
        private final HomeIconTheme.Builder theme = new HomeIconTheme.Builder();
        private int count;
        private boolean closed;

        Session(Context app, List<LocalOpen.App> apps, HomeLayout template) throws IOException {
            check();
            this.app = app.getApplicationContext();
            this.template = template.blank(1);
            icons = inventory(this.app, apps);
            if (icons.all.isEmpty()) throw new IOException("没有可匹配的应用图标，请手动添加。");
        }

        void add(Bitmap page) throws IOException {
            check();
            if (closed) throw new IOException("本次桌面识别已结束。");
            if (count >= 12) throw new IOException("最多识别 12 页桌面。");
            if (page == null || page.isRecycled()) throw new IOException("未取得桌面画面。");
            find(template, page, count, icons, hits, theme);
            count++;
        }

        HomeLayout finish() throws IOException {
            check();
            if (closed) throw new IOException("本次桌面识别已结束。");
            if (count == 0) throw new IOException("没有可识别的桌面画面。");
            closed = true;
            // Fit a common grid only after all pages (including sparse ones) have been seen.
            HomeLayout result = template.blank(count);
            theme.save(app, result, place(result, hits));
            HomeIconTheme.clean(app);
            return result;
        }
    }

    // Compare only the workspace. A change to one icon can be <1% of the screen, so a
    // full-screen mean or hash is too insensitive, while pixel equality fails on live wallpaper.
    private static final int COLS = 32, ROWS = 48, BLOCK = 4;

    static Fingerprint fingerprint(Bitmap page) {
        int w = page.getWidth(), h = page.getHeight();
        int width = COLS * BLOCK, height = ROWS * BLOCK;
        Bitmap sample = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888);
        int[] pixels = new int[width * height];
        try {
            // Exclude the changing status bar, page indicators, fixed dock and navigation.
            Rect workspace = new Rect(0, h * 7 / 100, w, h * 78 / 100);
            new Canvas(sample).drawBitmap(page, workspace, new Rect(0, 0, width, height),
                    new Paint(Paint.FILTER_BITMAP_FLAG));
            sample.getPixels(pixels, 0, width, 0, 0, width, height);
        } finally { sample.recycle(); }
        int[] blocks = new int[COLS * ROWS];
        for (int row = 0; row < ROWS; row++) for (int col = 0; col < COLS; col++) {
            int red = 0, green = 0, blue = 0, edges = 0;
            for (int y = 0; y < BLOCK; y++) for (int x = 0; x < BLOCK; x++) {
                int index = (row * BLOCK + y) * width + col * BLOCK + x;
                int c = pixels[index];
                red += c >> 16 & 255;
                green += c >> 8 & 255;
                blue += c & 255;
                if (x > 0) edges += distance(c, pixels[index - 1]);
                if (y > 0) edges += distance(c, pixels[index - width]);
            }
            int n = BLOCK * BLOCK;
            int detail = edges / (6 * BLOCK * (BLOCK - 1));
            blocks[row * COLS + col] = detail << 24 | red / n << 16 | green / n << 8 | blue / n;
        }
        return new Fingerprint(blocks);
    }

    private static int distance(int a, int b) {
        return Math.abs((a >> 16 & 255) - (b >> 16 & 255))
                + Math.abs((a >> 8 & 255) - (b >> 8 & 255)) + Math.abs((a & 255) - (b & 255));
    }

    static final class Fingerprint {
        private final int[] blocks;
        private Fingerprint(int[] blocks) { this.blocks = blocks; }

        boolean same(Fingerprint other) {
            if (other == null) return false;
            // Require an icon-sized cluster of colour/edge changes, not a badge or a few
            // animated pixels. Overlapping windows catch an icon straddling a tile boundary.
            int[] votes = new int[COLS / 2 * (ROWS / 2)];
            for (int i = 0; i < blocks.length; i++) {
                int a = blocks[i], b = other.blocks[i];
                int difference = distance(a, b) + 3 * Math.abs((a >>> 24) - (b >>> 24));
                if (difference < 84) continue;
                int score = difference >= 135 ? 2 : 1;
                int col = i % COLS / 2, row = i / COLS / 2;
                for (int y = Math.max(0, row - 1); y <= row; y++)
                    for (int x = Math.max(0, col - 1); x <= col; x++)
                        if ((votes[y * (COLS / 2) + x] += score) >= 8) return false;
            }
            return true;
        }
    }

    private static void check() throws InterruptedIOException {
        if (Thread.currentThread().isInterrupted()) throw new InterruptedIOException("已取消桌面识别。");
    }

    private static Palette inventory(Context app, List<LocalOpen.App> apps) throws IOException {
        Palette icons = new Palette();
        LauncherAppsStore.PublicIcons packages = new LauncherAppsStore.PublicIcons(app);
        Bitmap bitmap = Bitmap.createBitmap(ICON, ICON, Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(bitmap);
        Pixels pixels = new Pixels(ICON, ICON);
        try {
            for (LocalOpen.App item : apps) {
                check();
                try {
                    Drawable art = packages.load(item.component);
                    bitmap.eraseColor(0);
                    art.setBounds(0, 0, ICON, ICON);
                    art.draw(canvas);
                    pixels.read(bitmap);
                    Icon icon = new Icon(item, pixels);
                    if (icon.coarse.useful() && icon.fine.useful()) icons.all.add(icon);
                    // Launchers may normalize legacy icons into a smaller mark on a white plate.
                    if (art instanceof android.graphics.drawable.AdaptiveIconDrawable) continue;
                    for (int margin = 10; margin <= 15; margin += 5) {
                        bitmap.eraseColor(0xffffffff);
                        art.setBounds(margin, margin, ICON-margin, ICON-margin);
                        art.draw(canvas);
                        pixels.read(bitmap);
                        Icon plated = new Icon(item, pixels);
                        if (plated.coarse.useful() && plated.fine.useful()) icons.all.add(plated);
                    }
                } catch (PackageManager.NameNotFoundException | RuntimeException unavailable) {
                    // A launcher may disappear or have a hardware-only drawable. Never match a fallback icon.
                }
            }
        } finally { bitmap.recycle(); }
        return icons;
    }

    // Summed areas make every rectangular colour sample constant-time at any search scale.
    private static final class Pixels {
        final int w, h, stride;
        final int[] r, g, b, a;

        Pixels(int width, int height) {
            w = width;
            h = height;
            stride = w + 1;
            int n = stride * (h + 1);
            r = new int[n];
            g = new int[n];
            b = new int[n];
            a = new int[n];
        }

        void read(Bitmap bitmap) {
            int[] line = new int[w];
            for (int y = 0; y < h; y++) {
                bitmap.getPixels(line, 0, w, 0, y, w, 1);
                int sr = 0, sg = 0, sb = 0, sa = 0;
                for (int x = 0, i = (y + 1) * stride + 1; x < w; x++, i++) {
                    int c = line[x];
                    r[i] = r[i - stride] + (sr += c >> 16 & 255);
                    g[i] = g[i - stride] + (sg += c >> 8 & 255);
                    b[i] = b[i - stride] + (sb += c & 255);
                    a[i] = a[i - stride] + (sa += c >>> 24);
                }
            }
        }

        int mean(int[] plane, int left, int top, int right, int bottom) {
            int p = top * stride, q = bottom * stride;
            return (plane[q + right] - plane[q + left] - plane[p + right] + plane[p + left])
                    / ((right - left) * (bottom - top));
        }

        // Compare the interior so rounded masks, outlines and badge corners have less influence.
        void sample(int x, int y, int radius, int side, int[] out, boolean alpha) {
            int k = 0;
            for (int j = 0; j < side; j++) {
                int top = y - radius + 2 * radius * j / side, bottom = y - radius + 2 * radius * (j + 1) / side;
                for (int i = 0; i < side; i++) {
                    int left = x - radius + 2 * radius * i / side, right = x - radius + 2 * radius * (i + 1) / side;
                    out[k++] = alpha && mean(a, left, top, right, bottom) < 208 ? -1 : mean(r, left, top, right, bottom);
                    out[k++] = mean(g, left, top, right, bottom);
                    out[k++] = mean(b, left, top, right, bottom);
                }
            }
        }
    }

    private static final class Signature {
        final int[] rgb, offsets;
        final int count, threshold;
        Signature(Pixels pixels, int side) {
            rgb = new int[3 * side * side];
            offsets = new int[side * side];
            pixels.sample(ICON / 2, ICON / 2, ICON * 2 / 5, side, rgb, true);
            int n = 0;
            int[] average = new int[3];
            for (int k = 0; k < rgb.length; k += 3) {
                if (rgb[k] == -1) continue;
                offsets[n++] = k;
                for (int channel = 0; channel < 3; channel++) average[channel] += rgb[k + channel];
            }
            count = n;
            int detail = 0;
            for (int i = 0; i < count; i++) for (int channel = 0; channel < 3; channel++)
                detail += Math.abs(rgb[offsets[i] + channel] - average[channel] / count);
            // A solid wall or a plain patch of wallpaper should never win a low-contrast template.
            int channels = count * 3;
            threshold = detail < channels * 6 ? 0 : side == 4 ? Math.min(channels * 41, detail * 3 / 4 + channels * 6)
                    : Math.min(channels * 22, detail / 2 + channels * 2);
        }
        boolean useful() { return threshold > 0 && count >= offsets.length / 3; }

        float distance(int[] sample) {
            int error = 0;
            for (int i = 0; i < count; i++) {
                int k = offsets[i];
                error += Math.abs(rgb[k] - sample[k]) + Math.abs(rgb[k + 1] - sample[k + 1])
                        + Math.abs(rgb[k + 2] - sample[k + 2]);
                if (error >= threshold) return 1;
            }
            return (float) error / threshold;
        }
    }

    private static final class Icon {
        final LocalOpen.App entry;
        final String key;
        final Signature coarse, fine;
        final int red, green, blue;
        final boolean opaque, solid, round;
        Icon(LocalOpen.App entry, Pixels image) {
            this.entry = entry;
            key = entry.component.flattenToString();
            coarse = new Signature(image, 4);
            fine = new Signature(image, 8);
            red = image.mean(image.r, 16, 16, 64, 64);
            green = image.mean(image.g, 16, 16, 64, 64);
            blue = image.mean(image.b, 16, 16, 64, 64);
            opaque = image.mean(image.a, 16, 16, 64, 64) > 240;
            solid = opaque && image.mean(image.a, 8, 12, 72, 68) > 242;
            round = image.mean(image.a, 8, 8, 16, 16) < 232;
        }
    }

    // A quantized mean-colour lookup avoids comparing each patch to every installed icon.
    // Keep partially transparent icons in every bin because the wallpaper affects their average.
    private static final class Palette {
        final List<Icon> all = new ArrayList<>();
        private final Icon[][] bins = new Icon[512][];

        Icon[] near(int r, int g, int b) {
            int key = (r >> 5) * 64 + (g >> 5) * 8 + (b >> 5);
            if (bins[key] != null) return bins[key];
            int red = (r & 224) + 16, green = (g & 224) + 16, blue = (b & 224) + 16;
            List<Icon> candidates = new ArrayList<>();
            for (Icon icon : all) {
                if (!icon.opaque || Math.abs(icon.red - red) + Math.abs(icon.green - green)
                        + Math.abs(icon.blue - blue) <= 135 + 3 * 16) candidates.add(icon);
            }
            return bins[key] = candidates.toArray(new Icon[0]);
        }
    }

    private static final class Hit {
        final Icon icon;
        final int page, column;
        int x, y, radius;
        float error, height;
        Hit(Icon icon, int page, int column, int x, int y, int radius, float error) {
            this.icon = icon;
            this.page = page;
            this.column = column;
            this.x = x;
            this.y = y;
            this.radius = radius;
            this.error = error;
        }

        void refine(Pixels pixels, int[] patch) {
            int cx = x, cy = y, base = radius;
            error = 1;
            for (int r = base - 2; r <= base + 2; r++)
                for (int ty = cy - 2; ty <= cy + 2; ty++)
                    for (int tx = cx - 2; tx <= cx + 2; tx++) {
                        if (tx < r || ty < r || tx + r > pixels.w || ty + r > pixels.h) continue;
                        pixels.sample(tx, ty, r, 8, patch, false);
                        float score = icon.fine.distance(patch);
                        if (score < error) {
                            error = score;
                            x = tx;
                            y = ty;
                            radius = r;
                            height = (float) ty / pixels.h;
                        }
                    }
        }
    }

    private static void find(HomeLayout layout, Bitmap image, int page, Palette icons, List<Hit> hits,
                             HomeIconTheme.Builder theme)
            throws IOException {
        int w = image.getWidth(), h = image.getHeight();
        if (w < 180 || h <= w || h > 3L * w)
            throw new IOException("第 " + (page + 1) + " 张请使用完整的竖屏桌面截图。");
        Bitmap scaled = Bitmap.createScaledBitmap(image, WIDTH, Math.round((float) h * WIDTH / w), true);
        Pixels pixels = new Pixels(scaled.getWidth(), scaled.getHeight());
        pixels.read(scaled);
        if (scaled != image) scaled.recycle();
        boolean pixel = layout.style == HomeStyle.PIXEL;
        int split = Math.round(pixels.h * (layout.dockCount == 0 ? .93f : pixel ? .765f : .832f));
        if (page == 0 || !layout.searchBar) detectSearch(layout, pixels);
        int before = hits.size();
        search(pixels, icons, hits, page, layout.cols, Math.round(.063f * pixels.h), split);
        if (layout.dockCount != 0)
            search(pixels, icons, hits, -1, layout.dockCount, split, Math.round((pixel ? .91f : .95f) * pixels.h));
        if (theme == null) return;
        int[] patch = new int[3 * 64];
        for (int i = before; i < hits.size(); i++) {
            check();
            Hit hit = hits.get(i);
            if (!hit.icon.solid || hit.error > .75f) continue;
            pixels.sample(hit.x, hit.y, hit.radius, 8, patch, false);
            if (badge(hit.icon.fine.rgb, patch)) continue;
            // The sampling square spans 80% of the drawable. Keep a small safety inset so
            // neither the wallpaper nor the shadow just outside the icon is reproduced.
            float corner = hit.icon.round ? .5f : (float) layout.style.corner / layout.style.size;
            theme.capture(hit.icon.key, hit.error, image, (float) hit.x * w / WIDTH,
                    (float) hit.y * h / pixels.h, 2.28f * hit.radius * w / WIDTH, corner);
        }
    }

    // A notification badge can leave the overall icon similarity high. Avoid freezing a
    // count or a dot in the saved art when the top-right mark differs from the installed one.
    private static boolean badge(int[] original, int[] sample) {
        for (int row = 0; row < 2; row++) for (int col = 5; col < 8; col++) {
            int k = (row * 8 + col) * 3;
            if (original[k] == -1) continue;
            int r = sample[k] - original[k], g = sample[k + 1] - original[k + 1];
            int b = sample[k + 2] - original[k + 2];
            if (Math.abs(r) + Math.abs(g) + Math.abs(b) > 180 || r - Math.max(g, b) > 60) return true;
        }
        return false;
    }

    // Sweep narrow vertical strips instead of assuming a particular status bar or text baseline.
    // Keep two different app candidates per neighbourhood, then reject ambiguous fine matches.
    private static void search(Pixels screen, Palette icons, List<Hit> hits, int page,
                               int columns, int top, int bottom) throws IOException {
        int[] patch = new int[3 * 64];
        for (int col = 0; col < columns; col++) {
            int cx = (col * 2 + 1) * WIDTH / (columns * 2);
            // Some docks group a short row around the centre, or inset the ends independently.
            int reach = columns == 2 ? 48 : columns == 3 ? 28 : page == -1 ? 16 : 12;
            for (int start = top; start < bottom; start += 20) {
                check();
                Hit first = null, second = null;
                int delta = page < 0 ? 2 : 4;
                for (int y = start; y < Math.min(start + 20, bottom); y += delta)
                    for (int x = cx - reach; x <= cx + reach; x += delta)
                        for (int r = 12; r <= 24; r += 3) {
                            if (x < r || y < r || x + r > WIDTH || y + r > screen.h) continue;
                            int s = r * 3 / 4;
                            int red = screen.mean(screen.r, x-s, y-s, x+s, y+s);
                            int green = screen.mean(screen.g, x-s, y-s, x+s, y+s);
                            int blue = screen.mean(screen.b, x-s, y-s, x+s, y+s);
                            Icon[] candidates = icons.near(red, green, blue);
                            if (candidates.length == 0) continue;
                            screen.sample(x, y, r, 4, patch, false);
                            for (Icon icon : candidates) {
                                float score = icon.coarse.distance(patch);
                                if (score >= 1 || second != null && score >= second.error) continue;
                                if (first == null || score < first.error) {
                                    // Only the alternate renderings of this exact inventory entry
                                    // count as one candidate. Ambiguous launch entries stay blank.
                                    if (first != null && first.icon.entry != icon.entry) second = first;
                                    first = new Hit(icon, page, col, x, y, r, score);
                                } else if (first.icon.entry != icon.entry)
                                    second = new Hit(icon, page, col, x, y, r, score);
                            }
                        }
                if (first == null) continue;
                first.refine(screen, patch);
                if (second != null) {
                    second.refine(screen, patch);
                    if (second.error < first.error) {
                        Hit swap = second;
                        second = first;
                        first = swap;
                    }
                    if (second.error < 1 && second.error - first.error < .17f) continue;
                }
                if (first.error < 1 && (first.height < .25f || first.height > .72f)
                        && onWideBar(screen, first.y)) continue;
                if (first.error < 1) hits.add(first);
            }
        }
    }

    private static void detectSearch(HomeLayout layout, Pixels screen) {
        for (int y = screen.h * 6 / 100; y < screen.h * .24f; y++) {
            if (!wideBar(screen, y)) continue;
            layout.searchBar = true;
            layout.searchTop = true;
            return;
        }
        for (int y = screen.h * 73 / 100; y < screen.h * .94f; y++) {
            if (!wideBar(screen, y) && !(y < screen.h * .844f && compactBar(screen, y))) continue;
            layout.searchBar = true;
            layout.searchTop = false;
            return;
        }
    }

    // A search field can contain the exact launcher drawable. Look for its two long,
    // continuous horizontal edges across the screen before accepting a mark.
    private static boolean onWideBar(Pixels screen, int y) {
        // The icon at the end of a search bar may sit off-centre inside the surrounding frame.
        for (int offset=0;offset<=12;offset++)
            if (wideBar(screen,y+offset) || (offset>0 && wideBar(screen,y-offset))) return true;
        return false;
    }

    private static boolean wideBar(Pixels screen, int y) {
        int top = barEdge(screen, y, -1);
        return top != 0 && barEdge(screen, y, 1) == -top;
    }

    private static int barEdge(Pixels screen, int y, int direction) {
        for (int step=10; step<=30; step++) {
            int row = y + step*direction, rises=0, falls=0;
            if (row<2 || row+2>screen.h) break;
            for (int x=WIDTH/10; x<WIDTH*9/10; x+=8) {
                int difference = screen.mean(screen.g,x,row-2,x+8,row) - screen.mean(screen.g,x,row,x+8,row+2);
                if (difference>38) rises++;
                if (difference< -38) falls++;
            }
            if (Math.max(rises,falls)>24) return rises > falls ? 1 : -1;
        }
        return 0;
    }

    // HyperOS often has only a short centred pill between the last row and the dock.
    // Require similarly shaded insets on all four edges and lettering across its middle.
    private static boolean compactBar(Pixels s, int y) {
        int x = WIDTH / 2;
        for (int r = 8; r <= 15; r++) {
            int top = s.mean(s.g, x-10, y-r, x+10, y-r+3);
            int bottom = s.mean(s.g, x-10, y+r-3, x+10, y+r);
            if (Math.abs(top - bottom) > 28) continue;
            int sign = top < 128 ? 1 : -1;
            if (sign * (s.mean(s.g, x-10, y-r-5, x+10, y-r-2) - top) < 22
                    || sign * (s.mean(s.g, x-10, y+r+2, x+10, y+r+5) - bottom) < 22) continue;
            for (int w = Math.max(19, r*2 - 3); w <= 38; w++) {
                int left = s.mean(s.g, x-w, y-3, x-w+3, y+3);
                int right = s.mean(s.g, x+w-3, y-3, x+w, y+3);
                if (Math.abs(top-left) > 26 || Math.abs(top-right) > 26
                        || sign * (s.mean(s.g, x-w-5, y-3, x-w-2, y+3) - left) < 18
                        || sign * (s.mean(s.g, x+w+2, y-3, x+w+5, y+3) - right) < 18) continue;
                int ink = 0;
                for (int dx = -w+4; dx < w-4; dx += 2) {
                    for (int dy = -r/2; dy <= r/2; dy += 2)
                        if (sign * (s.mean(s.g, x+dx, y+dy, x+dx+2, y+dy+2) - top) > 60) {
                            ink++;
                            break;
                        }
                }
                if (ink >= w / 3) return true;
            }
        }
        return false;
    }

    private static HashSet<String> place(HomeLayout layout, List<Hit> hits) {
        boolean xiaomi = layout.style == HomeStyle.XIAOMI;
        float start = xiaomi ? .066f : .055f;
        float end = layout.dockCount == 0 ? .94f : layout.style == HomeStyle.PIXEL ? .74f : xiaomi ? .76f : .80f;
        float step = (end - start) / layout.rows;
        float first = start + step * .5f, spacing = step, loss = Float.MAX_VALUE;
        // Fit one grid across all pages, including sparse pages and blank rows. Favour the preset
        // when the evidence is weak, e.g. only one icon or a large widget in the upper half.
        for (int a = -8; a <= 8; a++) for (int b = -10; b <= 10; b++) {
            float origin = start + (.5f + a * .05f) * step;
            float gap = step * (1 + (b - a) * .05f / (layout.rows - 1));
            float cost = (a * a + b * b) * .065f;
            for (Hit hit : hits) {
                if (hit.page < 0) continue;
                float row = (hit.height - origin) / gap;
                float error = row - Math.max(0, Math.min(layout.rows - 1, Math.round(row)));
                cost += Math.min(1f, error * error * 25) * (1 - hit.error * .6f);
            }
            if (cost < loss) {
                first = origin;
                spacing = gap;
                loss = cost;
            }
        }
        hits.sort(Comparator.comparingInt((Hit hit) -> hit.page < 0 ? 0 : 1).thenComparingDouble(hit -> hit.error));
        HashSet<String> placed = new HashSet<>();
        for (Hit hit : hits) {
            int row = Math.round((hit.height - first) / spacing);
            if (hit.page >= 0 && (row < 0 || row >= layout.rows ||
                    Math.abs(hit.height - first - row * spacing) > .36f * spacing)) continue;
            HomeLayout.Cell[] slots = hit.page < 0 ? layout.dock : layout.pages.get(hit.page);
            int index = hit.page < 0 ? hit.column : row * layout.cols + hit.column;
            if (slots[index] == null && placed.add(hit.icon.key)) slots[index] = new HomeLayout.Cell(hit.icon.key);
        }
        return placed;
    }

    static HomeLayout match(Context context, Bitmap image, List<LocalOpen.App> apps, HomeLayout template)
            throws IOException {
        return match(context, image, apps, template, null);
    }

    static HomeLayout match(Context context, Bitmap image, List<LocalOpen.App> apps, HomeLayout template,
                            HomeIconTheme.Builder theme) throws IOException {
        HomeLayout layout = template.blank(1);
        List<Hit> hits = new ArrayList<>();
        find(layout, image, 0, inventory(context, apps), hits, theme);
        HashSet<String> placed = place(layout, hits);
        if (theme != null) theme.save(context, layout, placed);
        return layout;
    }
}
