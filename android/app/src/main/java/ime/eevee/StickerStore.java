package ime.eevee;

import android.content.ContentResolver;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.net.Uri;
import android.os.SystemClock;
import android.util.JsonReader;
import android.util.JsonToken;

import java.io.BufferedInputStream;
import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.net.URI;
import java.net.URL;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.Comparator;
import java.util.HashSet;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;
import java.util.concurrent.Callable;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.Future;
import java.util.concurrent.LinkedBlockingQueue;
import java.util.concurrent.ThreadPoolExecutor;
import java.util.concurrent.TimeUnit;

import javax.net.ssl.HttpsURLConnection;

/** Only a predefined mood label and page number go to the search providers. */
final class StickerStore {
    private static final int PAGE = 6, MIB = 1024 * 1024, INDEX_LIMIT = 128 * 1024;
    private static final int IMAGE_LIMIT = 4 * MIB, MAX_EDGE = 2048, PREVIEW_EDGE = 320;
    private static final int ALBUM_ITEMS = 36, ALBUM_BYTES = 24 * MIB;
    private static final long FRESH_MILLIS = TimeUnit.MINUTES.toMillis(10);
    private static final Object DISK = new Object();
    private static final ThreadPoolExecutor WORKERS = new ThreadPoolExecutor(
            4, 4, 15, TimeUnit.SECONDS, new LinkedBlockingQueue<>());
    static { WORKERS.allowCoreThreadTimeOut(true); }

    interface Fetch {
        byte[] read(String url, int limit) throws IOException;
    }

    private final File cache, favorites, recent, custom;
    private final Fetch fetch;

    StickerStore(Context context) {
        this(new File(context.getNoBackupFilesDir(), "stickers"),
                new File(context.getCacheDir(), "stickers"), StickerStore::download);
    }

    StickerStore(File saved, File cache, Fetch fetch) {
        this.favorites = new File(saved, "favorites");
        this.recent = new File(saved, "recent");
        this.custom = new File(saved, "custom");
        this.cache = cache;
        this.fetch = fetch;
    }

    static final class Item {
        final String id;
        final byte[] bytes;
        final Bitmap bitmap;
        final String mime;
        final String topic;

        private Item(byte[] raw, Bitmap preview, String type, String topic) {
            bytes = raw;
            id = hash(raw);
            bitmap = preview;
            mime = type;
            this.topic = topic;
        }
    }

    private static String hash(byte[] bytes) {
        try {
            byte[] digest = MessageDigest.getInstance("SHA-256").digest(bytes);
            StringBuilder out = new StringBuilder(64);
            for (byte b : digest) out.append(Character.forDigit((b & 255) >> 4, 16))
                    .append(Character.forDigit(b & 15, 16));
            return out.toString();
        } catch (NoSuchAlgorithmException impossible) {
            throw new AssertionError(impossible);
        }
    }

    // Preserve the original (including animated GIFs) but hold only a small first frame in memory.
    static Item decode(byte[] raw) throws IOException {
        return decode(raw, "");
    }

    // Retain animation only after validating the whole GIF. Still photos are re-encoded
    // from oriented pixels so that sharing a sticker does not share the photo's EXIF data.
    static Item fromPhoto(ContentResolver resolver, Uri uri) throws IOException {
        try (BufferedInputStream in = new BufferedInputStream(PhotoImages.open(resolver, uri))) {
            in.mark(3);
            if (in.read() == 'G' && in.read() == 'I' && in.read() == 'F') {
                in.reset();
                return decode(bytes(in, IMAGE_LIMIT));
            }
        }
        Bitmap photo = PhotoImages.read(resolver, uri);
        Bitmap image = photo;
        try {
            int w = photo.getWidth(), h = photo.getHeight();
            int edge = Math.max(w, h);
            if (edge > 960) {
                image = Bitmap.createScaledBitmap(photo, Math.max(1, w * 960 / edge),
                        Math.max(1, h * 960 / edge), true);
            }
            if (image.hasAlpha()) return decode(StickerArt.png(image));
            ByteArrayOutputStream out = new ByteArrayOutputStream();
            if (!image.compress(Bitmap.CompressFormat.JPEG, 93, out)) throw new IOException();
            return decode(out.toByteArray());
        } finally {
            if (image != photo) image.recycle();
            photo.recycle();
        }
    }

