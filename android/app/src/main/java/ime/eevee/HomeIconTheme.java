package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.BitmapShader;
import android.graphics.Canvas;
import android.graphics.Matrix;
import android.graphics.Paint;
import android.graphics.Shader;
import android.os.Handler;
import android.os.Looper;
import android.util.LruCache;
import android.widget.ImageView;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InterruptedIOException;
import java.lang.ref.WeakReference;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.LinkOption;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashMap;
import java.util.Map;
import java.util.Set;
import java.util.UUID;
import java.util.WeakHashMap;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.regex.Pattern;

/** Native launcher artwork only. Never pass screenshot pixels to the desktop script bridge. */
final class HomeIconTheme {
    private static final int EDGE = 160;
    private static final Pattern ID = Pattern.compile("[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}");
    private static final ExecutorService disk = Executors.newSingleThreadExecutor();
    private static final Handler main = new Handler(Looper.getMainLooper());
    private static final WeakHashMap<Object,String> drafts = new WeakHashMap<>();
    private static final LruCache<String,Boolean> missing = new LruCache<>(512);
    private static final LruCache<String,Bitmap> ready = new LruCache<>(6 * 1024 * 1024) {
        @Override protected int sizeOf(String key, Bitmap bitmap) { return bitmap.getByteCount(); }
    };

    static boolean valid(String id) { return id != null && ID.matcher(id).matches(); }

    private static File root(Context app) { return new File(app.getNoBackupFilesDir(), "home-icons"); }

    private static String name(String component) {
        return UUID.nameUUIDFromBytes(component.getBytes(StandardCharsets.UTF_8)) + ".png";
    }

    // Each immutable theme carries its own manual overrides, including across undo and redo.
    private static File pin(File image) {
        return new File(image.getParentFile(), image.getName() + ".pin");
    }

    private static boolean png(String name) {
        return name.endsWith(".png") && valid(name.substring(0, name.length() - 4));
    }

    private static void check() throws InterruptedIOException {
        if (Thread.currentThread().isInterrupted()) throw new InterruptedIOException("已取消图标保存。");
    }

    /** Explicit manual correction. The caller owns the cropped bitmap and both theme IDs. */
    static String override(Context context, String oldThemeId, LocalOpen.App app, Bitmap crop) throws IOException {
        check();
        if (crop == null || crop.isRecycled() || crop.getWidth() != crop.getHeight()
                || crop.getWidth() < 32 || crop.getWidth() > 2048)
            throw new IOException("请框选一张清晰的正方形图标。");
        int side = crop.getWidth();
        Bitmap image = crop.getConfig() == Bitmap.Config.HARDWARE ? crop.copy(Bitmap.Config.ARGB_8888, false) : crop;
        if (image == null) throw new IOException("无法读取裁切的图标。");
        Builder builder = new Builder();
        try {
            builder.capture(app.component.flattenToString(), 0, image, side/2f, side/2f, side, .28f);
        } finally { if (image != crop) image.recycle(); }
        if (builder.icons.isEmpty()) throw new IOException("无法保存图标，请重新框选。");
        return builder.write(context, files(context, oldThemeId), true);
    }

    private static Map<String,File> files(Context app, String id) throws IOException {
        Map<String,File> result = new HashMap<>();
        if (id == null || id.isEmpty()) return result;
        if (!valid(id)) throw new IOException("原图标主题无效。");
        File folder = new File(root(app), id);
        if (!Files.isDirectory(folder.toPath(), LinkOption.NOFOLLOW_LINKS))
            throw new IOException("原图标主题不可用。");
        File[] children = folder.listFiles();
        if (children == null) throw new IOException("无法读取原图标主题。");
        for (File src : children) {
            check();
            if (png(src.getName()) && Files.isRegularFile(src.toPath(), LinkOption.NOFOLLOW_LINKS))
                result.put(src.getName(), src);
        }
        return result;
    }

