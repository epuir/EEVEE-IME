package ime.eevee;

import android.content.Context;
import android.os.Handler;
import android.os.Looper;
import android.view.View;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.util.concurrent.FutureTask;
import java.util.concurrent.TimeUnit;

import ime.eevee.KeyGestures.Stroke;
import ime.eevee.KeyGestures.Stroke.Mode;

/** Exercises hit testing and gesture decisions without editing an app, recording or changing settings. */
final class KeyGestureChecks {
    static void run(Context context) throws Exception {
        for (char letter = 'a'; letter <= 'z'; letter++) {
            String key = String.valueOf(letter);
            String hint = KeyGestures.hint(key, false);
            if (hint.length() != 1 || !hint.equals(KeyGestures.hint(String.valueOf(Character.toUpperCase(letter)), false))
                    || KeyGestures.hint(key, true).length() != 1 || !new KeyGestures.Key(key, false, false).symbol.isEmpty()) {
                throw new AssertionError("Shift or gesture preference changed the wrong key: " + key);
            }
        }
        if (!"1".equals(KeyGestures.hint("q", false)) || !"0".equals(KeyGestures.hint("P", true))
                || !"？".equals(KeyGestures.hint("x", true)) || !"?".equals(KeyGestures.hint("X", false))
                || !KeyGestures.hint("ABC", false).isEmpty() || !KeyGestures.hint("⌫", true).isEmpty()) {
            throw new AssertionError("Incorrect secondary key");
        }
        for (float density : new float[]{1, 2, 2.75f, 3.5f}) {
            for (int height : new int[]{34, 46}) gestures(density, height * density);
        }
        if (Looper.myLooper() == Looper.getMainLooper()) checkTargets(context);
        else {
            FutureTask<Void> test = new FutureTask<>(() -> { checkTargets(context); return null; });
            new Handler(Looper.getMainLooper()).post(test);
            test.get(5, TimeUnit.SECONDS);
        }
    }

    private static void gestures(float d, float height) {
        Stroke tap = new Stroke(d, 8 * d, height, true, false);
        if (tap.move(4 * d, -6 * d) != 0 || tap.mode != Mode.TAP) throw new AssertionError("Jitter stole tap");
        tap.move(2 * d, -32 * d);
        tap.move(1, 0);
        if (tap.mode != Mode.SYMBOL || tap.hold()) throw new AssertionError("Up gesture also tapped or held");
        Stroke disabled = new Stroke(d, 8 * d, height, false, false);
        disabled.move(0, -40 * d);
        if (disabled.mode != Mode.CANCEL) throw new AssertionError("Disabled swipe typed a key");
        Stroke space = new Stroke(d, 8 * d, height, false, true);
        if (space.move(4 * d, 0) != 0 || space.mode != Mode.TAP || space.move(38 * d, 0) != 3
                || space.move(39 * d, 0) != 0 || space.move(61 * d, 0) != 2 || space.move(-1 * d, 0) != -5
                || space.mode != Mode.CURSOR || space.hold()) throw new AssertionError("Cursor motion or reversal");
        if (space.move(-2 * d, 55 * d) != 0 || space.mode != Mode.CANCEL || space.move(80 * d, 0) != 0) {
            throw new AssertionError("Dragging outside the cursor area continued editing");
        }
        Stroke left = new Stroke(d, 8 * d, height, false, true);
        if (left.move(-26 * d, 1) != -2 || left.move(-4000 * d, 0) != -24) throw new AssertionError("Unbounded slide");
        Stroke voice = new Stroke(d, 8 * d, height, false, true);
        if (!voice.hold() || voice.hold() || voice.move(20 * d, 1) != 0 || voice.mode != Mode.HOLD) {
            throw new AssertionError("Voice hold also moved cursor");
        }
        Stroke drift = new Stroke(d, 8 * d, height, false, true);
        drift.move(10 * d, 0);
        drift.move(0, 0);
        if (drift.hold()) throw new AssertionError("Movement rearmed voice");
    }

    private static void checkTargets(Context context) {
        LinearLayout grid = new LinearLayout(context);
        grid.setOrientation(LinearLayout.VERTICAL);
        grid.setLayoutDirection(View.LAYOUT_DIRECTION_LTR);
        LinearLayout row = new LinearLayout(context);
        grid.addView(row, 100, 40);
        row.addView(new View(context), 10, 1);
        TextView a = new TextView(context), b = new TextView(context);
        for (TextView cell : new TextView[]{a, b}) {
            LinearLayout.LayoutParams box = new LinearLayout.LayoutParams(36, 34);
            box.setMargins(2, 3, 2, 3);
            row.addView(cell, box);
        }
        grid.measure(View.MeasureSpec.makeMeasureSpec(100, View.MeasureSpec.EXACTLY),
                View.MeasureSpec.makeMeasureSpec(40, View.MeasureSpec.EXACTLY));
        grid.layout(0, 0, 100, 40);
        if (KeyGestures.hit(grid, -3, 1, 4) != a || KeyGestures.hit(grid, 49, 38, 4) != a
                || KeyGestures.hit(grid, 51, 1, 4) != b || KeyGestures.hit(grid, 103, 43, 4) != b
                || KeyGestures.hit(grid, 1, -1, 4) != null || KeyGestures.hit(grid, -5, 3, 4) != null
                || KeyGestures.hit(grid, 45, 44, 4) != null) throw new AssertionError("Key edges, row gaps or toolbar");
        if (KeyGestures.relative(-3, 36) != 0 || KeyGestures.relative(40, 36) != 1
                || KeyGestures.relative(18, 36) != .5f || KeyGestures.relative(20, 0) != .5f) {
            throw new AssertionError("Incorrect normalized touch sample");
        }
        grid.setVisibility(View.GONE);
        if (KeyGestures.hit(grid, 20, 20, 4) != null) throw new AssertionError("Hidden key grid intercepted input");
    }
}