    private static Item decode(byte[] raw, String topic) throws IOException {
        if (raw == null || raw.length < 14 || raw.length > IMAGE_LIMIT) throw new IOException();
        try {
            BitmapFactory.Options opts = new BitmapFactory.Options();
            opts.inJustDecodeBounds = true;
            BitmapFactory.decodeByteArray(raw, 0, raw.length, opts);
            if (opts.outWidth < 1 || opts.outHeight < 1 || opts.outWidth > MAX_EDGE || opts.outHeight > MAX_EDGE)
                throw new IOException();
            String mime = opts.outMimeType;
            int n = raw.length;
            if ("image/jpeg".equals(mime)) {
                if ((raw[n - 2] & 255) != 255 || (raw[n - 1] & 255) != 217) throw new IOException();
            } else if ("image/png".equals(mime)) {
                if (ByteBuffer.wrap(raw).getLong(n - 8) != 0x49454e44ae426082L) throw new IOException();
            } else if ("image/gif".equals(mime)) {
                checkGif(raw, opts.outWidth, opts.outHeight);
            } else throw new IOException();

            opts.inJustDecodeBounds = false;
            opts.inSampleSize = 1;
            while (Math.max(opts.outWidth, opts.outHeight) > PREVIEW_EDGE * opts.inSampleSize)
                opts.inSampleSize *= 2;
            Bitmap image = BitmapFactory.decodeByteArray(raw, 0, n, opts);
            if (image == null) throw new IOException();
            return new Item(raw, image, mime, topic);
        } catch (RuntimeException invalidImage) {
            throw new IOException(invalidImage);
        }
    }

    private static int word(byte[] data, int at) {
        return (data[at] & 255) | ((data[at + 1] & 255) << 8);
    }

    private static int palette(byte flag) {
        return (flag & 128) == 0 ? 0 : 6 << (flag & 7);
    }

    // BitmapFactory decodes just frame one. Check later descriptors before sharing the file.
    private static void checkGif(byte[] data, int width, int height) throws IOException {
        int pos = 13 + palette(data[10]), frames = 0;
        while (pos < data.length) {
            int tag = data[pos++] & 255;
            if (tag == 0x3b && pos == data.length && frames > 0) return;
            if (tag == 0x21) {
                pos++; // extension label
            } else if (tag == 0x2c && pos + 10 <= data.length) {
                int w = word(data, pos + 4), h = word(data, pos + 6);
                if (++frames > 256 || w < 1 || h < 1 || word(data, pos) + w > width
                        || word(data, pos + 2) + h > height) throw new IOException();
                pos += 10 + palette(data[pos + 8]);
            } else throw new IOException();
            while (pos < data.length && data[pos] != 0) pos += 1 + (data[pos] & 255);
            pos++;
        }
        throw new IOException();
    }