    // Only a positive match from the new scan or an observed public icon change replaces
    // a crop. Missing, disabled or temporarily inaccessible apps are not evidence of a change.
    static void sync(Context app, HomeLayout out, HomeLayout scan, Set<String> placed, Set<String> changed)
            throws IOException {
        boolean fresh = scan != null && scan.themed && valid(scan.themeId) && !scan.themeId.equals(out.themeId);
        if (!fresh && (changed.isEmpty() || !valid(out.themeId))) return;
        Map<String,File> selected = files(app, out.themeId);
        Map<String,File> incoming = fresh ? files(app, scan.themeId) : Collections.emptyMap();
        boolean edited = false;
        for (String component : placed) {
            check();
            String key = name(component);
            File old = selected.get(key), latest = incoming.get(key);
            if (old != null && pin(old).isFile()) continue;
            if (latest != null) {
                if (latest.length() > 128 * 1024) continue;
                if (old != null && old.length() == latest.length() &&
                        Arrays.equals(Files.readAllBytes(old.toPath()), Files.readAllBytes(latest.toPath()))) continue;
                selected.put(key, latest);
                changed.add(component);
                edited = true;
            } else if (old != null && changed.contains(component)) {
                selected.remove(key);
                edited = true;
            }
        }
        if (!edited) return;
        boolean system = valid(out.themeId) && !out.themed;
        // An empty, disabled theme retains the user's explicit system icon preference.
        String id = selected.isEmpty() && !system ? "" : new Builder().write(app, selected, false);
        out.themeId = id;
        out.themed = !system && !id.isEmpty();
    }

    // Keep only bounded, masked thumbnails while the multi-page grid is being fitted. Nothing
    // reaches disk until the final pass confirms which launch targets actually have a slot.
    static final class Builder {
        private final Map<String,byte[]> icons = new HashMap<>();
        private final Map<String,Float> scores = new HashMap<>();
        private int remaining = 12 * 1024 * 1024;

        void capture(String key, float score, Bitmap image, float cx, float cy, float side, float corner) {
            if (scores.getOrDefault(key, 1f) <= score || remaining < 1024 || side < 32
                    || cx < side/2 || cy < side/2 || cx + side/2 > image.getWidth()
                    || cy + side/2 > image.getHeight()) return;
            int size = Math.min(EDGE, Math.round(side));
            Bitmap tile = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888);
            try {
                BitmapShader shader = new BitmapShader(image, Shader.TileMode.CLAMP, Shader.TileMode.CLAMP);
                Matrix transform = new Matrix();
                transform.setTranslate(side/2 - cx, side/2 - cy);
                transform.postScale(size/side, size/side);
                shader.setLocalMatrix(transform);
                Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
                paint.setShader(shader);
                float radius = size * Math.min(.5f, Math.max(.25f, corner));
                new Canvas(tile).drawRoundRect(0, 0, size, size, radius, radius, paint);
                ByteArrayOutputStream data = new ByteArrayOutputStream();
                if (!tile.compress(Bitmap.CompressFormat.PNG, 100, data) || data.size() > remaining) return;
                byte[] old = icons.put(key, data.toByteArray());
                remaining -= data.size() - (old == null ? 0 : old.length);
                scores.put(key, score);
            } finally { tile.recycle(); }
        }

        void save(Context app, HomeLayout layout, Set<String> placed) throws InterruptedIOException {
            layout.themeId = "";
            layout.themed = false;
            icons.keySet().retainAll(placed);
            if (icons.isEmpty()) return;
            try {
                layout.themeId = write(app, Collections.emptyMap(), false);
                layout.themed = true;
            } catch (InterruptedIOException cancelled) {
                throw cancelled;
            } catch (IOException unavailable) {
                // Keep the recognised positions even if the device runs out of storage.
            }
        }

