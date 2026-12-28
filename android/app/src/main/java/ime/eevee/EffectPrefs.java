package ime.eevee;

import android.app.WallpaperInfo;
import android.app.WallpaperManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.SharedPreferences;
import ime.eevee.TaskBook.Entry;

/** Store only visual parameters and opt-ins. Never persist touch events or script data here. */
final class EffectPrefs {
    private static final String SCENE = "scene", PLAY = "play", TAPS = "feedback";

    static SharedPreferences store(Context c) {
        return c.getSharedPreferences("display_effects", Context.MODE_PRIVATE);
    }

    static boolean installed(Context c) {
        if (EeveeWallpaper.bound()) return true;
        try {
            WallpaperInfo info = WallpaperManager.getInstance(c).getWallpaperInfo();
            return info != null && info.getComponent().equals(new ComponentName(c, EeveeWallpaper.class));
        } catch (SecurityException unavailable) {
            return false;
        }
    }

    static boolean taps(Context c) { return store(c).getBoolean(TAPS, false); }
    static void taps(Context c, boolean enabled) { store(c).edit().putBoolean(TAPS, enabled).apply(); }
    static boolean playing(Context c) { return store(c).getBoolean(PLAY, true); }
    static void play(Context c, boolean value) { store(c).edit().putBoolean(PLAY, value).apply(); }

    static Entry selected(Context c) {
        Entry item = Entry.decode(store(c).getString(SCENE, ""));
        return item != null && item.visual() ? item : TaskBook.sample(0);
    }

    static void select(Context c, Entry item, boolean play) {
        if (item == null || !item.visual()) return;
        Entry scene = TaskBook.sample(item.sample).tune(item.speed, item.intensity, item.wind);
        store(c).edit().putString(SCENE, scene.encode()).putBoolean(PLAY, play).apply();
    }
}