    List<Item> search(String topic, int page, Set<String> exclude) {
        if (page < 1 || !StickerTopics.valid(topic) || Thread.currentThread().isInterrupted())
            return Collections.emptyList();
        String key = hash((topic + ":" + page).getBytes(StandardCharsets.UTF_8));
        Set<String> seen = exclude == null ? new HashSet<>() : new HashSet<>(exclude);
        // A recently opened full page should be instant. Only serve partial or older pages offline.
        long age = System.currentTimeMillis() - new File(cache, key + (PAGE - 1)).lastModified();
        if (seen.isEmpty() && age >= 0 && age < FRESH_MILLIS) {
            List<Item> local = read(cache, key, topic, new HashSet<>());
            if (local.size() == PAGE) return local;
        }
        String term = Uri.encode(topic);
        String[] indexes = {
                "https://xiaoapi.cn/v1/meme.php?msg=" + term + "&num=" + PAGE + "&page=" + page,
                "https://itapi.top/api/EmoticonPack?keyword=" + term + "&limit=" + PAGE + "&page=" + page
        };
        try {
            for (int i = 0; i < indexes.length; i++) {
                List<Item> items = query(indexes[i], i == 1, topic, seen);
                if (Thread.currentThread().isInterrupted()) return Collections.emptyList();
                if (!items.isEmpty()) {
                    cache(key, items);
                    return items;
                }
            }
            return read(cache, key, topic, seen);
        } catch (InterruptedException cancelled) {
            Thread.currentThread().interrupt();
            return Collections.emptyList();
        }
    }

    // Bound the whole provider attempt as well as individual reads. Cancel outstanding requests
    // if the editor closes. invokeAll keeps the source order even when a later image arrives first.
    private List<Item> query(String index, boolean backup, String topic, Set<String> seen)
            throws InterruptedException {
        long deadline = SystemClock.elapsedRealtime() + 4200;
        Callable<List<String>> lookup = () -> sources(fetch.read(index, INDEX_LIMIT), backup);
        List<List<String>> lists = batch(Collections.singletonList(lookup), 2500);
        List<Item> out = new ArrayList<>(PAGE);
        if (lists.isEmpty()) return out;
        List<String> urls = lists.get(0);
        int next = 0;
        while (next < urls.size() && out.size() < PAGE) {
            long remaining = deadline - SystemClock.elapsedRealtime();
            if (remaining <= 0) break;
            List<Callable<Item>> requests = new ArrayList<>();
            while (next < urls.size() && out.size() + requests.size() < PAGE) {
                String url = urls.get(next++);
                requests.add(() -> decode(fetch.read(url, IMAGE_LIMIT), topic));
            }
            for (Item item : batch(requests, remaining)) {
                if (seen.add(item.id)) out.add(item);
            }
        }
        return out;
    }

    private static <T> List<T> batch(List<Callable<T>> requests, long timeout) throws InterruptedException {
        if (Thread.currentThread().isInterrupted()) throw new InterruptedException();
        List<T> results = new ArrayList<>();
        for (Future<T> task : WORKERS.invokeAll(requests, timeout, TimeUnit.MILLISECONDS)) {
            if (task.isCancelled()) continue;
            try {
                results.add(task.get());
            } catch (ExecutionException unavailable) {
                if (unavailable.getCause() instanceof Error) throw (Error) unavailable.getCause();
            }
        }
        return results;
    }

    private static byte[] download(String target, int limit) throws IOException {
        if (Thread.currentThread().isInterrupted()) throw new IOException();
        HttpsURLConnection connection = (HttpsURLConnection) new URL(target).openConnection();
        try {
            connection.setInstanceFollowRedirects(false);
            connection.setUseCaches(false);
            connection.setConnectTimeout(2000);
            connection.setReadTimeout(2300);
            connection.setRequestProperty("User-Agent", "EEVEE-IME");
            if (connection.getResponseCode() != 200 || connection.getContentLengthLong() > limit)
                throw new IOException();
            try (InputStream input = connection.getInputStream()) {
                return bytes(input, limit);
            }
        } finally {
            connection.disconnect();
        }
    }

    private static byte[] bytes(InputStream input, int limit) throws IOException {
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        byte[] block = new byte[8192];
        while (!Thread.currentThread().isInterrupted()) {
            int count = input.read(block);
            if (count < 0) return buffer.toByteArray();
            if (buffer.size() + count > limit) throw new IOException();
            buffer.write(block, 0, count);
        }
        throw new IOException();
    }