        private String write(Context app, Map<String,File> inherited, boolean manual) throws IOException {
            String id = UUID.randomUUID().toString();
            File folder = new File(root(app), id);
            if (!folder.mkdirs()) throw new IOException("无法创建图标目录，请检查剩余空间。");
            boolean done = false;
            try {
                for (Map.Entry<String,byte[]> icon : icons.entrySet()) {
                    check();
                    File dest = new File(folder, name(icon.getKey()));
                    try (FileOutputStream out = new FileOutputStream(dest)) {
                        out.write(icon.getValue());
                    }
                    if (manual) Files.createFile(pin(dest).toPath());
                }
                for (File src : inherited.values()) {
                    check();
                    File dest = new File(folder, src.getName());
                    if (dest.exists()) continue;
                    long length = src.length();
                    if (length > 128 * 1024 || length > remaining) throw new IOException("图标主题过大。");
                    remaining -= (int) length;
                    // Published files are immutable. Share unchanged bytes where the
                    // filesystem permits it, so repeated corrections don't clone an album.
                    try { Files.createLink(dest.toPath(), src.toPath()); }
                    catch (IOException | UnsupportedOperationException unsupported) {
                        Files.copy(src.toPath(), dest.toPath());
                    }
                    if (pin(src).isFile()) Files.createFile(pin(dest).toPath());
                }
                check();
                done = true;
                return id;
            } finally { if (!done) remove(folder); }
        }
    }

    static Bitmap read(Context app, String id, String component) {
        if (!valid(id)) return null;
        File image = new File(new File(root(app), id), name(component));
        if (!image.isFile() || image.length() > 128 * 1024) return null;
        BitmapFactory.Options options = new BitmapFactory.Options();
        options.inJustDecodeBounds = true;
        BitmapFactory.decodeFile(image.getPath(), options);
        if (options.outWidth < 32 || options.outWidth > EDGE || options.outHeight != options.outWidth) return null;
        options.inJustDecodeBounds = false;
        return BitmapFactory.decodeFile(image.getPath(), options);
    }

    /** Main thread. False means the caller should use store.bind immediately. */
    static boolean bind(ImageView view, String id, LocalOpen.App item, LauncherAppsStore store) {
        if (!valid(id)) return false;
        String component = item.component.flattenToString(), key = id + "/" + component;
        if (missing.get(key) != null) return false;
        Object request = new Object();
        view.setTag(request);
        Bitmap cached = ready.get(key);
        view.setImageBitmap(cached);
        if (cached != null) return true;
        Context app = view.getContext().getApplicationContext();
        WeakReference<ImageView> target = new WeakReference<>(view);
        disk.execute(() -> {
            if (target.get() == null) return;
            Bitmap icon = ready.get(key);
            if (icon == null) {
                try { icon = read(app, id, component); }
                catch (RuntimeException unavailable) { /* Restore the system drawable. */ }
                if (icon == null) missing.put(key, true);
                else ready.put(key, icon);
            }
            Bitmap result = icon;
            main.post(() -> {
                ImageView current = target.get();
                if (current == null || current.getTag() != request) return;
                if (result == null) store.bind(current, item);
                else current.setImageBitmap(result);
            });
        });
        return true;
    }

    static synchronized void keep(Object owner, String id) {
        if (valid(id)) drafts.put(owner, id);
        else drafts.remove(owner);
    }

    static void clean(Context context) {
        Context app = context.getApplicationContext();
        disk.execute(() -> {
            File[] folders = root(app).listFiles();
            if (folders == null) return;
            long before = System.currentTimeMillis() - 24L * 60 * 60 * 1000;
            for (File folder : folders)
                if (valid(folder.getName()) && folder.lastModified() < before) prune(app, folder.getName());
        });
    }

    // Recheck live owners and both persisted slots, even when the user switched to system icons.
    static void prune(Context app, String id) {
        if (!valid(id)) return;
        // Check before reading prefs too: an editor can save and release its pin mid-read.
        synchronized (HomeIconTheme.class) { if (drafts.containsValue(id)) return; }
        File folder = new File(root(app), id);
        try {
            if (!folder.getCanonicalFile().equals(new File(root(app).getCanonicalFile(), id))) return;
            Map<String,?> state = app.getSharedPreferences("home_workspace", Context.MODE_PRIVATE).getAll();
            for (String key : new String[]{"layout", "previous"}) {
                Object raw = state.get(key);
                if (raw != null && !raw.equals("") && id.equals(new JSONObject(raw.toString()).optString("theme"))) return;
            }
        } catch (IOException | JSONException | RuntimeException unavailable) { return; }
        synchronized (HomeIconTheme.class) { if (drafts.containsValue(id)) return; }
        remove(folder);
        String prefix = id + "/";
        for (String key : ready.snapshot().keySet()) if (key.startsWith(prefix)) ready.remove(key);
    }

    private static void remove(File folder) {
        File[] files = folder.listFiles();
        if (files == null) return;
        for (File file : files) {
            String name = file.getName();
            if (png(name) || name.endsWith(".pin") && png(name.substring(0, name.length()-4))) file.delete();
        }
        folder.delete();
    }
}
