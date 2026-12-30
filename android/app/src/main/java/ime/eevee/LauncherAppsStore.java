package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.content.pm.LauncherActivityInfo;
import android.content.pm.LauncherApps;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.drawable.Drawable;
import android.os.Handler;
import android.os.Looper;
import android.util.Base64;
import android.util.LruCache;
import android.widget.ImageView;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import java.util.function.Consumer;

import ime.eevee.LocalOpen.App;

/** Local launcher inventory. Only explicitly authorized artwork, never launch targets, can leave the grid. */
final class LauncherAppsStore {
    private final Context app;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final ExecutorService loader = Executors.newSingleThreadExecutor();
    private final int pixels;
    private final LruCache<ComponentName,Bitmap> icons = new LruCache<>(10 * 1024 * 1024) {
        @Override protected int sizeOf(ComponentName key, Bitmap bitmap) { return bitmap.getByteCount(); }
    };
    private final ArrayList<String> pins = new ArrayList<>();
    private PublicIcons publicIcons;
    private SharedPreferences prefs;
    private Future<?> scan, artwork;
    private int revision;
    private boolean closed;

    LauncherAppsStore(Context context) {
        app = context.getApplicationContext();
        pixels = Math.min(224, Math.round(60 * app.getResources().getDisplayMetrics().density));
    }

    static List<App> inventory(Context app) {
        List<App> list = LocalOpen.launchers(app);
        list.removeIf(item -> app.getPackageName().equals(item.component.getPackageName())
                && !MainActivity.class.getName().equals(item.component.getClassName()));
        return list;
    }

    void invalidateIcons() {
        if (closed) return;
        icons.evictAll();
        // Fence off any in-flight decoding before the next reload.
        loader.execute(() -> { publicIcons = null; icons.evictAll(); });
    }

    void reload(Consumer<List<App>> callback) {
        if (closed) return;
        if (scan != null) scan.cancel(true);
        int request = ++revision;
        scan = loader.submit(() -> {
            try {
                SharedPreferences saved = app.getSharedPreferences("launcher_layout", Context.MODE_PRIVATE);
                saved.contains("pinned"); // Wait for disk initialization on this thread.
                List<App> list = inventory(app);
                publicIcons = null;
                main.post(() -> {
                    if (!closed && request == revision) {
                        // The preview and the default home may coexist. Use the most recent pins.
                        prefs = saved;
                        String order = saved.getString("pinned", "");
                        pins.clear();
                        if (!order.isEmpty()) {
                            LinkedHashSet<String> unique = new LinkedHashSet<>();
                            for (String id : order.split("\n"))
                                if (ComponentName.unflattenFromString(id) != null) unique.add(id);
                            pins.addAll(unique);
                        }
                        callback.accept(list);
                    }
                });
            } catch (RuntimeException unavailable) {
                main.post(() -> { if (!closed && request == revision) callback.accept(null); });
            }
        });
    }

    boolean pinned(App item) { return pins.contains(item.component.flattenToString()); }

    void pin(App item, boolean first) {
        String key = item.component.flattenToString();
        pins.remove(key);
        if (first) pins.add(0, key);
        prefs.edit().putString("pinned", String.join("\n", pins)).apply();
    }

    List<App> arranged(List<App> inventory) { return arrange(inventory, pins); }

    static List<App> arrange(List<App> inventory, List<String> pins) {
        if (pins.isEmpty()) return inventory;
        Map<ComponentName,Integer> ranks = new HashMap<>();
        for (int i = 0; i < pins.size(); i++) ranks.putIfAbsent(ComponentName.unflattenFromString(pins.get(i)), i);
        List<App> sorted = new ArrayList<>(inventory);
        // Stable sort keeps unpinned apps in the localized launcher order.
        sorted.sort((a,b) -> Integer.compare(ranks.getOrDefault(a.component, pins.size()),
                ranks.getOrDefault(b.component, pins.size())));
        return sorted;
    }

