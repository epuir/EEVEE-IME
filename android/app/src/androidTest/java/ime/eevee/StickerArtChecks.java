package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Color;

import java.util.Arrays;
import java.util.HashSet;
import java.util.Set;

final class StickerArtChecks {
    static void run(Context context) throws Exception {
        Set<String> phrases = new HashSet<>();
        for (String topic : "期待 抱抱 无语 开心 哈哈哈 难过 谢谢 生气 晚安 收到 加油 喜欢 惊讶 委屈 害羞 摸鱼 早安 再见 尴尬 好耶 未知".split(" ")) {
            String[] options = StickerArt.suggestions(topic);
            if (new HashSet<>(Arrays.asList(options)).size() < 3 || !phrases.add(options[0]))
                throw new AssertionError("Missing or duplicate suggestions for " + topic);
        }
        Set<Integer> variants = new HashSet<>();
        for (int i = 0; i < 6; i++) {
            Bitmap sticker = StickerArt.reaction("抱抱", i);
            try {
                if (sticker.getWidth() != 512 || sticker.getHeight() != 512
                        || Color.alpha(sticker.getPixel(0, 0)) != 0
                        || Color.alpha(sticker.getPixel(256, 256)) != 255)
                    throw new AssertionError("Missing sticker silhouette");
                byte[] png = StickerArt.png(sticker);
                if (!variants.add(Arrays.hashCode(png))) throw new AssertionError("Repeated variant");
                if (i == 0) {
                    Bitmap decoded = BitmapFactory.decodeByteArray(png, 0, png.length);
                    if (decoded == null || decoded.getPixel(256, 256) != sticker.getPixel(256, 256)
                            || Color.alpha(decoded.getPixel(0, 0)) != 0)
                        throw new AssertionError("PNG lost color or transparency");
                    decoded.recycle();
                }
            } finally {
                sticker.recycle();
            }
        }
        Bitmap photo = Bitmap.createBitmap(360, 240, Bitmap.Config.ARGB_8888);
        try {
            photo.eraseColor(0xff248681);
            photo.setPixel(359, 239, 0xffd34763);
            photo.setPixel(0, 0, Color.TRANSPARENT);
            int previous = 0;
            for (int i = 0; i < 3; i++) {
                int height = checkCaption(photo, true, i, Color.WHITE);
                if (height <= previous || height != checkCaption(photo, false, i, Color.BLACK))
                    throw new AssertionError("Inconsistent sticker text sizes");
                previous = height;
            }
            Bitmap plain = StickerArt.caption(photo, "  ", false, 0, Color.BLACK);
            if (plain == photo || !plain.sameAs(photo)) throw new AssertionError("Empty caption changed pixels");
            plain.recycle();
        } finally {
            photo.recycle();
        }
        Bitmap wide = Bitmap.createBitmap(1800, 900, Bitmap.Config.ARGB_8888);
        try {
            wide.eraseColor(Color.CYAN);
            Bitmap result = StickerArt.caption(wide, "今晚吃什么？\n我想吃火锅！", false, 2, Color.YELLOW);
            try {
                int h = result.getWidth() / 2;
                if (result.getWidth() > 960 || result.getHeight() <= h
                        || result.getPixel(0, h - 1) != Color.CYAN || result.getPixel(0, h) == Color.CYAN)
                    throw new AssertionError("Resized sticker lost aspect ratio");
            } finally {
                result.recycle();
            }
        } finally {
            wide.recycle();
        }
    }

    private static int checkCaption(Bitmap photo, boolean top, int size, int color) {
        Bitmap result = StickerArt.caption(photo, "抱抱你", top, size, color);
        try {
            int band = result.getHeight() - photo.getHeight();
            int y = top ? band : 0;
            if (result.getWidth() != 360 || band <= 0 || result.getPixel(0, y) != Color.TRANSPARENT
                    || result.getPixel(180, y + 120) != 0xff248681
                    || result.getPixel(359, y + 239) != 0xffd34763)
                throw new AssertionError("Caption displaced or covered the original");
            int start = top ? 0 : photo.getHeight();
            int background = result.getPixel(0, start);
            if ((Color.luminance(background) > .5f) == (color == Color.WHITE))
                throw new AssertionError("Caption lacks contrast");
            int[] pixels = new int[band * 360];
            result.getPixels(pixels, 0, 360, 0, start, 360, band);
            for (int pixel : pixels) if (pixel != background) return band;
            throw new AssertionError("Caption contains no text");
        } finally {
            result.recycle();
        }
    }
}
