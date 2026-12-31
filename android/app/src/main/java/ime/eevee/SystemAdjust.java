package ime.eevee;

import android.Manifest;
import android.app.NotificationManager;
import android.content.Context;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.media.AudioAttributes;
import android.media.AudioDeviceInfo;
import android.media.AudioManager;
import android.os.Build;
import android.os.Vibrator;
import android.provider.Settings;

import org.json.JSONObject;

import java.io.IOException;
import java.util.Arrays;
import java.util.List;
import java.util.TreeSet;

/** Called serially by the foreground runtime and its native restore button. */
final class SystemAdjust {
    private static final String BRIGHTNESS = "brightness";
    private static final String[] STREAMS = {"music", "ring", "alarm"};

    // Independent of DisplayControls' manual adjustments. Each keeps its own undo history.
    private static SharedPreferences history(Context c) {
        return c.getSharedPreferences("work_adjustments", Context.MODE_PRIVATE);
    }

    private static int stream(String name) {
        return switch (name) {
            case "music" -> AudioManager.STREAM_MUSIC;
            case "ring" -> AudioManager.STREAM_RING;
            case "alarm" -> AudioManager.STREAM_ALARM;
            default -> throw new IllegalArgumentException("音量仅支持 music、ring 或 alarm");
        };
    }

    private static int percent(JSONObject args, int min) {
        Object value = args.opt("percent");
        if (!(value instanceof Number n) || n.doubleValue() != n.intValue()
                || n.intValue() < min || n.intValue() > 100) {
            throw new IllegalArgumentException("百分比应为 " + min + " 到 100 的整数");
        }
        return n.intValue();
    }

    record Level(int value, int min, int max, boolean automatic, String route, int ringer) {
        boolean valid() { return min >= 0 && min < max && value >= min && value <= max; }
        int percent() { return Math.max(min > 0 ? 1 : 0, Math.round(value * 100f / max)); }
        int target(int percent) {
            // A small, positive percentage should never mute a stream by rounding down.
            return Math.max(min, percent == 0 ? 0 : Math.max(1, Math.round(percent * max / 100f)));
        }

        String stamp() { return value + "/" + min + "/" + max + "/" + ringer + "/" + route; }

        boolean matches(int original, String written) {
            return valid() && !automatic && original >= min && original <= max
                    && original != value && stamp().equals(written);
        }

        boolean owns(SharedPreferences prefs, String key) {
            return matches(prefs.getInt(key, -1), prefs.getString(key + ".written", null));
        }
    }

    private static Level brightness(Context c) {
        int mode = Settings.System.getInt(c.getContentResolver(), Settings.System.SCREEN_BRIGHTNESS_MODE, -1);
        boolean auto = mode == Settings.System.SCREEN_BRIGHTNESS_MODE_AUTOMATIC;
        int value = auto || mode == Settings.System.SCREEN_BRIGHTNESS_MODE_MANUAL
                ? Settings.System.getInt(c.getContentResolver(), Settings.System.SCREEN_BRIGHTNESS, -1) : -1;
        return new Level(value, 1, 255, auto, "", -1);
    }

    private static boolean audioGranted(Context c) {
        return c.checkSelfPermission(Manifest.permission.MODIFY_AUDIO_SETTINGS) == PackageManager.PERMISSION_GRANTED;
    }

