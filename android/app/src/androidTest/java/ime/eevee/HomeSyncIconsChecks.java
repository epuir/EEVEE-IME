package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.graphics.Bitmap;

import org.json.JSONObject;

import java.util.Arrays;
import java.util.Collections;
import java.util.HashSet;
import java.util.Set;

/** Exercise the actual launcher resolver and the immutable theme store using synthetic crops. */
final class HomeSyncIconsChecks {
    private static final String SECOND = "ime.test/ime.test.Second", THIRD = "ime.test/ime.test.Third";
    private static final int RED = 0xffdd2211, GREEN = 0xff33aa22, BLUE = 0xff1133cc;

    static void run(Context app) throws Exception {
        LocalOpen.App entry = new LocalOpen.App("伊布", new ComponentName(app, MainActivity.class));
        String first = entry.component.flattenToString();
        HomeLayout out = HomeLayout.create(HomeStyle.XIAOMI);
        out.dock[0] = new HomeLayout.Cell(SECOND);
        out.pages.get(0)[2] = new HomeLayout.Cell("文件夹", Arrays.asList(first, THIRD));
        String sample = HomeSyncIcons.fingerprints(app, out, Collections.singletonList(entry), "");
        if (new JSONObject(sample).getString(first).isEmpty() ||
                !sample.equals(HomeSyncIcons.fingerprints(app, out, Collections.emptyList(), sample)))
            throw new AssertionError("missing or transient icon lookup");

        Bitmap image = Bitmap.createBitmap(48, 48, Bitmap.Config.ARGB_8888);
        Set<String> ids = new HashSet<>();
        try {
            theme(app, out, image, RED, first, SECOND, THIRD);
            ids.add(out.themeId);
            image.eraseColor(BLUE);
            String original = HomeIconTheme.override(app, out.themeId, entry, image);
            out.themeId = original;
            ids.add(original);
            HomeLayout scan = out.blank(1);
            theme(app, scan, image, GREEN, first, SECOND);
            ids.add(scan.themeId);
            if (HomeSyncIcons.update(app, out, scan, "", sample) != 1) throw new AssertionError("scan changes");
            ids.add(out.themeId);
            expect(app, original, SECOND, RED);
            expect(app, out.themeId, first, BLUE);
            expect(app, out.themeId, SECOND, GREEN);
            expect(app, out.themeId, THIRD, RED);
            String merged = out.themeId;
            if (HomeSyncIcons.update(app, out, scan, sample, sample) != 0 || !merged.equals(out.themeId))
                throw new AssertionError("unchanged theme rewritten");
            String old = new JSONObject().put(SECOND, "a").put(first, "b").put(THIRD, "c").toString();
            String now = new JSONObject().put(SECOND, "d").put(first, "e").toString();
            if (HomeSyncIcons.update(app, out, null, old, now) != 2) throw new AssertionError("public changes");
            ids.add(out.themeId);
            if (HomeIconTheme.read(app, out.themeId, SECOND) != null) throw new AssertionError("stale scan");
            expect(app, out.themeId, first, BLUE);
            expect(app, out.themeId, THIRD, RED);
            expect(app, merged, SECOND, GREEN);
            out.themed = false;
            HomeSyncIcons.update(app, out, scan, old, now);
            ids.add(out.themeId);
            if (out.themed) throw new AssertionError("explicit system theme lost");
            expect(app, out.themeId, first, BLUE);
            expect(app, out.themeId, SECOND, GREEN);
        } finally {
            image.recycle();
            for (String id : ids) HomeIconTheme.prune(app, id);
        }
    }

    private static void theme(Context app, HomeLayout layout, Bitmap image, int color, String... keys) throws Exception {
        HomeIconTheme.Builder theme = new HomeIconTheme.Builder();
        image.eraseColor(color);
        for (String key : keys) theme.capture(key, 0, image, 24, 24, 48, .28f);
        theme.save(app, layout, new HashSet<>(Arrays.asList(keys)));
        if (!layout.themed) throw new AssertionError("save scan");
    }

    private static void expect(Context app, String id, String key, int color) {
        Bitmap tile = HomeIconTheme.read(app, id, key);
        if (tile == null) throw new AssertionError("missing tile");
        try {
            if (tile.getPixel(24, 24) != color) throw new AssertionError("replaced the wrong tile");
        } finally { tile.recycle(); }
    }
}
