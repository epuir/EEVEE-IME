package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.drawable.Drawable;
import android.net.Uri;
import android.os.Handler;
import android.os.Looper;
import android.widget.ImageView;

import java.io.IOException;
import java.io.InterruptedIOException;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.FutureTask;
import java.util.concurrent.TimeUnit;

/** Synthetic fixtures use an actual installed launch target, not an image from a personal device. */
final class HomeScanChecks {
    static void run(Context app) throws Exception {
        ComponentName component = new ComponentName(app, MainActivity.class);
        LocalOpen.App entry = new LocalOpen.App("伊布", component);
        List<LocalOpen.App> apps = Collections.singletonList(entry);
        Drawable icon = app.getPackageManager().getActivityIcon(component);
        String key = component.flattenToString();
        HomeLayout template = HomeLayout.create(HomeStyle.XIAOMI).resized(4, 6, 4);
        streaming(app, apps, template, icon, key);
        Bitmap shot = Bitmap.createBitmap(640, 1424, Bitmap.Config.ARGB_8888);
        try {
            Canvas canvas = new Canvas(shot);
            shot.eraseColor(0xff233450);
            HomeLayout blank = HomeScan.match(app, shot, apps, template);
            expect(blank, -1, -1, key);
            if (blank.searchBar) throw new AssertionError("empty search");
            Paint bar = new Paint(Paint.ANTI_ALIAS_FLAG);
            bar.setColor(0xffffffff);
            canvas.drawRect(24,132,616,232,bar);
            draw(canvas, icon, 92, 182, 84);
            HomeLayout top = HomeScan.match(app, shot, apps, template);
            expect(top, -1, -1, key);
            if (!top.searchBar || !top.searchTop) throw new AssertionError("top search");
            shot.eraseColor(0xff233450);
            canvas.drawRect(24,128,616,238,bar);
            draw(canvas, icon, 92, 169, 78);
            expect(HomeScan.match(app, shot, apps, template), -1, -1, key);
            shot.eraseColor(0xff233450);
            HomeLayout kept = HomeScan.match(app, shot, apps, top);
            if (!kept.searchBar || !kept.searchTop) throw new AssertionError("lost search preference");
            // Equivalent to a 1200 × 2670 portrait page with system bars and a search box before the dock.
            draw(canvas, icon, 388, 837, 90);
            canvas.drawRoundRect(270, 1116, 370, 1164, 24, 24, bar);
            bar.setColor(0xff0c1829);
            bar.setTextSize(22);
            canvas.drawText("搜索", 309, 1148, bar);
            bar.setStyle(Paint.Style.STROKE);
            bar.setStrokeWidth(3);
            canvas.drawCircle(295, 1138, 8, bar);
            canvas.drawLine(301, 1144, 307, 1150, bar);
            HomeLayout page = HomeScan.match(app, shot, apps, template, new HomeIconTheme.Builder());
            checkTheme(app, page, entry);
            if (!page.searchBar || page.searchTop) throw new AssertionError("compact search");
            expect(page, 18, -1, key);
            expect(template, -1, -1, key);
            draw(canvas, icon, 546, 1266, 90);
            expect(HomeScan.match(app, shot, apps, template), -1, 3, key);
            // Two indistinguishable launcher icons must never be silently assigned.
            List<LocalOpen.App> twins = Arrays.asList(entry, new LocalOpen.App("重复", component));
            expect(HomeScan.match(app, shot, twins, template), -1, -1, key);

            shot.eraseColor(0xff233450);
            draw(canvas, icon, 388, 837, 90);
            bar.setStyle(Paint.Style.FILL);
            bar.setColor(0xffff1122);
            canvas.drawCircle(413, 812, 13, bar);
            HomeLayout badge = HomeScan.match(app, shot, apps, template, new HomeIconTheme.Builder());
            if (badge.themed) {
                HomeIconTheme.prune(app, badge.themeId);
                throw new AssertionError("notification badge saved");
            }

            shot.eraseColor(0xff1d3249);
            draw(canvas, icon, 92, 1266, 90);
            expect(HomeScan.match(app, shot, apps, template.resized(4, 6, 5)), -1, 0, key);

            shot.eraseColor(0xffe3dcad);
            draw(canvas, icon, 320, 552, 80);
            expect(HomeScan.match(app, shot, apps, HomeLayout.create(HomeStyle.PIXEL)), 12, -1, key);
        } finally { shot.recycle(); }

        Uri missing = Uri.parse("content://invalid.invalid/home");
        try {
            HomeScan.scan(app, Collections.nCopies(13, missing), apps, template);
            throw new AssertionError("too many pages");
        } catch (IOException expected) { /* rejected before decode */ }
        Thread.currentThread().interrupt();
        try {
            HomeScan.scan(app, Collections.singletonList(missing), apps, template);
            throw new AssertionError("scan ignored cancellation");
        } catch (InterruptedIOException expected) { /* not an unreadable input */ }
        finally { Thread.interrupted(); }
    }