    // The same music index may belong to a different output after headphones are connected.
    // Only store local port numbers and types. Never expose them to works.
    private static String route(AudioManager audio, int type) {
        List<AudioDeviceInfo> devices = Build.VERSION.SDK_INT >= 33 ? audio.getAudioDevicesForAttributes(
                new AudioAttributes.Builder().setLegacyStreamType(type).build()) : null;
        if (devices == null || devices.isEmpty()) {
            devices = Arrays.asList(audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS));
        }
        TreeSet<String> ports = new TreeSet<>();
        for (AudioDeviceInfo device : devices) ports.add(device.getType() + "." + device.getId());
        return ports.toString();
    }

    private static Level volume(AudioManager audio, int type) {
        int min = Build.VERSION.SDK_INT >= 28 ? audio.getStreamMinVolume(type) : 0;
        return new Level(audio.getStreamVolume(type), min, audio.getStreamMaxVolume(type), false,
                route(audio, type), type == AudioManager.STREAM_RING ? audio.getRingerMode() : -1);
    }

    // Android may temporarily report zero for a stream suppressed by DND. Don't replace
    // a saved level with that zero, or try to unmute the user's mode.
    private static boolean suppressed(Context c, AudioManager audio, int type, Level current) {
        if (type != AudioManager.STREAM_RING && (current.value != 0 || !audio.isStreamMute(type))) return false;
        NotificationManager nm = c.getSystemService(NotificationManager.class);
        return nm == null || nm.getCurrentInterruptionFilter() != NotificationManager.INTERRUPTION_FILTER_ALL;
    }

    static JSONObject status(Context c, String op) throws Exception {
        if ("dnd".equals(op)) return SystemAdjustDnd.status(c);
        SharedPreferences prefs = history(c);
        if (BRIGHTNESS.equals(op)) {
            Level b = brightness(c);
            boolean granted = DisplayControls.canWrite(c);
            return new JSONObject().put("supported", b.valid()).put("granted", granted)
                    .put("automatic", b.automatic).put("percent", b.valid() ? b.percent() : JSONObject.NULL)
                    .put("canRestore", granted && b.owns(prefs, BRIGHTNESS));
        }
        if (!"volume".equals(op)) throw new IllegalArgumentException("未知的系统调节项");
        AudioManager audio = c.getSystemService(AudioManager.class);
        boolean granted = audioGranted(c);
        boolean fixed = audio == null || audio.isVolumeFixed();
        boolean any = false;
        JSONObject streams = new JSONObject();
        if (audio != null) {
            for (String key : STREAMS) {
                int type = stream(key);
                Level v = volume(audio, type);
                boolean restore = granted && !fixed && v.owns(prefs, key) && !suppressed(c, audio, type, v);
                any |= restore;
                streams.put(key, new JSONObject().put("level", v.value).put("min", v.min).put("max", v.max)
                        .put("percent", v.valid() ? v.percent() : JSONObject.NULL).put("canRestore", restore));
            }
        }
        return new JSONObject().put("supported", !fixed).put("granted", granted)
                .put("streams", streams).put("canRestore", any);
    }

    static JSONObject apply(Context c, String op, JSONObject args) throws Exception {
        boolean restore = "restore".equals(args.opt("action"));
        if (!restore && !"set".equals(args.opt("action"))) throw new IllegalArgumentException("未知的系统调节操作");
        boolean changed;
        switch (op) {
            case "dnd" -> {
                if (!restore && !(args.opt("enabled") instanceof Boolean)) {
                    throw new IllegalArgumentException("勿扰开关需要布尔值");
                }
                changed = SystemAdjustDnd.set(c, !restore && args.getBoolean("enabled"));
            }
            case "volume" -> {
                String key = args.has("stream") ? args.optString("stream") : "music";
                stream(key);
                changed = adjust(c, key, restore ? -1 : percent(args, 0));
            }
            case BRIGHTNESS -> changed = adjust(c, BRIGHTNESS, restore ? -1 : percent(args, 1));
            default -> throw new IllegalArgumentException("未知的系统调节项");
        }
        return status(c, op).put("changed", changed);
    }

    @SuppressWarnings("deprecation")
    private static void checkRing(Context c, Level current, int target, boolean owns) throws IOException {
        // STREAM_RING can also switch the device between normal, vibrate and Do Not Disturb.
        if (current.ringer != AudioManager.RINGER_MODE_NORMAL
                && !(owns && current.value == 0 && current.ringer == AudioManager.RINGER_MODE_VIBRATE)) {
            throw new IOException("保留当前静音或振动模式，请先在系统中切换为响铃");
        }
        Vibrator motor = c.getSystemService(Vibrator.class);
        if (target == 0 && (motor == null || !motor.hasVibrator())) {
            throw new IOException("铃声归零可能开启系统勿扰，请在系统中调整");
        }
    }

    private static void save(SharedPreferences.Editor editor) throws IOException {
        if (!editor.commit()) throw new IOException("未能保存调节记录，请检查系统设置");
    }

    private static boolean adjust(Context c, String key, int percent) throws IOException {
        SharedPreferences prefs = history(c);
        boolean restore = percent < 0;
        String written = key + ".written";
        if (restore && !prefs.contains(written)) return false;
        boolean display = BRIGHTNESS.equals(key);
        int type = display ? -1 : stream(key);
        AudioManager audio = display ? null : c.getSystemService(AudioManager.class);
        if (display) {
            if (!DisplayControls.canWrite(c)) throw new IOException("请先允许伊布修改系统设置");
        } else if (audio == null || audio.isVolumeFixed() || !audioGranted(c)) {
            throw new IOException("本机不允许调整音量");
        }
        Level current = display ? brightness(c) : volume(audio, type);
        if (!display && suppressed(c, audio, type, current)) {
            throw new IOException("勿扰模式正在影响该音量，请在勿扰结束后再试");
        }
        if (!current.valid()) throw new IOException("系统未提供可还原的读数");
        boolean owns = current.owns(prefs, key);
        if (!owns && prefs.contains(written)) save(prefs.edit().remove(key).remove(written));
        if (restore && !owns) return false;
        if (current.automatic) throw new IOException("当前为自动亮度，请先在显示设置中切换为手动");
        int original = owns ? prefs.getInt(key, -1) : current.value;
        int target = restore ? original : current.target(percent);
        if (target == current.value) return false;
        if (type == AudioManager.STREAM_RING) checkRing(c, current, target, owns);

        // Save the exact original before writing. Only a verified write creates an undo token.
        if (!owns) save(prefs.edit().putInt(key, original));
        if (!current.equals(display ? brightness(c) : volume(audio, type))
                || (!display && suppressed(c, audio, type, current))) {
            throw new IOException("系统设置已变化，请重新确认");
        }
        if (display) {
            if (!Settings.System.putInt(c.getContentResolver(), Settings.System.SCREEN_BRIGHTNESS, target)) {
                throw new IOException("未能写入系统亮度");
            }
        } else {
            try { audio.setStreamVolume(type, target, 0); }
            catch (SecurityException denied) { throw new IOException("当前系统模式不允许调节该音量", denied); }
        }
        Level actual = display ? brightness(c) : volume(audio, type);
        if (actual.value != target || actual.automatic || !actual.route.equals(current.route)
                || actual.min != current.min || actual.max != current.max) {
            throw new IOException("未能核实调节结果，请在系统设置中查看");
        }
        if (target == original) save(prefs.edit().remove(key).remove(written));
        else save(prefs.edit().putString(written, actual.stamp()));
        return true;
    }

    static boolean hasChanges(Context c) {
        SharedPreferences prefs = history(c);
        if (prefs.contains(BRIGHTNESS + ".written")) return true;
        for (String key : STREAMS) if (prefs.contains(key + ".written")) return true;
        try { return SystemAdjustDnd.hasRule(c); }
        catch (RuntimeException unavailable) { return false; }
    }

    static String restoreAll(Context c) {
        int restored = 0, skipped = 0, failed = 0;
        try {
            if (SystemAdjustDnd.hasRule(c) && SystemAdjustDnd.set(c, false)) restored++;
        } catch (Exception unavailable) { failed++; }
        for (String key : new String[]{BRIGHTNESS, "music", "ring", "alarm"}) {
            if (!history(c).contains(key + ".written")) continue;
            try {
                if (adjust(c, key, -1)) restored++;
                else skipped++;
            } catch (Exception unavailable) { failed++; }
        }
        if (restored + skipped + failed == 0) return "没有可恢复的系统调节";
        return "已恢复 " + restored + " 项" + (skipped == 0 ? "" : "，保留后续修改 " + skipped + " 项")
                + (failed == 0 ? "" : "，" + failed + " 项未恢复，请检查系统设置");
    }
}
