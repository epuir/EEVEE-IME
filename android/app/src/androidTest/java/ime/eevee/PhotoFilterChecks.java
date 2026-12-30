package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Color;
import android.net.Uri;

import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;

final class PhotoFilterChecks {
    private static final String SIZE = "LUT_3D_SIZE 2\n";
    private static final String SWAP = "0 0 0\n0 0 1\n0 1 0\n0 1 1\n1 0 0\n1 0 1\n1 1 0\n1 1 1";

    static void run(Context target) throws Exception {
        Bitmap original = row(Color.RED, Color.BLUE, Color.GREEN, Color.GRAY, 0xffff0008, 0x80ff0000, 0);
        PhotoFilters local = new PhotoFilters(0, 120, 20, null, 0, 0, 100);
        Bitmap changed = local.render(original);
        check(changed.getPixel(0, 0) == Color.GREEN && original.getPixel(0, 0) == Color.RED, "local hue and original");
        for (int x : new int[]{1, 2, 3, 6})
            check(changed.getPixel(x, 0) == original.getPixel(x, 0), "outside band or neutral");
        check(Color.green(changed.getPixel(4, 0)) == 255, "red wraps through 360");
        check(changed.getPixel(5, 0) == 0x8000ff00, "alpha");
        Bitmap half = new PhotoFilters(0, 120, 20, null, 0, 0, 50).render(original);
        check(half.getPixel(0, 0) == 0xff808000, "overall strength");
        check(new PhotoFilters(0, 240, 20, PhotoLut.WARM, 3, 90, 0).render(original).sameAs(original),
                "zero strength bypasses whole pipeline");

        PhotoLut swap = cube("\ufeff# RGB order\r\nTITLE \"test\"\n" + SIZE + SWAP + " # corner");
        check(swap.apply(0x806bde10) == 0x8010de6b && swap.apply(Color.WHITE) == Color.WHITE, "RGB index and upper boundary");
        PhotoLut corner = cube(SIZE + "0 0 0\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n1 1 1\n");
        check(corner.apply(0xff808080) == 0xff202020, "trilinear product of all three weights");
        PhotoLut limited = cube(SIZE + "DOMAIN_MIN .2 .2 .2\nDOMAIN_MAX .8 .8 .8\n" + SWAP);
        check(limited.apply(0xfff01001) == Color.BLUE, "domain clamping");
        check(cube(SIZE + "LUT_3D_INPUT_RANGE .2 .8\n" + SWAP).apply(0xfff01001) == Color.BLUE,
                "single input range");
        Bitmap pipeline = new PhotoFilters(0, 240, 20, swap, 0, 0, 100).render(original);
        check(pipeline.getPixel(0, 0) == Color.RED && pipeline.getPixel(1, 0) == Color.RED, "local then global");
        check(PhotoLut.WARM.apply(Color.GRAY) != PhotoLut.COOL.apply(Color.GRAY)
                && Color.red(PhotoLut.SILVER.apply(Color.RED)) == Color.blue(PhotoLut.SILVER.apply(Color.RED)),
                "built-in color volumes");
        for (String bad : new String[]{"", "LUT_3D_SIZE -5", "LUT_3D_SIZE 66", "LUT_3D_SIZE 9999999999999",
                "LUT_1D_SIZE 2\n" + SWAP, SIZE + SIZE + SWAP, SIZE + SWAP.substring(0, SWAP.length() - 6),
                SIZE + SWAP + "\n0 0 0", SIZE + "DOMAIN_MIN 1 0 0\n" + SWAP, SIZE + "DOMAIN_MAX NaN 1 1\n" + SWAP,
                SIZE + SWAP.replace("0 0 0", "Infinity 0 0"), SIZE + SWAP.replace("0 0 0", "1e99 0 0"),
                "#" + new String(new char[1024]).replace('\0', 'a') + "\n" + SIZE + SWAP, SIZE + SWAP + "\0"}) {
            try {
                cube(bad);
                throw new AssertionError("malformed LUT accepted");
            } catch (IOException expected) { /* no partial import */ }
        }

        Bitmap block = new PhotoFilters(0, 0, 0, null, 2, 0, 100)
                .render(row(Color.RED, Color.BLUE, Color.GREEN, Color.TRANSPARENT, Color.WHITE));
        check(block.getPixel(0, 0) == 0xff7f007f && block.getPixel(1, 0) == 0xff7f007f
                && block.getPixel(2, 0) == Color.GREEN && block.getPixel(3, 0) == 0
                && block.getPixel(4, 0) == Color.WHITE, "partial and transparent mosaic blocks");
        Bitmap ink = new PhotoFilters(0, 0, 0, null, 0, 100, 100)
                .render(row(Color.BLACK, Color.BLACK, Color.WHITE, Color.WHITE));
        check(ink.getPixel(2, 0) == 0xff1b182a && ink.getPixel(3, 0) == Color.WHITE, "comic edge and flat area");
        Bitmap chart = Bitmap.createBitmap(new int[]{Color.RED, Color.BLUE, Color.GREEN, Color.WHITE,
                Color.YELLOW, Color.BLACK}, 2, 3, Bitmap.Config.ARGB_8888);
        int[] corners = {0, Color.RED, Color.BLUE, Color.BLACK, Color.YELLOW, Color.RED, Color.YELLOW, Color.BLACK, Color.BLUE};
        for (int tag = 1; tag <= 8; tag++) {
            Bitmap oriented = PhotoImages.orient(chart, tag);
            check(oriented.getWidth() == (tag < 5 ? 2 : 3) && oriented.getPixel(0, 0) == corners[tag],
                    "EXIF transform " + tag);
        }
        check(PhotoImages.scale(100, 80) == 1 && PhotoImages.scale(10000, 500) == .2048
                && PhotoImages.scale(4000, 4000) < .4, "edge and area limits");
        for (int bad : new int[]{0, -1, 20000, Integer.MAX_VALUE}) {
            try {
                PhotoImages.scale(bad, bad);
                throw new AssertionError("unsafe dimensions");
            } catch (IOException expected) { /* before decode */ }
        }
        for (String bad : new String[]{"https://example.invalid/photo.png", "file:///test.png", "data:,x"}) {
            try {
                PhotoImages.read(target.getContentResolver(), Uri.parse(bad));
                throw new AssertionError("non-document URI accepted");
            } catch (IOException expected) { /* no external fetch */ }
        }
        Bitmap sample = PhotoImages.sample();
        check(!local.render(sample).sameAs(sample), "sample shows local recoloring");
    }

    private static Bitmap row(int... colors) {
        return Bitmap.createBitmap(colors, colors.length, 1, Bitmap.Config.ARGB_8888);
    }

    private static PhotoLut cube(String text) throws IOException {
        return PhotoLut.read(new ByteArrayInputStream(text.getBytes(StandardCharsets.UTF_8)));
    }

    private static void check(boolean ok, String what) {
        if (!ok) throw new AssertionError(what);
    }
}
