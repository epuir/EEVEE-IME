package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.net.Uri;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;
import java.util.Set;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicInteger;

import ime.eevee.StickerStore.Item;

/** Entirely offline. Each run owns a new scratch directory and supplies every HTTP response. */
final class StickerStoreChecks {
    private static final String CDN = "https://biaoqing.gtimg.com/product/";
    private static final String SOGOU = "https://tugelepic.mse.sogou.com/api/img_util/god_illustrate_pic?a=1";
    private static final String TOPIC = "期待";

    static void run(Context context) throws Exception {
        File root = Files.createTempDirectory(context.getCacheDir().toPath(), "sticker-check-").toFile();
        try {
            images(context);
            search(root);
            saved(root);
            custom(new File(root, "custom-check"));
            cancel(root);
        } finally {
            remove(root);
        }
    }

    private static StickerStore store(File root, StickerStore.Fetch fetch) {
        return new StickerStore(new File(root, "saved"), new File(root, "cache"), fetch);
    }

    private static void images(Context context) throws Exception {
        Item preview = StickerStore.decode(image(3, 1024, Bitmap.CompressFormat.JPEG));
        check(preview.mime.equals("image/jpeg") && preview.bitmap.getWidth() <= 320, "bounded preview");
        byte[] gif = {71,73,70,56,57,97,1,0,1,0,-128,0,0,0,0,0,-1,-1,-1,
                44,0,0,0,0,1,0,1,0,0,2,2,68,1,0,59};
        check(StickerStore.decode(gif).mime.equals("image/gif"), "gif");
        check(Arrays.equals(gif, selected(context, gif, "image/gif").bytes), "keep GIF bytes on import");
        Item still = selected(context, preview.bytes, preview.mime);
        BitmapFactory.Options bounds = new BitmapFactory.Options();
        bounds.inJustDecodeBounds = true;
        BitmapFactory.decodeByteArray(still.bytes, 0, still.bytes.length, bounds);
        check(bounds.outWidth == 960 && bounds.outHeight > 0, "large photo becomes a bounded sticker");
        byte[] webp = image(3, 8, Bitmap.CompressFormat.WEBP);
        check(selected(context, webp, "image/webp").bitmap.getWidth() == 8, "WebP photo import");
        try {
            StickerStore.fromPhoto(context.getContentResolver(), Uri.parse("file:///image.png"));
            throw new AssertionError("non-content URI accepted");
        } catch (IOException expected) { }
        invalid(Arrays.copyOf(gif, gif.length - 1));
        invalid(Arrays.copyOf(preview.bytes, preview.bytes.length - 1));
        invalid(image(1, 2049, Bitmap.CompressFormat.PNG));
        invalid(new byte[4 * 1024 * 1024 + 1]);
        invalid(new byte[]{1, 2, 3});
    }

    private static Item selected(Context context, byte[] data, String mime) throws Exception {
        Uri uri = StickerProvider.stage(context, data, mime);
        try { return StickerStore.fromPhoto(context.getContentResolver(), uri); }
        finally { StickerProvider.discard(context, uri); }
    }

