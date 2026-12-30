package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import android.text.InputType;
import android.view.inputmethod.EditorInfo;

/** Shared by the keyboard and the local typing preferences page. */
final class TypingPrefs {
    private static TypingPrefs instance;
    private final SharedPreferences prefs;
    private Runnable keyboard;

    static synchronized TypingPrefs get(Context context) {
        if (instance == null) instance = new TypingPrefs(
                context.getApplicationContext().getSharedPreferences("typing_preferences", Context.MODE_PRIVATE));
        return instance;
    }

    TypingPrefs(SharedPreferences prefs) { this.prefs = prefs; }

    boolean bubbles() { return prefs.getBoolean("bubbles", true); }
    boolean gestures() { return prefs.getBoolean("gestures", true); }
    boolean correction() { return prefs.getBoolean("correction", true); }
    boolean prediction() { return prefs.getBoolean("prediction", true); }
    int haptics() { return prefs.getInt("haptics", 1); }
    int sound() { return prefs.getInt("sound", 0); }
    int holdMillis() { return prefs.getInt("hold", 420); }
    int repeatMillis() { return prefs.getInt("repeat", 65); }
    // The settings page has a live trial field. Rerank its visible candidates immediately.
    void watch(Runnable listener) { keyboard = listener; }
    void unwatch(Runnable listener) { if (keyboard == listener) keyboard = null; }
    void refresh() { if (keyboard != null) keyboard.run(); }
    void set(String key, boolean value) {
        prefs.edit().putBoolean(key, value).apply();
        refresh();
    }
    void set(String key, int value) { prefs.edit().putInt(key, value).apply(); }

    static boolean allowsTypingHistory(EditorInfo info) {
        if (info == null || (info.inputType & InputType.TYPE_MASK_CLASS) != InputType.TYPE_CLASS_TEXT
                || (info.inputType & InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS) != 0
                || (info.imeOptions & (EditorInfo.IME_FLAG_FORCE_ASCII | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING)) != 0)
            return false;
        switch (info.inputType & InputType.TYPE_MASK_VARIATION) {
            case InputType.TYPE_TEXT_VARIATION_NORMAL:
            case InputType.TYPE_TEXT_VARIATION_SHORT_MESSAGE:
            case InputType.TYPE_TEXT_VARIATION_LONG_MESSAGE:
            case InputType.TYPE_TEXT_VARIATION_WEB_EDIT_TEXT:
                return true;
            default: return false;
        }
    }
}
