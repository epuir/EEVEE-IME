package ime.eevee;

import android.os.SystemClock;

/** One native gain-limited, revocable channel in the shared SynthOutput mixer. */
public final class SynthBus {
    private final long[] history = new long[60];
    private int position;
    private volatile int generation = 1;
    private boolean enabled;

    public boolean enabled() { return enabled; }
    public int generation() { return generation; }

    public void enable(boolean on) {
        if (enabled == on) return;
        enabled = on;
        generation++;
        if (on) SynthOutput.level(35);
        else SynthOutput.cancel(this);
    }

    public void send(String text) {
        if (!enabled || text == null || text.length() > 4096 || !flat(text)) return;
        long now = SystemClock.elapsedRealtime();
        if (history[position] != 0 && now - history[position] < 1000) return;
        history[position] = now;
        position = (position + 1) % history.length;
        SynthOutput.offer(this, text, now);
    }

    // Only flat JSON commands and one-dimensional numeric wavetables are supported.
    private static boolean flat(String text) {
        if (!text.startsWith("{") || !text.endsWith("}")) return false;
        boolean string = false, array = false;
        for (int i = 1; i < text.length() - 1; i++) {
            char ch = text.charAt(i);
            if (ch == '"') string = !string;
            else if (string) {
                if (ch == '\\') i++;
            } else if (ch == '[' && !array) array = true;
            else if (ch == ']' && array) array = false;
            else if ("{}[]'/#".indexOf(ch) >= 0) return false;
        }
        return !string && !array;
    }

    static void reportFailure() {
        android.util.Log.w("Player", "Audio output unavailable, will retry after cooldown");
    }
}