    private static void search(File root) throws Exception {
        Item[] sample = new Item[9];
        for (int i = 0; i < sample.length; i++) sample[i] = png(i);
        Set<String> exclude = Collections.singleton(sample[0].id);
        String[] candidates = {"http://biaoqing.gtimg.com/product/a", "https://other.example/",
                "https://u@biaoqing.gtimg.com/product/0", "https://biaoqing.gtimg.com:1234/product/0",
                "https://biaoqing.gtimg.com/other", "https://tugelepic.mse.sogou.com/other",
                CDN + "../0", CDN + "0#fragment", CDN + "0", CDN + "1", CDN + "1",
                CDN + "copy", CDN + "bad", CDN + "2", CDN + "3", CDN + "4", CDN + "5", CDN + "6", CDN + "7"};
        String json = "{\"code\":200,\"data\":[{\"img_url\":\""
                + String.join("\"},{\"img_url\":\"", candidates) + "\"}]}";
        AtomicInteger requests = new AtomicInteger();
        StickerStore primary = store(root, (url, limit) -> {
            requests.incrementAndGet();
            if (url.equals("https://xiaoapi.cn/v1/meme.php?msg=" + Uri.encode(TOPIC) + "&num=6&page=2")) {
                check(limit == 128 * 1024, "small index bound");
                return utf8(json);
            }
            check(url.startsWith(CDN) && limit == 4 * 1024 * 1024, "only approved CDN");
            String name = url.substring(CDN.length());
            if (name.equals("bad")) return new byte[1];
            check(name.matches("[0-7]|copy"), "approved path");
            return sample[name.equals("copy") ? 1 : Integer.parseInt(name)].bytes;
        });
        check(primary.search("这是一段对话", 1, null).isEmpty() && primary.search(TOPIC, 0, null).isEmpty()
                && requests.get() == 0, "never transmit arbitrary text or an invalid page");
        List<Item> page = primary.search(TOPIC, 2, exclude);
        check(page.size() == 6 && requests.get() == 10, "page size, avoid duplicate URL and overfetch");
        check(primary.search(TOPIC, 2, null).size() == 6 && requests.get() == 10, "reuse full fresh page");
        for (int i = 0; i < page.size(); i++) {
            check(page.get(i).id.equals(sample[i + 1].id) && page.get(i).topic.equals(TOPIC),
                    "source order, content deduplication and exclusion");
        }
        for (boolean wrapped : new boolean[]{false, true}) {
            int number = wrapped ? 3 : 4;
            String approved = wrapped ? SOGOU
                    : "https://biaoqing.gtimg.com/back/yuntu/o/7c194bc2065e23ea1b50fcfe7eb43a52.JPG";
            StickerStore backup = store(root, (url, limit) -> {
                if (url.startsWith("https://xiaoapi.cn/")) {
                    if (!wrapped) throw new IOException();
                    return utf8("{\"code\":200,\"data\":[{\"img_url\":\"" + CDN + "0\"}]}");
                }
                if (url.equals(CDN + "0")) return sample[0].bytes;
                if (url.equals(approved)) return sample[8].bytes;
                check(url.equals("https://itapi.top/api/EmoticonPack?keyword=" + Uri.encode(TOPIC)
                        + "&limit=6&page=" + number), "same topic and page on backup");
                String rows = "[{\"url\":\"https://biaoqing.gtimg.com/back/yuntu/o/test.html\"},"
                        + "{\"url\":\"" + approved + "\"}]";
                return utf8("{\"code\":1,\"data\":" + (wrapped ? "{\"items\":" + rows + "}" : rows) + "}");
            });
            List<Item> extra = backup.search(TOPIC, number, exclude);
            check(extra.size() == 1 && extra.get(0).id.equals(sample[8].id), "both ITAPI formats");
        }
        StickerStore offline = store(root, (url, limit) -> { throw new IOException(); });
        page = offline.search(TOPIC, 2, Collections.singleton(sample[1].id));
        check(page.size() == 5 && page.get(0).id.equals(sample[2].id) && page.get(0).topic.equals(TOPIC),
                "offline reuse, ranked and filtered");
        check(offline.search("抱抱", 2, null).isEmpty() && offline.search(TOPIC, 1, null).isEmpty(),
                "no cross-topic or cross-page fallback");
        check(offline.favorites().isEmpty() && offline.recent().isEmpty(), "search alone saves no history");
    }