    private static void streaming(Context app, List<LocalOpen.App> apps, HomeLayout template,
                                  Drawable icon, String key) throws IOException {
        HomeScan.Session scan = new HomeScan.Session(app, apps, template);
        try {
            scan.finish();
            throw new AssertionError("empty capture");
        } catch (IOException expected) { /* no pages yet */ }
        Bitmap frame = Bitmap.createBitmap(640, 1424, Bitmap.Config.ARGB_8888);
        try {
            Canvas canvas = new Canvas(frame);
            frame.eraseColor(0xff233450);
            HomeScan.Fingerprint blank = HomeScan.fingerprint(frame);
            scan.add(frame);
            if (frame.isRecycled()) throw new AssertionError("capture owned by caller");
            frame.eraseColor(0xff2b3755);
            Paint paint = new Paint();
            paint.setColor(0xffffffff);
            canvas.drawRect(0, 0, 640, 84, paint);
            canvas.drawRect(0, 1180, 640, 1424, paint);
            canvas.drawCircle(158, 302, 6, paint);
            if (!blank.same(HomeScan.fingerprint(frame))) throw new AssertionError("bars or ambient drift changed page");
            frame.eraseColor(0xff233450);
            draw(canvas, icon, 388, 837, 90);
            HomeScan.Fingerprint single = HomeScan.fingerprint(frame);
            if (blank.same(single) || single.same(blank)) throw new AssertionError("one icon missed");
            scan.add(frame);
            frame.eraseColor(0xff233450);
            draw(canvas, icon, 228, 837, 90);
            if (single.same(HomeScan.fingerprint(frame))) throw new AssertionError("one moved icon missed");
            frame.eraseColor(0xff233450);
            if (!blank.same(HomeScan.fingerprint(frame))) throw new AssertionError("page loop missed");
        } finally { frame.recycle(); }
        HomeLayout found = scan.finish();
        try {
            expect(found, -1, -1, key);
            HomeLayout.Cell cell = found.pages.get(1)[18];
            if (found.pages.size() != 2 || cell == null || !key.equals(cell.items.get(0))
                    || !found.themed || template.pages.size() != 1 || template.themed)
                throw new AssertionError("streaming capture lost page order, theme or original draft");
            try {
                scan.finish();
                throw new AssertionError("capture saved twice");
            } catch (IOException expected) { /* single use */ }
        } finally { HomeIconTheme.prune(app, found.themeId); }
    }

