package ime.eevee;

import android.app.WallpaperInfo;
import android.app.WallpaperManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.SharedPreferences;
import ime.eevee.TaskBook.Entry;

/** Store only the selected visual design and opt-ins. Never persist touch events or shell tasks. */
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
    static boolean enhanced(Context c) {
        return android.os.Build.VERSION.SDK_INT >= 30 && store(c).getBoolean("enhanced_filters", false);
    }
    static void enhanced(Context c, boolean enabled) {
        store(c).edit().putBoolean("enhanced_filters", enabled).apply();
    }
    static void taps(Context c, boolean enabled) { store(c).edit().putBoolean(TAPS, enabled).apply(); }
    static boolean playing(Context c) { return store(c).getBoolean(PLAY, true); }
    static void play(Context c, boolean value) { store(c).edit().putBoolean(PLAY, value).apply(); }

    static Entry selected(Context c) {
        Entry item = Entry.decode(store(c).getString(SCENE, ""));
        return item != null && item.visual() ? item : TaskBook.sample(0);
    }

    static Entry wallpaperScene(Entry item) {
        if (!item.visual()) throw new IllegalArgumentException("Wallpaper requires a visual effect");
        Entry visual = item.creative != null ? TaskBook.creative(item.creative)
                : item.program != null ? TaskBook.design(item.program) : TaskBook.sample(item.sample);
        return visual.tune(item.speed, item.intensity, item.wind);
    }

    static void select(Context c, Entry item, boolean play) {
        if (item == null || !item.visual()) return;
        Entry scene = wallpaperScene(item);
        store(c).edit().putString(SCENE, scene.encode()).putBoolean(PLAY, play).apply();
    }
}