    private static List<String> sources(byte[] index, boolean backup) throws IOException {
        if (index == null || index.length > INDEX_LIMIT) throw new IOException();
        Set<String> urls = new LinkedHashSet<>();
        String code = null;
        try (JsonReader in = new JsonReader(new InputStreamReader(
                new ByteArrayInputStream(index), StandardCharsets.UTF_8))) {
            in.beginObject();
            while (in.hasNext()) {
                String name = in.nextName();
                if ("code".equals(name)) code = in.nextString();
                else if ("data".equals(name) && backup && in.peek() == JsonToken.BEGIN_OBJECT) {
                    in.beginObject();
                    while (in.hasNext()) {
                        if ("items".equals(in.nextName())) rows(in, "url", urls);
                        else in.skipValue();
                    }
                    in.endObject();
                } else if ("data".equals(name)) rows(in, backup ? "url" : "img_url", urls);
                else in.skipValue();
            }
            in.endObject();
        }
        return (backup ? "1" : "200").equals(code) ? new ArrayList<>(urls) : Collections.emptyList();
    }

    private static void rows(JsonReader in, String field, Set<String> urls) throws IOException {
        in.beginArray();
        while (in.hasNext()) {
            if (in.peek() != JsonToken.BEGIN_OBJECT || urls.size() >= 2 * PAGE) {
                in.skipValue();
                continue;
            }
            in.beginObject();
            while (in.hasNext()) {
                if (field.equals(in.nextName()) && in.peek() == JsonToken.STRING) {
                    String url = in.nextString();
                    if (urls.size() < 2 * PAGE && imageUrl(url)) urls.add(url);
                } else in.skipValue();
            }
            in.endObject();
        }
        in.endArray();
    }

    private static boolean imageUrl(String text) {
        if (text.length() > 2048 || text.indexOf('\\') >= 0) return false;
        try {
            URI uri = URI.create(text);
            String path = uri.getRawPath();
            if (!"https".equals(uri.getScheme()) || uri.getRawUserInfo() != null || uri.getRawFragment() != null
                    || (uri.getPort() != -1 && uri.getPort() != 443) || path == null
                    || path.contains("%") || path.contains("..")) return false;
            // The same CDN serves later pages from its user reaction directory.
            return ("biaoqing.gtimg.com".equals(uri.getHost()) && (path.startsWith("/product/")
                    || path.matches("(?i)/back/yuntu/o/[a-f0-9]{32}\\.(?:jpe?g|png|gif)")))
                    || ("tugelepic.mse.sogou.com".equals(uri.getHost())
                    && path.equals("/api/img_util/god_illustrate_pic"));
        } catch (IllegalArgumentException invalid) {
            return false;
        }
    }

    List<Item> favorites() { return read(favorites, null, "", new HashSet<>()); }
    List<Item> custom() { return read(custom, null, "", new HashSet<>()); }
    List<Item> recent() { return read(recent, null, "", new HashSet<>()); }
    boolean isFavorite(Item item) { return item != null && find(favorites, item.id) != null; }

    private static File find(File dir, String id) {
        File[] matches = dir.listFiles((parent, name) -> name.equals(id) || name.startsWith(id + "-"));
        return matches == null || matches.length == 0 ? null : matches[0];
    }

    private static File named(File dir, Item item, String topic) {
        return new File(dir, StickerTopics.valid(topic) ? item.id + "-" + topic : item.id);
    }

    boolean toggle(Item item) {
        return item != null && toggle(item, item.topic);
    }

    boolean toggle(Item item, String topic) {
        if (item == null) return false;
        synchronized (DISK) {
            File existing = find(favorites, item.id);
            if (existing != null) return !existing.delete();
            return add(favorites, item, topic);
        }
    }

    boolean saveCustom(Item item) {
        return item != null && saveCustom(item, item.topic);
    }

