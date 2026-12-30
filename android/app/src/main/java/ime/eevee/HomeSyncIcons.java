package ime.eevee;

import android.content.Context;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.drawable.Drawable;
import android.os.SystemClock;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.nio.ByteBuffer;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.zip.CRC32;

/** Worker only. Persist small, local change detectors, never public icon bitmaps or app labels. */
final class HomeSyncIcons {
    private static final int EDGE = 24, BATCH = 128;
    private static final AtomicInteger cursor = new AtomicInteger();

    private HomeSyncIcons() {}

    private static Set<String> placed(HomeLayout layout) {
        Set<String> result = new LinkedHashSet<>();
        for (HomeLayout.Cell cell : layout.dock) if (cell != null) result.addAll(cell.items);
        for (HomeLayout.Cell[] page : layout.pages)
            for (HomeLayout.Cell cell : page) if (cell != null) result.addAll(cell.items);
        return result;
    }

    private static JSONObject parse(String raw) {
        if (raw == null || raw.isEmpty()) return new JSONObject();
        try { return new JSONObject(raw); }
        catch (JSONException invalid) { return new JSONObject(); }
    }

    static String fingerprints(Context app, HomeLayout layout, List<LocalOpen.App> apps, String before) {
        Set<String> placed = placed(layout);
        JSONObject previous = parse(before), next = new JSONObject();
        try {
            for (String key : placed) if (previous.has(key)) next.put(key, previous.getString(key));
        } catch (JSONException invalid) { return before; }
        ArrayList<LocalOpen.App> targets = new ArrayList<>();
        for (LocalOpen.App item : apps)
            if (placed.contains(item.component.flattenToString())) targets.add(item);
        if (targets.isEmpty() || Thread.currentThread().isInterrupted()) return next.toString();

        LauncherAppsStore.PublicIcons publicIcons = new LauncherAppsStore.PublicIcons(app);
        Bitmap icon = Bitmap.createBitmap(EDGE, EDGE, Bitmap.Config.ARGB_8888);
        try {
            Canvas canvas = new Canvas(icon);
            ByteBuffer bytes = ByteBuffer.allocate(icon.getByteCount());
            CRC32 crc = new CRC32();
            // Rotate through large workspaces without dropping the previous samples. A failed
            // or interrupted resource lookup must not invalidate a perfectly good crop.
            int size = targets.size(), start = cursor.get() % size;
            long deadline = SystemClock.elapsedRealtime() + 750;
            for (int i = 0; i < Math.min(BATCH, size); i++) {
                if (Thread.currentThread().isInterrupted() || SystemClock.elapsedRealtime() >= deadline) break;
                LocalOpen.App item = targets.get((start + i) % size);
                cursor.set((start + i + 1) % size);
                try {
                    Drawable art = publicIcons.load(item.component);
                    icon.eraseColor(0);
                    art.setBounds(0, 0, EDGE, EDGE);
                    art.draw(canvas);
                    bytes.clear();
                    icon.copyPixelsToBuffer(bytes);
                    crc.reset();
                    crc.update(bytes.array(), 0, bytes.position());
                    next.put(item.component.flattenToString(), Long.toHexString(crc.getValue()));
                } catch (PackageManager.NameNotFoundException | JSONException | RuntimeException ignored) {
                    // Some icon resources are hardware-only or unavailable during package updates.
                }
            }
            return next.toString();
        } finally { icon.recycle(); }
    }

    static int update(Context app, HomeLayout out, HomeLayout scan, String before, String now) throws IOException {
        JSONObject previous = parse(before), next = parse(now);
        Set<String> components = placed(out), changed = new HashSet<>();
        for (String key : components) {
            String old = previous.optString(key, ""), current = next.optString(key, "");
            if (!old.isEmpty() && !current.isEmpty() && !old.equals(current)) changed.add(key);
        }
        HomeIconTheme.sync(app, out, scan, components, changed);
        return changed.size();
    }
}
