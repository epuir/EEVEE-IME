package ime.eevee;

import android.graphics.Bitmap;
import android.os.Handler;
import android.os.SystemClock;

import java.util.List;
import java.util.function.BooleanSupplier;

/** A short-lived, in-memory result waiting for the original editor. All callbacks run on the IME thread. */
final class EditorReturn {
    static final int LIFETIME = 30000;
    final List<Bitmap> images;
    private final Handler timer;
    private final BooleanSupplier ready;
    private final Runnable deliver;
    private final long started = SystemClock.elapsedRealtime();
    private final Runnable check = this::tryDeliver;

    EditorReturn(List<Bitmap> images, Handler timer, BooleanSupplier ready, Runnable show, Runnable deliver, Runnable reminder) {
        this.images = images;
        this.timer = timer;
        this.ready = ready;
        this.deliver = deliver;
        // A picker can finish before the original app regains focus. Bound attempts to reopen the
        // keyboard. After that, wait passively for a tap instead of fighting the user's hide gesture.
        for (int delay : new int[]{220, 620, 1350}) {
            timer.postDelayed(() -> {
                if (expired()) return;
                if (!ready.getAsBoolean()) show.run();
                editorChanged();
            }, delay);
        }
        timer.postDelayed(() -> {
            if (expired()) return;
            if (ready.getAsBoolean()) editorChanged();
            else reminder.run();
        }, 2100);
    }

    void editorChanged() {
        // Coalesce the rapid hide / restart / show sequence produced by some system pickers.
        timer.removeCallbacks(check);
        timer.postDelayed(check, 140);
    }

    private void tryDeliver() {
        if (!expired() && ready.getAsBoolean()) deliver.run();
    }

    private boolean expired() {
        return SystemClock.elapsedRealtime() - started >= LIFETIME;
    }
}
