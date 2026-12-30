package ime.eevee;

import android.content.ContentProvider;
import android.content.ContentValues;
import android.content.Context;
import android.database.Cursor;
import android.database.MatrixCursor;
import android.graphics.BitmapFactory;
import android.net.Uri;
import android.os.ParcelFileDescriptor;
import android.provider.OpenableColumns;

import java.io.File;
import java.io.FileNotFoundException;
import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.LinkOption;
import java.util.Arrays;
import java.util.Comparator;
import java.util.Objects;
import java.util.UUID;
import java.util.regex.Pattern;

/** Read-only, single-image grants. No original photo or favourite path is shared. */
public final class StickerProvider extends ContentProvider {
    private static final int MAX_BYTES = 4 * 1024 * 1024, MAX_EDGE = 2048, KEEP = 12;
    private static final long LIFETIME = 60 * 60 * 1000L;
    private static final Pattern NAME = Pattern.compile("[0-9a-f]{32}\\.(png|jpeg|gif|webp)");
    private static final String[] COLUMNS = { OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE };

    @Override public boolean onCreate() { return true; }

    private static File directory(Context context) {
        return new File(Objects.requireNonNull(context.getCacheDir()), "sticker-transfers");
    }

    private static Uri address(Context context, String name) {
        return new Uri.Builder().scheme("content").authority(context.getPackageName() + ".stickers")
                .appendPath(name).build();
    }

    private static boolean fresh(File file) {
        long age = System.currentTimeMillis() - file.lastModified();
        return age >= 0 && age < LIFETIME && file.length() > 0 && file.length() <= MAX_BYTES;
    }

    static synchronized Uri stage(Context context, byte[] bytes, String mime) throws IOException {
        if (bytes == null || bytes.length == 0 || bytes.length > MAX_BYTES ||
                !("image/png".equals(mime) || "image/jpeg".equals(mime) ||
                        "image/gif".equals(mime) || "image/webp".equals(mime))) throw new IllegalArgumentException();
        BitmapFactory.Options bounds = new BitmapFactory.Options();
        bounds.inJustDecodeBounds = true;
        BitmapFactory.decodeByteArray(bytes, 0, bytes.length, bounds);
        if (!mime.equals(bounds.outMimeType) || bounds.outWidth <= 0 || bounds.outHeight <= 0 ||
                bounds.outWidth > MAX_EDGE || bounds.outHeight > MAX_EDGE) throw new IllegalArgumentException();

        File dir = directory(context);
        if (!dir.mkdir() && !Files.isDirectory(dir.toPath(), LinkOption.NOFOLLOW_LINKS)) throw new IOException();
        File[] old = dir.listFiles((parent, name) -> NAME.matcher(name).matches());
        if (old == null) throw new IOException();
        String name = UUID.randomUUID().toString().replace("-", "") + "." + mime.substring(6);
        File image = new File(dir, name);
        if (!image.createNewFile()) throw new IOException();
        try {
            Files.write(image.toPath(), bytes);
        } catch (IOException | RuntimeException failure) {
            image.delete();
            throw failure;
        }
        Arrays.sort(old, Comparator.comparingLong(File::lastModified).reversed());
        for (int i = 0; i < old.length; i++) {
            if (i >= KEEP - 1 || !fresh(old[i])) old[i].delete();
        }
        return address(context, name);
    }

    private static File resolve(Context context, Uri uri) {
        String name = uri == null ? null : uri.getLastPathSegment();
        if (name == null || !NAME.matcher(name).matches() || !address(context, name).equals(uri)) return null;
        File dir = directory(context);
        File file = new File(dir, name);
        if (!Files.isDirectory(dir.toPath(), LinkOption.NOFOLLOW_LINKS) ||
                !Files.isRegularFile(file.toPath(), LinkOption.NOFOLLOW_LINKS)) return null;
        // Enforce expiry at read time, including after process restart and
        // while the clipboard still holds a valid Android URI grant.
        if (fresh(file)) return file;
        file.delete();
        return null;
    }

    static void discard(Context context, Uri uri) {
        File file = resolve(context, uri);
        if (file != null) file.delete();
    }

    @Override public String getType(Uri uri) {
        File file = resolve(getContext(), uri);
        if (file == null) return null;
        String name = file.getName();
        return "image/" + name.substring(name.lastIndexOf('.') + 1);
    }

    @Override public ParcelFileDescriptor openFile(Uri uri, String mode) throws FileNotFoundException {
        File file = "r".equals(mode) ? resolve(getContext(), uri) : null;
        if (file == null) throw new FileNotFoundException("图片已过期或不可读取");
        return ParcelFileDescriptor.open(file, ParcelFileDescriptor.MODE_READ_ONLY);
    }

    @Override public Cursor query(Uri uri, String[] projection, String selection, String[] args, String order) {
        File file = resolve(getContext(), uri);
        if (file == null) return null;
        MatrixCursor cursor = new MatrixCursor(projection == null ? COLUMNS : projection, 1);
        MatrixCursor.RowBuilder row = cursor.newRow();
        for (String key : cursor.getColumnNames()) {
            if (OpenableColumns.DISPLAY_NAME.equals(key)) row.add(file.getName());
            else if (OpenableColumns.SIZE.equals(key)) row.add(file.length());
            else row.add(null);
        }
        return cursor;
    }

    @Override public Uri insert(Uri uri, ContentValues values) { throw new UnsupportedOperationException(); }
    @Override public int update(Uri uri, ContentValues values, String where, String[] args) { throw new UnsupportedOperationException(); }
    @Override public int delete(Uri uri, String where, String[] args) { throw new UnsupportedOperationException(); }
}
