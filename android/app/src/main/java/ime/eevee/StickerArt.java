package ime.eevee;

import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.Rect;
import android.graphics.Shader;
import android.graphics.Typeface;
import android.text.Layout;
import android.text.StaticLayout;
import android.text.TextPaint;
import android.text.TextUtils;

import java.io.ByteArrayOutputStream;

/** Original, offline reaction stickers. Each render owns its canvas and paints. */
final class StickerArt {
    private enum Mood {
        WAIT("期待", "蹲一个", "然后呢？", "搓手等更新"),
        HUG("抱抱", "抱一下", "我在呢", "给你一个大大的抱抱"),
        SPEECHLESS("无语", "这也行？", "你认真的？", "我选择沉默"),
        HAPPY("开心", "开心到冒泡", "今天真不错", "快乐加倍"),
        LAUGH("哈哈", "笑出声了", "哈哈哈哈哈", "先让我笑会儿"),
        SAD("难过", "呜呜呜", "有点难过", "让我缓缓"),
        THANKS("谢谢", "谢谢你呀", "感激不尽", "这份心意收到啦"),
        ANGRY("生气", "气鼓鼓", "哼！", "我要闹了"),
        SLEEP("晚安", "晚安啦", "梦里见", "明天再聊"),
        OK("收到", "收到！", "交给我吧", "妥妥的"),
        CHEER("加油", "你可以的", "冲呀！", "我给你打气"),
        LOVE("喜欢", "喜欢你", "心动了", "给你比心"),
        WOW("惊讶", "哇！", "真的假的？", "还有这种事？"),
        HURT("委屈", "委屈巴巴", "求安慰", "我先抹把泪"),
        SHY("害羞", "怪不好意思的", "别夸啦", "脸红了"),
        REST("摸鱼", "摸会儿鱼", "歇五分钟", "假装很忙"),
        MORNING("早安", "早呀", "今天也要元气满满", "起床啦"),
        WAVE("再见", "回头见", "拜拜啦", "下次聊"),
        AWKWARD("尴尬", "打扰了", "当我没说", "脚趾开工了"),
        YAY("好耶", "好耶！", "终于等到啦", "撒花！"),
        OTHER("", "来啦", "懂你", "就这么愉快地决定了");

        final String key;
        final String[] lines;

        Mood(String key, String... lines) {
            this.key = key;
            this.lines = lines;
        }

        static Mood of(String topic) {
            if (topic != null) {
                for (Mood mood : values()) if (topic.contains(mood.key)) return mood;
            }
            return OTHER;
        }
    }

    static String[] suggestions(String topic) {
        return Mood.of(topic).lines.clone();
    }

    static byte[] png(Bitmap bitmap) {
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        if (!bitmap.compress(Bitmap.CompressFormat.PNG, 100, bytes))
            throw new IllegalStateException("表情图片保存失败");
        return bytes.toByteArray();
    }