    private static void checkTheme(Context app, HomeLayout page, LocalOpen.App entry) throws Exception {
        String id = page.themeId, key = entry.component.flattenToString();
        if (!page.themed || !HomeIconTheme.valid(id)) throw new AssertionError("missing theme");
        try {
            HomeIconTheme.keep(page, id);
            HomeIconTheme.prune(app, id);
            Bitmap result = HomeIconTheme.read(app, id, key);
            if (result == null) throw new AssertionError("lost draft");
            int size = result.getWidth();
            if (size > 160 || size < 32 || size != result.getHeight() || result.getPixel(0,0) != 0
                    || (result.getPixel(size/2, size/2) >>> 24) != 255) throw new AssertionError("icon mask");
            checkCorrection(app, entry, id, result.getPixel(size/2, size/2));
            result.recycle();
            if (HomeIconTheme.read(app, id, key + "other") != null || HomeIconTheme.valid("../" + id))
                throw new AssertionError("invalid theme path or component");

            Handler main = new Handler(Looper.getMainLooper());
            LauncherAppsStore store = new LauncherAppsStore(app);
            CountDownLatch drawn = new CountDownLatch(2);
            Object recycled = new Object();
            FutureTask<ImageView[]> task = new FutureTask<>(() -> {
                ImageView[] views = new ImageView[3];
                views[2] = new ImageView(app);
                HomeIconTheme.bind(views[2], id, entry, store);
                views[2].setTag(recycled);
                views[2].setImageDrawable(null);
                for (int i = 0; i < 2; i++) {
                    boolean fallback = i == 1;
                    views[i] = new ImageView(app) {
                        @Override public void setImageBitmap(Bitmap icon) {
                            super.setImageBitmap(icon);
                            if (icon != null && (fallback ? getTag() == entry : icon.getWidth() == size))
                                drawn.countDown();
                        }
                    };
                    String theme = fallback ? java.util.UUID.randomUUID().toString() : id;
                    if (!HomeIconTheme.bind(views[i], theme, entry, store)) store.bind(views[i], entry);
                }
                return views;
            });
            main.post(task);
            try {
                ImageView[] views = task.get(5, TimeUnit.SECONDS);
                if (!drawn.await(5, TimeUnit.SECONDS))
                    throw new AssertionError("preview or system fallback");
                FutureTask<Boolean> bound = new FutureTask<>(() -> views[0].getTag() != entry
                        && views[1].getTag() == entry && views[2].getTag() == recycled
                        && views[2].getDrawable() == null);
                main.post(bound);
                if (!bound.get(5, TimeUnit.SECONDS)) throw new AssertionError("stale binding");
            } finally { main.post(store::close); }
        } finally {
            HomeIconTheme.keep(page, "");
            HomeIconTheme.prune(app, id);
        }
        if (HomeIconTheme.read(app, id, key) != null) throw new AssertionError("stale theme");
    }

    private static void checkCorrection(Context app, LocalOpen.App entry, String original, int center) throws IOException {
        LocalOpen.App other = new LocalOpen.App("测试", new ComponentName(app, HomeScanChecks.class));
        String key = entry.component.flattenToString(), second = other.component.flattenToString();
        Bitmap crop = Bitmap.createBitmap(240, 240, Bitmap.Config.ARGB_8888);
        String added = "", changed = "";
        try {
            crop.eraseColor(0xffde5b24);
            added = HomeIconTheme.override(app, original, other, crop);
            crop.eraseColor(0xff07b135);
            changed = HomeIconTheme.override(app, added, entry, crop);
            if (changed.equals(added) || added.equals(original) || original.equals(changed)
                    || HomeIconTheme.read(app, original, second) != null || crop.isRecycled())
                throw new AssertionError("in-place theme mutation");
            expectColor(app, original, key, center);
            expectColor(app, added, key, center);
            expectColor(app, added, second, 0xffde5b24);
            HomeIconTheme.prune(app, added);
            expectColor(app, changed, second, 0xffde5b24);
            expectColor(app, changed, key, 0xff07b135);
        } finally {
            crop.recycle();
            HomeIconTheme.prune(app, added);
            HomeIconTheme.prune(app, changed);
        }
    }

    private static void expectColor(Context app, String theme, String key, int color) {
        Bitmap tile = HomeIconTheme.read(app, theme, key);
        if (tile == null) throw new AssertionError("lost icon during correction");
        try {
            int n = tile.getWidth();
            if (n > 160 || tile.getPixel(n/2, n/2) != color || tile.getPixel(0,0) != 0)
                throw new AssertionError("wrong corrected icon");
        } finally { tile.recycle(); }
    }

    private static void draw(Canvas canvas, Drawable icon, int x, int y, int size) {
        icon.setBounds(x - size / 2, y - size / 2, x + size / 2, y + size / 2);
        icon.draw(canvas);
    }

    private static void expect(HomeLayout layout, int home, int dock, String key) {
        for (HomeLayout.Cell[] slots : new HomeLayout.Cell[][]{layout.pages.get(0), layout.dock}) {
            int expected = slots == layout.dock ? dock : home;
            for (int i = 0; i < slots.length; i++) {
                if (i == expected ? slots[i] == null || !key.equals(slots[i].items.get(0)) : slots[i] != null)
                    throw new AssertionError("desktop scan " + layout.style + ", expected slot " + expected + ", failed at " + i);
            }
        }
    }
}