    boolean saveCustom(Item item, String topic) {
        if (item == null) return false;
        synchronized (DISK) {
            File existing = find(custom, item.id);
            if (existing == null) return add(custom, item, topic);
            existing.setLastModified(timestamp(newest(custom)));
            return true;
        }
    }

    boolean removeCustom(Item item) {
        if (item == null) return false;
        synchronized (DISK) {
            File existing = find(custom, item.id);
            return existing != null && existing.delete();
        }
    }

    // Each private album has an independent budget. Explicit saves never evict older ones.
    private static boolean add(File album, Item item, String topic) {
        File[] saved = newest(album);
        long size = item.bytes.length;
        for (File entry : saved) size += entry.length();
        return saved.length < ALBUM_ITEMS && size <= ALBUM_BYTES
                && write(named(album, item, topic), item.bytes, timestamp(saved));
    }

    void remember(Item item) {
        if (item != null) remember(item, item.topic);
    }

    void remember(Item item, String topic) {
        if (item == null) return;
        synchronized (DISK) {
            File file = named(recent, item, topic);
            File old = find(recent, item.id);
            if (old != null && !old.equals(file) && !old.renameTo(file)) return;
            long time = timestamp(newest(recent));
            if (!file.isFile() || !file.setLastModified(time)) write(file, item.bytes, time);
            trim(recent, 12, 12 * MIB);
        }
    }

    private void cache(String key, List<Item> items) {
        synchronized (DISK) {
            long time = timestamp(newest(cache));
            for (int i = 0; i < PAGE; i++) {
                File file = new File(cache, key + i);
                if (i < items.size()) write(file, items.get(i).bytes, time);
                else file.delete();
            }
            trim(cache, 72, 24 * MIB);
        }
    }

    private static List<Item> read(File dir, String key, String topic, Set<String> seen) {
        File[] files;
        synchronized (DISK) {
            if (key == null) files = newest(dir);
            else {
                files = new File[PAGE];
                for (int i = 0; i < PAGE; i++) files[i] = new File(dir, key + i);
            }
        }
        List<Item> items = new ArrayList<>();
        for (File file : files) {
            if (Thread.currentThread().isInterrupted()) return Collections.emptyList();
            if (!file.isFile() || file.length() > IMAGE_LIMIT) continue;
            try (InputStream in = new FileInputStream(file)) {
                String name = file.getName();
                String label = key == null && name.length() > 65 ? name.substring(65) : topic;
                Item item = decode(bytes(in, IMAGE_LIMIT), StickerTopics.valid(label) ? label : "");
                if ((key != null || file.equals(named(dir, item, label))) && seen.add(item.id)) items.add(item);
            } catch (IOException ignored) {
                // Evicted or damaged cache entries must not prevent opening the rest.
            }
        }
        return items;
    }

    private static File[] newest(File dir) {
        File[] list = dir.listFiles(file -> !file.getName().startsWith(".") && file.isFile());
        if (list == null) return new File[0];
        Arrays.sort(list, Comparator.comparingLong(File::lastModified).reversed().thenComparing(File::getName));
        return list;
    }

    private static long timestamp(File[] files) {
        return Math.max(System.currentTimeMillis(), files.length == 0 ? 0 : files[0].lastModified() + 1);
    }

    private static void trim(File dir, int maxCount, long maxBytes) {
        File[] files = newest(dir);
        long total = 0;
        for (int i = 0; i < files.length; i++) {
            total += files[i].length();
            if (i >= maxCount || total > maxBytes) files[i].delete();
        }
    }

    private static boolean write(File file, byte[] data, long time) {
        File dir = file.getParentFile();
        if (!dir.isDirectory() && !dir.mkdirs()) return false;
        File pending = new File(dir, ".pending");
        try {
            try (FileOutputStream stream = new FileOutputStream(pending)) {
                stream.write(data);
            }
            pending.setLastModified(time);
            return pending.renameTo(file);
        } catch (IOException failed) {
            return false;
        } finally {
            pending.delete();
        }
    }
}
