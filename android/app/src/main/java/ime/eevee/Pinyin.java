package ime.eevee;

import android.content.Context;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;

/** Native EEVEE dictionary shared across editor sessions. */
final class Pinyin {
    private static volatile boolean ready;
    private static native boolean load(String directory);
    private static native byte[] lookup(String spelling);

    // Invoked on a worker. Engine.load expects a directory and keeps its own
    // in-memory copy. Don't leave an extra dictionary on disk after startup.
    static synchronized boolean prepare(Context context) {
        if (ready) return true;
        File dir = new File(context.getCacheDir(), "pinyin");
        File dictionary = new File(dir, "dictionary.tsv");
        try {
            System.loadLibrary("eeveepinyin");
            if (!dir.isDirectory() && !dir.mkdirs()) return false;
            try (InputStream in = context.getAssets().open("pinyin/dictionary.tsv");
                 FileOutputStream out = new FileOutputStream(dictionary)) {
                byte[] buffer = new byte[32768];
                int size;
                while ((size = in.read(buffer)) != -1) out.write(buffer, 0, size);
            }
            ready = load(dir.getAbsolutePath());
        } catch (IOException | UnsatisfiedLinkError error) {
            return false;
        } finally {
            dictionary.delete();
        }
        return ready;
    }

    static String[] candidates(String spelling) {
        byte[] bytes = ready && !spelling.isEmpty() ? lookup(spelling) : null;
        if (bytes == null) return new String[0];
        return new String(bytes, StandardCharsets.UTF_8).split("\n");
    }
}
