package ime.eevee;

import android.content.Context;
import android.content.Intent;
import android.os.Bundle;
import android.util.AtomicFile;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.UUID;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** One large text field per private activity handoff. Do not send source through system_server. */
final class ProgramTransfer {
    private static final String SLOT = "ime.eevee.privateSource";
    private static final String PREFIX = "eevee-transfer-";
    static final int INLINE = 48_000;
    private static final long EXPIRES = 24 * 60 * 60 * 1000L;
    private static final ExecutorService IO = Executors.newSingleThreadExecutor(r ->
            new Thread(r, "eevee-transfer"));
    private static final ConcurrentHashMap<String,String> writing = new ConcurrentHashMap<>();
    private static long lastSweep;

    private ProgramTransfer() {}

    static Intent put(Context c, Intent intent, String key, String text) {
        if (text == null || text.length() <= INLINE) return intent.putExtra(key, text);
        intent.removeExtra(key);
        return intent.putExtra(SLOT, key + "/" + save(c, text));
    }

    static String get(Context c, Intent intent, String key) {
        if (!intent.hasExtra(SLOT)) return intent.getStringExtra(key);
        String id = id(intent.getStringExtra(SLOT), key);
        return id == null ? null : read(c, id);
    }

    static boolean missing(Intent intent, String value) {
        return value == null && intent.hasExtra(SLOT);
    }

    static String take(Context c, Intent intent, String key) {
        String text = get(c, intent, key);
        forget(c, intent, key);
        return text;
    }

    static void forget(Context c, Intent intent, String key) {
        if (intent == null || !intent.hasExtra(SLOT)) return;
        String id = id(intent.getStringExtra(SLOT), key);
        if (id == null) return;
        remove(c, id);
    }

    // A restored discussion can contain both a source document and a conversation.
    static void put(Context c, Bundle state, String key, String text) {
        if (text == null || text.length() <= INLINE) state.putString(key, text);
        else state.putString(SLOT + key, key + "/" + save(c, text));
    }

    static String get(Context c, Bundle state, String key) {
        if (!state.containsKey(SLOT + key)) return state.getString(key);
        String id = id(state.getString(SLOT + key), key);
        return id == null ? null : read(c, id);
    }

    static void forget(Context c, Bundle state, String key) {
        if (state == null || !state.containsKey(SLOT + key)) return;
        String id = id(state.getString(SLOT + key), key);
        if (id != null) remove(c, id);
    }

    private static void remove(Context c, String id) {
        File dir = c.getCacheDir();
        IO.execute(() -> location(dir, id).delete());
    }

    private static String id(String token, String key) {
        if (token == null || !token.startsWith(key + "/")) return null;
        String id = token.substring(key.length() + 1);
        return id.matches("[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}") ? id : null;
    }

    private static AtomicFile location(File dir, String id) {
        return new AtomicFile(new File(dir, PREFIX + id));
    }

    // The receiving screen is normally in this process. Keep the immutable string available
    // until the disk copy is committed, so neither screen waits for fsync or UTF-8 encoding.
    private static String save(Context c, String text) {
        String id = UUID.randomUUID().toString();
        File dir = c.getCacheDir();
        writing.put(id, text);
        IO.execute(() -> {
            AtomicFile file = location(dir, id);
            FileOutputStream out = null;
            try {
                out = file.startWrite();
                out.write(text.getBytes(StandardCharsets.UTF_8));
                file.finishWrite(out);
            } catch (IOException failure) {
                file.failWrite(out);
            } finally {
                writing.remove(id);
            }
            long now = System.currentTimeMillis();
            if (now - lastSweep < 60 * 60 * 1000L) return;
            lastSweep = now;
            File[] old = dir.listFiles((parent, name) -> name.startsWith(PREFIX));
            if (old != null) for (File cached : old)
                if (now - cached.lastModified() > EXPIRES) cached.delete();
        });
        return id;
    }

    private static String read(Context c, String id) {
        if (c == null) return null;
        String text = writing.get(id);
        if (text != null) return text;
        try {
            return new String(location(c.getCacheDir(), id).readFully(), StandardCharsets.UTF_8);
        } catch (IOException missing) {
            return null; // The cache can be reclaimed. Never interpret a token as source.
        }
    }
}
