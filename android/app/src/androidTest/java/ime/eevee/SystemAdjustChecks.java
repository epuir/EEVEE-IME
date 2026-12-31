package ime.eevee;

import android.app.AutomaticZenRule;
import android.app.NotificationManager;
import android.content.ComponentName;
import android.content.Context;
import android.media.AudioManager;
import android.net.Uri;
import android.os.Looper;
import android.os.SystemClock;
import android.provider.Settings;
import android.service.notification.Condition;

import org.json.JSONObject;

/** run() is read-only. device() is only for an explicitly selected, disposable emulator. */
final class SystemAdjustChecks {
    private static void require(boolean ok, String reason) {
        if (!ok) throw new AssertionError(reason);
    }

    private static JSONObject set(int percent) throws Exception {
        return new JSONObject().put("action", "set").put("percent", percent);
    }

    private static JSONObject restore() throws Exception {
        return new JSONObject().put("action", "restore");
    }

    private static void reject(String op, JSONObject args) throws Exception {
        try {
            SystemAdjust.apply(null, op, args); // Invalid input must fail before accessing any system service.
            throw new AssertionError("accepted " + op + " " + args);
        } catch (IllegalArgumentException expected) { }
    }

    private static void invalidInputs() throws Exception {
        reject("brightness", set(0));
        reject("brightness", set(101));
        reject("volume", set(-1));
        reject("volume", set(101));
        reject("volume", set(1).put("percent", 1.5));
        reject("volume", set(1).put("percent", "10"));
        reject("volume", set(1).put("stream", "voice"));
        reject("volume", restore().put("stream", JSONObject.NULL));
        reject("dnd", set(1).put("enabled", "true"));
        reject("dnd", new JSONObject().put("action", "clear"));
        reject("unknown", restore());
    }

    private static void levels() {
        var b = new SystemAdjust.Level(101, 1, 255, false, "", -1);
        require(b.target(1) == 3 && b.target(100) == 255 && b.percent() == 40, "backlight range");
        require(b.matches(124, b.stamp()) && !b.matches(101, b.stamp()), "exact backlight restore");
        require(!new SystemAdjust.Level(101, 1, 255, true, "", -1).matches(124, b.stamp()), "automatic mode");
        var v = new SystemAdjust.Level(5, 0, 15, false, "speaker", -1);
        require(v.target(0) == 0 && v.target(1) == 1 && v.target(50) == 8 && v.target(100) == 15, "stream range");
        require(!v.matches(16, v.stamp()) && !v.matches(4, null), "invalid undo");
        require(!new SystemAdjust.Level(6, 0, 15, false, "speaker", -1).matches(4, v.stamp()), "later edit");
        require(!new SystemAdjust.Level(5, 0, 15, false, "headphones", -1).matches(4, v.stamp()), "route");
        require(!new SystemAdjust.Level(5, 0, 7, false, "speaker", -1).matches(4, v.stamp()), "scale");
        require(!new SystemAdjust.Level(5, 0, 15, false, "speaker", 1).matches(4, v.stamp()), "ringer");
    }

    @SuppressWarnings("deprecation")
    static void run(Context c) throws Exception {
        invalidInputs();
        levels();
        ComponentName owner = new ComponentName(c, SystemAdjustDnd.class);
        Uri uri = Condition.newId(c).appendPath("work").build();
        int filter = NotificationManager.INTERRUPTION_FILTER_PRIORITY;
        require(SystemAdjustDnd.matches(c, new AutomaticZenRule("sample", owner, uri, filter, true)), "own rule");
        require(!SystemAdjustDnd.matches(c, new AutomaticZenRule("sample", owner,
                Uri.withAppendedPath(uri, "other"), filter, true)), "other condition");
        require(!SystemAdjustDnd.matches(c, new AutomaticZenRule("sample",
                new ComponentName("other", "other.Service"), uri, filter, true)), "other owner");

        for (String op : new String[]{"brightness", "volume", "dnd"}) {
            JSONObject state = SystemAdjust.status(c, op);
            for (String key : new String[]{"supported", "granted", "canRestore"}) state.getBoolean(key);
            if ("volume".equals(op) && state.getBoolean("supported")) {
                for (String key : new String[]{"music", "ring", "alarm"}) {
                    state.getJSONObject("streams").getJSONObject(key).getBoolean("canRestore");
                }
            }
            if ("dnd".equals(op)) require(state.has("enabled") && state.has("ruleEnabled")
                    && state.has("active") && state.has("owned"), "rule and device state must be distinct");
        }
    }

    private static void waitForDnd(Context c, boolean enabled) throws Exception {
        long deadline = SystemClock.elapsedRealtime() + 4000;
        do {
            JSONObject state = SystemAdjust.status(c, "dnd");
            if (state.getBoolean("enabled") == enabled && state.getBoolean("owned") == enabled
                    && (state.isNull("active") || state.getBoolean("active") == enabled)) return;
            SystemClock.sleep(60);
        } while (SystemClock.elapsedRealtime() < deadline);
        throw new AssertionError("unexpected DND state " + SystemAdjust.status(c, "dnd"));
    }

    static void device(Context c) throws Exception {
        require(Looper.myLooper() != Looper.getMainLooper(), "run on instrumentation thread");
        JSONObject b = SystemAdjust.status(c, "brightness");
        JSONObject d = SystemAdjust.status(c, "dnd");
        require(!SystemAdjust.hasChanges(c) && b.getBoolean("granted") && !b.getBoolean("automatic")
                && d.getBoolean("granted") && !d.getBoolean("enabled"), "need clean emulator, manual brightness and grants");
        int initial = Settings.System.getInt(c.getContentResolver(), Settings.System.SCREEN_BRIGHTNESS);
        AudioManager audio = c.getSystemService(AudioManager.class);
        int level = audio.getStreamVolume(AudioManager.STREAM_MUSIC);
        try {
            int target = b.getInt("percent") > 50 ? 40 : 60;
            require(SystemAdjust.apply(c, "brightness", set(target)).getBoolean("canRestore"), "brightness write");
            SystemAdjust.apply(c, "brightness", set(target + 5));
            require(SystemAdjust.apply(c, "brightness", restore()).getBoolean("changed")
                    && Settings.System.getInt(c.getContentResolver(), Settings.System.SCREEN_BRIGHTNESS) == initial,
                    "restore the first raw value");
            SystemAdjust.apply(c, "brightness", set(target));
            // Simulate a later edit and ensure restore does not replace it.
            Settings.System.putInt(c.getContentResolver(), Settings.System.SCREEN_BRIGHTNESS, initial);
            require(!SystemAdjust.apply(c, "brightness", restore()).getBoolean("changed")
                    && !SystemAdjust.hasChanges(c), "leave later edits intact");
            int music = level > audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC) / 2 ? 35 : 65;
            require(SystemAdjust.apply(c, "volume", set(music)).getBoolean("canRestore"), "music write");
            require(SystemAdjust.apply(c, "dnd", set(1).put("enabled", true)).getBoolean("ruleEnabled"), "DND rule");
            waitForDnd(c, true);
            require(!SystemAdjust.apply(c, "dnd", set(1).put("enabled", true)).getBoolean("changed"), "one rule");
        } finally {
            SystemAdjust.restoreAll(c);
        }
        waitForDnd(c, false);
        require(!SystemAdjust.hasChanges(c) && level == audio.getStreamVolume(AudioManager.STREAM_MUSIC)
                && initial == Settings.System.getInt(c.getContentResolver(), Settings.System.SCREEN_BRIGHTNESS),
                "restore all");
    }
}