    private static void saved(File root) throws Exception {
        StickerStore saved = store(root, (url, limit) -> { throw new AssertionError("unexpected request"); });
        Item a = png(11), b = png(12);
        check(saved.toggle(a, TOPIC) && saved.isFavorite(a), "favorites");
        saved.remember(a, TOPIC);
        saved.remember(b);
        saved.remember(a, "收到");
        StickerStore reopened = store(root, (url, limit) -> { throw new AssertionError("unexpected request"); });
        List<Item> recent = reopened.recent();
        check(recent.size() == 2 && recent.get(0).id.equals(a.id) && recent.get(0).topic.equals("收到"),
                "last used comes first, one entry per image");
        check(reopened.favorites().get(0).topic.equals(TOPIC) && !reopened.toggle(a)
                && !saved.isFavorite(a) && saved.recent().size() == 2, "independent favorite removal");
        for (int i = 0; i < 13; i++) saved.remember(png(i));
        check(saved.recent().size() == 12 && saved.recent().get(0).id.equals(b.id), "recent cap");
        check(saved.toggle(a, "../ignored") && saved.favorites().get(0).topic.isEmpty(), "safe label");
        for (int i = 20; i < 55; i++) check(saved.toggle(png(i)), "fill favorites");
        check(!saved.toggle(b) && saved.favorites().size() == 36 && saved.isFavorite(a),
                "full favorites preserve existing entries");
    }

    private static void custom(File root) throws Exception {
        StickerStore store = store(root, (url, limit) -> { throw new AssertionError("custom must be offline"); });
        Item a = png(11), b = png(12);
        check(store.toggle(a, TOPIC) && store.custom().isEmpty(), "custom album is independent");
        check(store.saveCustom(a, TOPIC) && store.saveCustom(b) && store.saveCustom(a), "idempotent custom save");
        StickerStore reopened = store(root, (url, limit) -> { throw new AssertionError("unexpected request"); });
        List<Item> items = reopened.custom();
        check(items.size() == 2 && items.get(0).id.equals(a.id), "re-import appears first after reload");
        check(TOPIC.equals(items.get(0).topic), "caption mood survives saving and re-opening");
        check(reopened.removeCustom(a) && !store.removeCustom(a) && store.isFavorite(a)
                && store.custom().size() == 1, "remove only the private copy");
        for (int i = 60; i < 95; i++) check(store.saveCustom(png(i)), "fill custom album");
        check(!store.saveCustom(a) && store.saveCustom(b) && store.custom().size() == 36,
                "full album keeps all existing photos and accepts repeats");
    }

    private static void cancel(File root) throws Exception {
        CountDownLatch started = new CountDownLatch(1);
        AtomicBoolean stopped = new AtomicBoolean();
        AtomicInteger calls = new AtomicInteger();
        StickerStore store = store(root, (url, limit) -> {
            calls.incrementAndGet();
            started.countDown();
            try {
                Thread.sleep(3000);
            } catch (InterruptedException cancelled) {
                Thread.currentThread().interrupt();
            }
            throw new IOException();
        });
        Thread caller = new Thread(() -> stopped.set(store.search(TOPIC, 3, null).isEmpty()
                && Thread.currentThread().isInterrupted()));
        caller.start();
        try {
            check(started.await(2, TimeUnit.SECONDS), "start cancellable lookup");
        } finally {
            caller.interrupt();
            caller.join(1200);
        }
        check(stopped.get() && calls.get() == 1, "no retry or cache publish after cancellation");
    }

    private static byte[] utf8(String value) { return value.getBytes(StandardCharsets.UTF_8); }

    private static byte[] image(int color, int width, Bitmap.CompressFormat format) {
        Bitmap bitmap = Bitmap.createBitmap(width, 3, Bitmap.Config.ARGB_8888);
        bitmap.eraseColor(0xff00aa00 | color);
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        check(bitmap.compress(format, 90, bytes), "encode fixture");
        bitmap.recycle();
        return bytes.toByteArray();
    }

    private static Item png(int color) throws IOException {
        return StickerStore.decode(image(color, 3, Bitmap.CompressFormat.PNG));
    }

    private static void invalid(byte[] raw) {
        try {
            StickerStore.decode(raw);
            throw new AssertionError("accepted invalid image");
        } catch (IOException expected) { }
    }

    private static void remove(File file) {
        File[] children = file.listFiles();
        if (children != null) for (File child : children) remove(child);
        file.delete();
    }

    private static void check(boolean ok, String message) {
        if (!ok) throw new AssertionError("StickerStore: " + message);
    }
}