    static List<App> filter(List<App> inventory, String text) {
        String query = text.trim().toLowerCase(Locale.ROOT);
        if (query.isEmpty()) return inventory;
        List<App> matches = new ArrayList<>();
        for (App item : inventory) {
            if (item.label.toLowerCase(Locale.ROOT).contains(query)
                    || item.component.getPackageName().toLowerCase(Locale.ROOT).contains(query)
                    || item.exact(query)) matches.add(item);
        }
        return matches;
    }

    void bind(ImageView target, App item) {
        if (closed) return;
        target.setTag(item);
        Bitmap present = icons.get(item.component);
        target.setImageBitmap(present);
        if (present != null) return;
        loader.execute(() -> {
            if (Thread.currentThread().isInterrupted()) return;
            Bitmap ready = image(item);
            main.post(() -> {
                if (!closed && target.getTag() == item) target.setImageBitmap(ready);
            });
        });
    }

    /** Use current-user launcher artwork where the ROM exposes it. A private icon pack can
     * still differ from either system source, so a confirmed visual import has precedence. */
    static final class PublicIcons {
        private final PackageManager pm;
        private final Map<ComponentName,LauncherActivityInfo> entries=new HashMap<>();
        PublicIcons(Context app) {
            pm=app.getPackageManager();
            try {
                LauncherApps manager=app.getSystemService(LauncherApps.class);
                for (LauncherActivityInfo entry:manager.getActivityList(null,android.os.Process.myUserHandle()))
                    entries.put(entry.getComponentName(),entry);
            } catch (RuntimeException unavailable) { /* Some OEMs require HOME to be the default. */ }
        }
        Drawable load(ComponentName key) throws PackageManager.NameNotFoundException {
            LauncherActivityInfo entry=entries.get(key);
            if (entry!=null) try {
                Drawable icon=entry.getIcon(0);
                if (icon!=null) return icon;
            } catch (RuntimeException unavailable) { /* Fall back to the installed app. */ }
            return pm.getActivityIcon(key);
        }
    }

    private Bitmap image(App item) {
        Bitmap cached = icons.get(item.component);
        if (cached != null) return cached;
        PackageManager pm = app.getPackageManager();
        Bitmap bitmap;
        if (publicIcons==null) publicIcons=new PublicIcons(app);
        try { bitmap = render(publicIcons.load(item.component)); }
        catch (PackageManager.NameNotFoundException | RuntimeException unavailable) {
            bitmap = render(pm.getDefaultActivityIcon());
        }
        icons.put(item.component, bitmap);
        return bitmap;
    }

    // One bounded message per bitmap on a page change, never a multi-megabyte frame.
    void artwork(List<App> page, int revision, Consumer<String> send) {
        cancelArtwork();
        artwork = loader.submit(() -> {
            try {
                ByteArrayOutputStream bytes = new ByteArrayOutputStream();
                for (int i=0; i<page.size(); i++) {
                    App item = page.get(i);
                    if (Thread.currentThread().isInterrupted()) return;
                    bytes.reset();
                    Bitmap b = Bitmap.createScaledBitmap(image(item), 96, 96, true);
                    if (!b.compress(Bitmap.CompressFormat.PNG, 100, bytes)) return;
                    String src = "data:image/png;base64," + Base64.encodeToString(bytes.toByteArray(), Base64.NO_WRAP);
                    String json = new JSONObject().put("revision", revision)
                            .put("index", i).put("count", page.size())
                            .put("label", item.label).put("src", src).toString();
                    main.post(() -> { if (!closed) send.accept(json); });
                }
            } catch (RuntimeException | JSONException ignored) {
                // The native icons remain visible if an application disappears during encoding.
            }
        });
    }

    void cancelArtwork() {
        if (artwork != null) artwork.cancel(true);
        artwork = null;
    }

    private Bitmap render(Drawable drawable) {
        Bitmap bitmap = Bitmap.createBitmap(pixels, pixels, Bitmap.Config.ARGB_8888);
        drawable.setBounds(0, 0, pixels, pixels);
        drawable.draw(new Canvas(bitmap));
        return bitmap;
    }

    void close() {
        closed = true;
        loader.shutdownNow();
        main.removeCallbacksAndMessages(null);
        icons.evictAll();
    }
}
