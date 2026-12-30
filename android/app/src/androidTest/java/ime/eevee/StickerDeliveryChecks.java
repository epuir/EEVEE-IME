package ime.eevee;

import android.content.ClipData;
import android.content.ContentResolver;
import android.content.Context;
import android.content.pm.ProviderInfo;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.net.Uri;
import android.os.Bundle;
import android.os.ParcelFileDescriptor;
import android.provider.OpenableColumns;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputConnection;
import android.view.inputmethod.InputConnectionWrapper;
import android.view.inputmethod.InputContentInfo;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileNotFoundException;
import java.io.InputStream;
import java.util.Arrays;

/** Uses a fake editor and a clip sink. Never reads or changes the device clipboard. */
final class StickerDeliveryChecks {
    private static final class Editor extends InputConnectionWrapper {
        InputContentInfo content;
        int attempts;
        boolean accepts;

        Editor() { super(null, false); }

        @Override public boolean commitContent(InputContentInfo image, int flags, Bundle options) {
            if (flags != InputConnection.INPUT_CONTENT_GRANT_READ_URI_PERMISSION || options != null ||
                    image.getLinkUri() != null || !image.getDescription().hasMimeType("image/png")) {
                throw new AssertionError("Expected one read grant and the actual image type");
            }
            attempts++;
            content = image;
            return accepts;
        }
    }

    private static byte[] png(int width) {
        Bitmap image = Bitmap.createBitmap(width, 3, Bitmap.Config.ARGB_8888);
        try {
            ByteArrayOutputStream bytes = new ByteArrayOutputStream();
            if (!image.compress(Bitmap.CompressFormat.PNG, 100, bytes)) throw new AssertionError("PNG encode failed");
            return bytes.toByteArray();
        } finally {
            image.recycle();
        }
    }

    private static void denied(ContentResolver resolver, Uri uri, String mode) throws Exception {
        try (ParcelFileDescriptor fd = resolver.openFileDescriptor(uri, mode)) {
            if (fd != null) throw new AssertionError("Unexpected access to " + uri + " in mode " + mode);
        } catch (FileNotFoundException | SecurityException expected) {
            // Either the provider or the framework rejected the request.
        }
    }

    static void run(Context context) throws Exception {
        String authority = context.getPackageName() + ".stickers";
        ProviderInfo provider = context.getPackageManager().resolveContentProvider(authority, 0);
        if (provider == null || provider.exported || !provider.grantUriPermissions) {
            throw new AssertionError("Sticker provider must require temporary URI grants");
        }
        ContentResolver resolver = context.getContentResolver();
        Editor editor = new Editor();
        EditorInfo info = new EditorInfo();
        byte[] bytes = png(6);
        ClipData[] copied = { null };
        info.contentMimeTypes = new String[]{"image/*"};
        editor.accepts = true;
        StickerDelivery.Result inserted = StickerDelivery.commit(context, editor, info, StickerDelivery.prepare(context, bytes, "image/png"),
                clip -> { throw new AssertionError("Successful insertion must not replace the clipboard"); });
        if (!inserted.success || !inserted.message.contains("已插入") || editor.attempts != 1) {
            throw new AssertionError(inserted.message);
        }
        Uri uri = editor.content.getContentUri();
        try {
            if (!"content".equals(uri.getScheme()) || !authority.equals(uri.getAuthority()) ||
                    !"image/png".equals(resolver.getType(uri))) throw new AssertionError("Bad image URI");
            try (Cursor row = resolver.query(uri, new String[]{OpenableColumns.SIZE, OpenableColumns.DISPLAY_NAME, "_data"},
                    null, null, null)) {
                if (row == null || !row.moveToFirst() || row.getLong(0) != bytes.length ||
                        !row.getString(1).endsWith(".png") || !row.isNull(2)) throw new AssertionError("Unsafe metadata");
            }
            try (InputStream input = resolver.openInputStream(uri)) {
                byte[] actual = new byte[bytes.length];
                int offset = 0;
                while (offset < actual.length) {
                    int read = input.read(actual, offset, actual.length - offset);
                    if (read <= 0) throw new AssertionError("Truncated transfer");
                    offset += read;
                }
                if (input.read() != -1 || !Arrays.equals(actual, bytes)) throw new AssertionError("Changed image");
            }
            denied(resolver, uri, "rw");
            denied(resolver, uri.buildUpon().appendQueryParameter("file", "unrelated").build(), "r");
            denied(resolver, uri.buildUpon().appendPath(uri.getLastPathSegment()).build(), "r");
            File cached = new File(new File(context.getCacheDir(), "sticker-transfers"), uri.getLastPathSegment());
            if (!cached.setLastModified(System.currentTimeMillis() - 7200000L)) throw new AssertionError("Could not age test file");
            denied(resolver, uri, "r");
        } finally {
            StickerProvider.discard(context, uri);
        }
        editor.accepts = false;
        for (String pattern : new String[]{"image/gif", "image/png"}) {
            copied[0] = null;
            info.contentMimeTypes = new String[]{pattern};
            StickerDelivery.Result status = StickerDelivery.commit(context, editor, info,
                    StickerDelivery.prepare(context, bytes, "image/png"), clip -> copied[0] = clip);
            if (copied[0] == null) throw new AssertionError("Missing clipboard fallback");
            Uri fallback = copied[0].getItemAt(0).getUri();
            try {
                if (!status.success || !status.message.contains("已复制") || !status.message.contains("粘贴") ||
                        editor.attempts != (pattern.equals("image/gif") ? 1 : 2) ||
                        !copied[0].getDescription().hasMimeType("image/png") ||
                        !"image/png".equals(resolver.getType(fallback))) throw new AssertionError(status.message);
            } finally {
                StickerProvider.discard(context, fallback);
            }
        }
        StickerDelivery.Result failure = StickerDelivery.commit(context, null, null, StickerDelivery.prepare(context, bytes, "image/png"),
                clip -> { throw new SecurityException("Blocked test clipboard"); });
        if (failure.success || !failure.message.contains("未能")) throw new AssertionError(failure.message);
        for (byte[] bad : new byte[][]{bytes, png(2049), new byte[4 * 1024 * 1024 + 1], new byte[0]}) {
            StickerDelivery.Result result = StickerDelivery.commit(context, editor, info,
                    StickerDelivery.prepare(context, bad, bad == bytes ? "image/gif" : "image/png"),
                    clip -> { throw new AssertionError("Invalid image reached clipboard"); });
            if (result.success || editor.attempts != 2) throw new AssertionError("Invalid image was offered");
        }
    }
}
