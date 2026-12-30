package ime.eevee;

import android.content.ClipData;
import android.content.ClipDescription;
import android.content.ClipboardManager;
import android.content.Context;
import android.net.Uri;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputConnection;
import android.view.inputmethod.InputContentInfo;

import java.io.IOException;
import java.util.function.Consumer;

/** Called only after the user selects a picture. The editor owns any later send action. */
final class StickerDelivery {
    private StickerDelivery() {}

    static final class Result {
        final boolean success;
        final String message;

        private Result(boolean success, String message) {
            this.success = success;
            this.message = message;
        }
    }

    // File preparation runs off the IME thread. Resolve the input connection only after
    // the editor session has been checked again on the main thread.
    static final class Prepared {
        final Uri uri;
        final String mime, error;

        private Prepared(Uri uri, String mime, String error) {
            this.uri = uri;
            this.mime = mime;
            this.error = error;
        }

        Result insert(Context context, InputConnection connection, EditorInfo editor) {
            return commit(context, connection, editor, this,
                    clip -> context.getSystemService(ClipboardManager.class).setPrimaryClip(clip));
        }
    }

    static Prepared prepare(Context context, byte[] bytes, String mime) {
        try {
            return new Prepared(StickerProvider.stage(context, bytes, mime), mime, null);
        } catch (IllegalArgumentException invalid) {
            return new Prepared(null, mime, "图片格式或尺寸不支持");
        } catch (IOException | RuntimeException failure) {
            return new Prepared(null, mime, "无法暂存图片，请检查存储空间");
        }
    }

    static Result commit(Context context, InputConnection connection, EditorInfo editor, Prepared imageFile,
                         Consumer<ClipData> copy) {
        if (imageFile.error != null) return new Result(false, imageFile.error);
        Uri uri = imageFile.uri;
        String mime = imageFile.mime;
        ClipDescription description = new ClipDescription("伊布表情", new String[]{mime});
        if (connection != null && editor != null && editor.contentMimeTypes != null) {
            for (String type : editor.contentMimeTypes) {
                if (type == null || !description.hasMimeType(type)) continue;
                try {
                    InputContentInfo image = new InputContentInfo(uri, description, null);
                    if (connection.commitContent(image, InputConnection.INPUT_CONTENT_GRANT_READ_URI_PERMISSION, null)) {
                        return new Result(true, "已插入图片");
                    }
                } catch (RuntimeException | AbstractMethodError rejected) {
                    // Some editors advertise image support but reject the content at runtime.
                }
                break;
            }
        }
        try {
            copy.accept(new ClipData(description, new ClipData.Item(uri)));
            return new Result(true, "已复制图片，请长按输入框粘贴");
        } catch (RuntimeException failure) {
            StickerProvider.discard(context, uri);
            return new Result(false, "未能插入或复制图片");
        }
    }
}