    /** The caption has its own strip, so changing its position never crops the image. */
    static Bitmap caption(Bitmap original, String text, boolean top, int size, int color) {
        int w = original.getWidth(), h = original.getHeight();
        // Keep room for the caption when a photo becomes a PNG in the 4 MiB sticker store.
        float scale = Math.min(1f, 960f / Math.max(w, h));
        int width = Math.max(1, Math.round(w * scale));
        int height = Math.max(1, Math.round(h * scale));
        String title = text == null ? "" : text.trim();
        int padding = Math.max(1, width / 36);
        int band = 0;
        StaticLayout layout = null;
        if (!title.isEmpty()) {
            TextPaint font = new TextPaint(Paint.ANTI_ALIAS_FLAG | Paint.SUBPIXEL_TEXT_FLAG);
            font.setColor(color);
            font.setTypeface(Typeface.DEFAULT_BOLD);
            font.setTextSize(Math.max(1, width * (size <= 0 ? .068f : size == 1 ? .09f : .115f)));
            int inner = Math.max(1, width - padding * 2);
            layout = StaticLayout.Builder.obtain(title, 0, title.length(), font, inner)
                    .setAlignment(Layout.Alignment.ALIGN_CENTER)
                    .setMaxLines(3).setEllipsize(TextUtils.TruncateAt.END)
                    .setIncludePad(true).build();
            band = layout.getHeight() + padding * 2;
        }
        Bitmap out = Bitmap.createBitmap(width, height + band, Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(out);
        int y = top ? band : 0;
        Bitmap source = original.getConfig() == Bitmap.Config.HARDWARE
                ? original.copy(Bitmap.Config.ARGB_8888, false) : original;
        try {
            canvas.drawBitmap(source, null, new Rect(0, y, width, y + height),
                    new Paint(Paint.FILTER_BITMAP_FLAG));
        } finally {
            if (source != original) source.recycle();
        }
        if (layout != null) {
            Paint background = new Paint();
            background.setColor(Color.luminance(color) > .18f ? 0xff191820 : Color.WHITE);
            int start = top ? 0 : height;
            canvas.drawRect(0, start, width, start + band, background);
            canvas.translate(padding, start + padding);
            layout.draw(canvas);
        }
        return out;
    }

    private static final int INK = 0xff422c36;
    private static final int ROSE = 0xffff6584;
    private static final int GOLD = 0xffffcf47;
    private static final int WATER = 0xff77dafa;
    private static final int[] COATS = {0xffffdab1, 0xfffff9f1, 0xffffb364, 0xff94e0c9, 0xffccbafa, 0xffffdf67};
    private static final int[] SHADES = {0xffee9d77, 0xffffc9d7, 0xffe4783e, 0xff4cbaaa, 0xff9d88d9, 0xfffcae33};

    private final Canvas canvas;
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Mood mood;
    private final int kind, coat, shade;
    private boolean outline;

    private StickerArt(Bitmap out, Mood mood, int kind) {
        this.canvas = new Canvas(out);
        this.mood = mood;
        this.kind = kind;
        this.coat = COATS[kind];
        this.shade = SHADES[kind];
        paint.setStrokeJoin(Paint.Join.ROUND);
        paint.setStrokeCap(Paint.Cap.ROUND);
    }

    static Bitmap reaction(String topic, int variant) {
        Bitmap out = Bitmap.createBitmap(512, 512, Bitmap.Config.ARGB_8888);
        StickerArt art = new StickerArt(out, Mood.of(topic), Math.floorMod(variant, COATS.length));
        // Draw a single white cut line behind the overlapping ears, feet and paws.
        art.draw(true);
        art.draw(false);
        return out;
    }

    private void draw(boolean border) {
        outline = border;
        canvas.save();
        canvas.rotate((kind % 3 - 1) * 4, 256, 275);
        for (int side : new int[]{-1, 1}) {
            canvas.save();
            canvas.scale(side, 1, 256, 0);
            ear();
            patch(oval(356, 421, 48, 33), coat);
            canvas.restore();
        }
        Path body = start(256, 114);
        body.cubicTo(365, 114, 405, 180, 423, 261);
        body.cubicTo(455, 380, 414, 441, 256, 441);
        body.cubicTo(98, 441, 57, 380, 89, 261);
        body.cubicTo(107, 180, 147, 114, 256, 114);
        body.close();
        if (!outline) paint.setShader(new LinearGradient(0, 276, 0, 444, coat, shade, Shader.TileMode.CLAMP));
        patch(body, coat);
        if (!outline) {
            fill(oval(256, 392, 86, 39), 0x63ffffff);
            markings();
            face();
        }
        if (mood == Mood.HUG || mood == Mood.LOVE) heart(256, 387, 65);
        paw(false);
        paw(true);
        canvas.restore();
        accents();
    }

    // Mirror the right ear across the centre of the head.
    private void ear() {
        canvas.save();
        canvas.rotate(kind == 2 ? 23 : 16, 346, 156);
        switch (kind) {
            case 0:
                patch(oval(341, 134, 42, 38), shade);
                break;
            case 1:
                patch(oval(335, 115, 38, 76), coat);
                if (!outline) fill(oval(335, 110, 19, 48), 0xffffacbe);
                break;
            case 2:
                Path tip = start(292, 156);
                tip.cubicTo(306, 115, 342, 57, 361, 88);
                tip.quadTo(380, 120, 392, 204);
                tip.close();
                patch(tip, coat);
                if (!outline) fill(oval(347, 143, 17, 29), 0xffff8272);
                break;
            case 3:
                Path leaf = start(274, 181);
                leaf.cubicTo(252, 94, 300, 85, 343, 66);
                leaf.quadTo(362, 153, 274, 181);
                patch(leaf, 0xff60bd75);
                if (!outline) line(281, 146, 312, 108, 6, 0xff357352);
                break;
            case 4:
                patch(oval(372, 151, 56, 53), coat);
                if (!outline) fill(oval(372, 155, 33, 31), shade);
                break;
            default:
                patch(oval(296, 114, 24, 43), shade);
        }
        canvas.restore();
    }

    private void markings() {
        if (kind == 2) {
            for (int x = 224; x <= 288; x += 32)
                fill(oval(x, 150, 10, x == 256 ? 27 : 20), shade);
        } else {
            canvas.save();
            canvas.rotate(-28, 179, 165);
            fill(oval(179, 165, 27, 10), 0xafffffff);
            fill(oval(143, 170, 6, 6), 0xafffffff);
            canvas.restore();
        }
        if (kind == 0 || kind == 4) {
            fill(oval(256, 298, 55, 42), 0xbafff5ec);
            fill(oval(256, 273, 12, 8), INK);
        }
        if (kind == 5) fill(oval(256, 297, 54, 26), 0xfffb9141);
    }

    private void face() {
        for (int x = 176; x <= 336; x += 160) {
            int cheek = x == 176 ? 142 : 370;
            boolean flushed = mood == Mood.SHY || mood == Mood.ANGRY || mood == Mood.LOVE;
            fill(oval(cheek, 303, flushed ? 43 : 33, flushed ? 24 : 17),
                    flushed ? 0xcfff6678 : 0xa8ff8493);
            for (int i = -9; i <= 9; i += 9)
                line(cheek + i, 307, cheek + i + 4, 299, 4, 0xaafff5e1);
            eye(x);
        }
        switch (mood) {
            case LAUGH: case HAPPY: case MORNING: case YAY: case CHEER:
                Path smile = start(210, 287);
                smile.quadTo(256, 294, 302, 287);
                smile.cubicTo(299, 361, 213, 361, 210, 287);
                smile.close();
                fill(smile, INK);
                canvas.save();
                canvas.clipPath(smile);
                fill(oval(256, 341, 38, 23), ROSE);
                canvas.restore();
                break;
            case SPEECHLESS: case AWKWARD:
                line(234, 300, 278, 300, 9, INK);
                break;
            case WOW: case WAIT: case SLEEP:
                fill(oval(256, 305, mood == Mood.WOW ? 21 : 12, mood == Mood.WOW ? 26 : 13), INK);
                break;
            case ANGRY: case HURT: case SAD:
                arc(227, 314, 256, 278, 285, 314);
                break;
            default:
                arc(224, 292, 236, 320, 256, 298);
                arc(256, 298, 276, 320, 288, 292);
        }
    }

    private void eye(int x) {
        int side = x < 256 ? -1 : 1;
        switch (mood) {
            case LOVE:
                heart(x, 252, 39);
                return;
            case WAIT: case HURT: case SAD: case WOW:
                if (mood == Mood.HURT || mood == Mood.SAD)
                    arc(x - 23 * side, 194, x, 212, x + 22 * side, 208);
                fill(oval(x, 254, 33, 37), INK);
                fill(oval(x, 271, 24, 13), mood == Mood.WAIT ? 0xffc48143 : 0xff826d9f);
                fill(oval(x - 10, 240, 12, 12), Color.WHITE);
                fill(oval(x + 12, 261, 6, 6), Color.WHITE);
                if (mood == Mood.SAD) {
                    line(x + 12 * side, 284, x + 28 * side, 343, 24, WATER);
                    line(x + 12 * side, 284, x + 22 * side, 322, 5, Color.WHITE);
                }
                if (mood == Mood.HURT) fill(oval(x + 12 * side, 283, 24, 10), WATER);
                return;
            case LAUGH: case CHEER:
                line(x + side * 24, 226, x - side * 19, 251, 14, INK);
                line(x + side * 24, 274, x - side * 19, 251, 14, INK);
                return;
            case SPEECHLESS: case AWKWARD: case REST:
                line(x - 29, 247, x + 29, 247, 12, INK);
                if (mood != Mood.SPEECHLESS) fill(oval(x - 10, 255, 15, 17), INK);
                return;
            case SLEEP: case SHY:
                arc(x - 26, 246, x, 276, x + 26, 246);
                return;
            case HAPPY: case THANKS: case HUG: case YAY: case WAVE:
                arc(x - 27, 262, x, 214, x + 27, 262);
                return;
            case MORNING: case OK:
                if (side == 1) {
                    arc(x - 27, 258, x, 225, x + 27, 258);
                    return;
                }
                break;
            case ANGRY:
                line(x + 28 * side, 213, x - 24 * side, 235, 13, INK);
                break;
            default:
                break;
        }
        fill(oval(x, 254, 17, 24), INK);
        fill(oval(x - 4, 245, 6, 6), Color.WHITE);
    }

    private void paw(boolean right) {
        canvas.save();
        if (!right) canvas.scale(-1, 1, 256, 0);
        int x = 381, y = 379, angle = -21;
        switch (mood) {
            case CHEER: case YAY: case HAPPY: case MORNING:
                x = 430;
                y = 326;
                angle = 30;
                break;
            case OK: case WAVE:
                if (right) {
                    x = 415;
                    y = 306;
                    angle = mood == Mood.OK ? -15 : 24;
                }
                break;
            case THANKS: case WAIT: case SLEEP:
                x = 291;
                y = 383;
                angle = -30;
                break;
            case HUG: case LOVE:
                x = 330;
                y = 373;
                angle = -48;
                break;
            case SHY: case WOW: case HURT:
                x = 350;
                y = 338;
                angle = -22;
                break;
            default:
                break;
        }
        canvas.rotate(angle, x, y);
        patch(oval(x, y, 35, 47), coat);
        if (!outline) {
            fill(oval(x, y + 4, 15, 12), 0x8aff8e88);
            for (int i = -12; i <= 12; i += 12)
                fill(oval(x + i, y - 13 - (i == 0 ? 5 : 0), 4, 5), 0xcfff8e88);
        }
        canvas.restore();
    }

    private void accents() {
        switch (mood) {
            case HUG: case LOVE: case SHY: case THANKS:
                heart(62, 187, 28);
                heart(446, 101, 37);
                break;
            case SAD: case HURT: case LAUGH: case AWKWARD:
                drop(447, 160, 24);
                if (mood == Mood.LAUGH || mood == Mood.SAD) drop(65, 210, 18);
                break;
            case REST: case SPEECHLESS:
                for (int i = 0; i < 3; i++) patch(oval(397 + i * 35, 83 - i * 10, 8, 8), INK);
                break;
            case ANGRY:
                canvas.save();
                canvas.rotate(14, 418, 133);
                for (int i = 0; i < 4; i++) {
                    Path stress = start(427, 95);
                    stress.quadTo(425, 123, 456, 124);
                    mark(stress, 0xffec3c37);
                    canvas.rotate(90, 418, 133);
                }
                canvas.restore();
                break;
            case SLEEP:
                for (int i = 0; i < 2; i++) {
                    int x = 393 + 39 * i, y = 136 - 68 * i, d = 22 + i * 14;
                    Path z = start(x, y);
                    z.lineTo(x + d, y);
                    z.lineTo(x, y + d);
                    z.lineTo(x + d, y + d);
                    mark(z, 0xff6d54ab);
                }
                break;
            case WOW: case WAVE: case CHEER: case YAY:
                for (int side : new int[]{-1, 1}) {
                    if (mood == Mood.WAVE && side < 0) continue;
                    canvas.save();
                    canvas.scale(side, 1, 256, 0);
                    Path rays = start(422, 199);
                    rays.lineTo(451, 167);
                    rays.moveTo(440, 225);
                    rays.lineTo(476, 212);
                    mark(rays, 0xfffc9342);
                    canvas.restore();
                }
                if (mood == Mood.YAY) star(254, 69, 34);
                break;
            default:
                star(60, 206, 31);
                star(446, 142, 36);
                star(469, 84, 16);
        }
    }

    private void heart(float x, float y, float r) {
        Path p = start(x, y - r * .5f);
        p.cubicTo(x - r * .85f, y - r * 1.4f, x - r * 1.7f, y, x, y + r * .88f);
        p.cubicTo(x + r * 1.7f, y, x + r * .85f, y - r * 1.4f, x, y - r * .5f);
        p.close();
        patch(p, ROSE);
        if (!outline) fill(oval(x - .48f * r, y - .44f * r, .13f * r, .1f * r), Color.WHITE);
    }

    private void star(int x, int y, int r) {
        Path p = start(x, y - r);
        p.quadTo(x + 4, y - 4, x + r, y);
        p.quadTo(x + 4, y + 4, x, y + r);
        p.quadTo(x - 4, y + 4, x - r, y);
        p.quadTo(x - 4, y - 4, x, y - r);
        patch(p, GOLD);
    }

    private void drop(int x, int y, int r) {
        Path p = start(x, y - r * 2);
        p.cubicTo(x + r * 3, y + r * 2, x - r * 3, y + r * 2, x, y - r * 2);
        patch(p, WATER);
        if (!outline) fill(oval(x - 6, y + 5, 5, 8), Color.WHITE);
    }

    private static Path start(float x, float y) {
        Path p = new Path();
        p.moveTo(x, y);
        return p;
    }

    private static Path oval(float x, float y, float rx, float ry) {
        Path p = new Path();
        p.addOval(x - rx, y - ry, x + rx, y + ry, Path.Direction.CW);
        return p;
    }

    private void fill(Path p, int color) {
        paint.setStyle(Paint.Style.FILL);
        paint.setColor(color);
        canvas.drawPath(p, paint);
    }

    private void stroke(Path p, float width, int color) {
        paint.setColor(color);
        paint.setStyle(Paint.Style.STROKE);
        paint.setStrokeWidth(width);
        canvas.drawPath(p, paint);
    }

    private void patch(Path p, int color) {
        fill(p, outline ? Color.WHITE : color);
        paint.setShader(null);
        stroke(p, outline ? 26 : 8, outline ? Color.WHITE : INK);
    }

    private void arc(float x, float y, float cx, float cy, float endX, float endY) {
        Path p = start(x, y);
        p.quadTo(cx, cy, endX, endY);
        stroke(p, 11, INK);
    }

    private void line(int x, int y, int endX, int endY, float width, int color) {
        Path p = start(x, y);
        p.lineTo(endX, endY);
        stroke(p, width, color);
    }

    private void mark(Path p, int color) {
        stroke(p, outline ? 30 : 13, outline ? Color.WHITE : color);
    }
}
