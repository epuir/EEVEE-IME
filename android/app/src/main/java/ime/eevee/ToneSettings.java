package ime.eevee;

import android.content.Context;
import android.os.Build;
import android.os.Process;
import android.util.AtomicFile;

import java.io.ByteArrayOutputStream;
import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.EnumMap;
import java.util.EnumSet;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Serialized on the local bridge worker. No recipe strings or shell output become commands. */
final class ToneSettings {
    static final int COLOR = 1, HEAT = 2, GRAY_SWITCH = 4, PAPER_SWITCH = 8;
    private int channels;

    int channels() { return channels; }

    // Do not wake the wireless bridge for jitter or for unsupported adjustments.
    static boolean needsUpdate(int supported, SystemTone previous, SystemTone current) {
        if (previous == null) return true;
        if ((supported & COLOR) != 0 && previous.saturation != current.saturation) return true;
        if ((supported & HEAT) != 0 && previous.warmth != current.warmth) return true;
        if ((supported & GRAY_SWITCH) != 0 && crossed(previous.saturation, current.saturation)) return true;
        return (supported & PAPER_SWITCH) != 0 && crossed(previous.warmth, current.warmth);
    }

    private static boolean crossed(int previous, int current) {
        return (current <= 40 && previous > 40) || (current >= 60 && previous < 60);
    }
    // Values precede switches so that activation happens last and restoration runs in reverse.
    private enum Key {
        GRAY("secure accessibility_display_daltonizer"),
        CORRECTION("secure accessibility_display_daltonizer_enabled"),
        TEMP("secure night_display_color_temperature"),
        NIGHT("secure night_display_activated"),
        PAPER("system screen_paper_mode_enabled"),
        SATURATION(null);

        final String setting;
        Key(String setting) { this.setting = setting; }

        boolean accepts(int value) {
            if (value == ABSENT) return this != PAPER && this != SATURATION;
            return switch (this) {
                case GRAY -> value >= -1 && value <= 3 || value >= 11 && value <= 13;
                case TEMP -> value >= 1000 && value <= 12000;
                case SATURATION -> value >= 0 && value <= 100;
                default -> value == 0 || value == 1;
            };
        }
    }

    private static final int ABSENT = -100;
    private static final int VERSION = 1;
    private static final String DUMP = "dumpsys color_display | head -n 12";
    private static final Pattern NIGHT = Pattern.compile(
            "(?m)^Night display:\\h*\\R\\h*Activated: (true|false)\\h*\\R\\h*Color temp: ([0-9]{4,5})\\h*$");
    // AOSP normally reports only Activated. Never guess an unknown saturation to restore.
    private static final Pattern LEVEL = Pattern.compile(
            "(?im)^Global saturation:\\h*\\R(?:\\h*Activated: (?:true|false)\\h*\\R)?\\h*"
                    + "(?:Saturation(?: level)?|Level):\\h*([0-9]{1,3})\\h*$");
    private static final String STORE = "tone-restore-v1";
    private final DeviceAction.Shell shell;
    private final AtomicFile file;
    private final boolean xiaomi;
    // Android allocates 100000 UIDs per user. Never address a different foreground user.
    private final int user = Process.myUid() / 100000;
    private final String settings = "settings --user " + user + " ";
    private final String temperatureRange = "cmd overlay lookup --user " + user
            + " android android:integer/config_nightDisplayColorTemperature";
    private boolean checked, saturation, night, paper;
    private int min, max;

    ToneSettings(Context app, DeviceAction.Shell shell) {
        this(new File(app.getNoBackupFilesDir(), STORE), shell,
                isXiaomi(Build.MANUFACTURER) || isXiaomi(Build.BRAND));
    }

    ToneSettings(File path, DeviceAction.Shell shell, boolean xiaomi) {
        this.shell = shell;
        file = new AtomicFile(path);
        this.xiaomi = xiaomi;
    }

    static boolean pending(Context app) {
        return new File(app.getNoBackupFilesDir(), STORE).exists();
    }

    private static boolean isXiaomi(String name) {
        return "Xiaomi".equalsIgnoreCase(name) || "Redmi".equalsIgnoreCase(name) || "Poco".equalsIgnoreCase(name);
    }

    void verifyUser() throws IOException {
        if (!Integer.toString(user).equals(shell.run("am get-current-user").trim()))
            throw new IOException("请切回伊布所在的手机用户后重试。");
    }

    private static int decimal(String raw) throws IOException {
        if (raw.equals("null")) return ABSENT;
        if (!raw.matches("-1|0|[1-9][0-9]{0,4}")) throw new IOException("系统设置读数不受支持。");
        return Integer.parseInt(raw);
    }

    private int read(Key key) throws IOException {
        int value;
        if (key == Key.SATURATION) {
            Matcher m = LEVEL.matcher(shell.run(DUMP));
            if (!m.find()) throw new IOException("无法核实全局饱和度。");
            value = decimal(m.group(1));
        } else {
            value = decimal(shell.run(settings + "get " + key.setting).trim());
        }
        if (!key.accepts(value)) throw new IOException("无法安全还原此显示设置。");
        return value;
    }

    private boolean grayReady() throws IOException {
        int mode = read(Key.GRAY);
        return read(Key.CORRECTION) != 1 || mode == 0;
    }

    private int bound(String suffix) throws IOException {
        // Overlay lookup prints either a literal integer or "@resource -> resolvedValue".
        String value = shell.run(temperatureRange + suffix).trim().replaceFirst("^@[0-9]+ -> ", "");
        return decimal(value);
    }

    private void detect() {
        String dump;
        try { dump = shell.run(DUMP); } catch (IOException unavailable) { dump = ""; }
        saturation = night = paper = false;
        if (LEVEL.matcher(dump).find()) {
            try {
                read(Key.SATURATION);
                saturation = shell.run("cmd color_display help").contains("set-saturation LEVEL");
            } catch (IOException unavailable) { /* Keep grayscale available. */ }
        }
        Matcher status = NIGHT.matcher(dump);
        if (status.find()) {
            try {
                min = bound("Min");
                max = bound("Max");
                int old = read(Key.TEMP);
                int active = read(Key.NIGHT);
                int actual = decimal(status.group(2));
                night = Key.TEMP.accepts(min) && min > 0 && Key.TEMP.accepts(max) && max > min
                        && actual >= min && actual <= max && (old == ABSENT || old == actual)
                        && (active == 1) == Boolean.parseBoolean(status.group(1));
            } catch (IOException unavailable) { /* No guessed Kelvin range. */ }
        }
        if (xiaomi && !night) {
            try { read(Key.PAPER); paper = true; }
            catch (IOException unavailable) { /* Never create a missing vendor setting. */ }
        }
        checked = true;
    }

    String probe() throws IOException {
        verifyUser();
        detect();
        String gray;
        channels = (saturation ? COLOR : 0) | (night ? HEAT : paper ? PAPER_SWITCH : 0);
        try {
            boolean ready = grayReady();
            if (ready && !saturation) channels |= GRAY_SWITCH;
            gray = ready ? "系统灰度可尝试" : "保留现有色彩校正";
        }
        catch (IOException unavailable) { gray = "灰度不可检测"; }
        return (saturation ? "饱和度可调" : "连续饱和度不可核实") + " · " + gray + "\n"
                + (night ? "夜间色温 " + min + "–" + max + " K" :
                paper ? "小米护眼开关（实验，需目视确认）" : "未检测到可用的护眼接口");
    }

    String apply(int level, int warmth) throws IOException {
        return apply(level, warmth, false);
    }

    String apply(int level, int warmth, boolean grayLink) throws IOException {
        return apply(level, warmth, grayLink, false);
    }

    String apply(int level, int warmth, boolean grayLink, boolean warmthLink) throws IOException {
        if (level < -1 || level > 100 || warmth < 0 || warmth > 100)
            throw new IOException("调色参数超出范围。");
        if (level == -1 && warmth == 0) return restore();
        verifyUser();
        load();
        if (!checked) detect();
        EnumMap<Key, Integer> target = new EnumMap<>(Key.class);
        channels = 0;
        ArrayList<String> result = new ArrayList<>();
        try {
            if (level >= 0 && saturation) {
                channels |= COLOR;
                target.put(Key.SATURATION, level);
                result.add("饱和度 " + level + "%");
            } else if (level >= 0 && (level == 0 || grayLink)) {
                boolean gray = level <= 40 || level < 60 && saved.containsKey(Key.CORRECTION);
                channels |= GRAY_SWITCH;
                if (!gray) result.add("灰度二档 · 原色");
                else if (!grayReady()) result.add("保留已有色彩校正");
                else {
                    target.put(Key.GRAY, 0);
                    target.put(Key.CORRECTION, 1);
                    result.add(grayLink ? "灰度二档 · 灰度" : "系统灰度已开启");
                }
            } else if (level >= 0) result.add("已跳过无法核实的饱和度");
            if (warmth > 0 && night) {
                channels |= HEAT;
                int temperature = max - Math.round((max - min) * (warmth * .01f));
                target.put(Key.TEMP, temperature);
                target.put(Key.NIGHT, 1);
                result.add("夜间色温 " + temperature + " K");
            } else if (warmth > 0 && paper) {
                channels |= PAPER_SWITCH;
                boolean enable = !warmthLink || warmth >= 60 || warmth > 40 && saved.containsKey(Key.PAPER);
                if (enable) target.put(Key.PAPER, 1);
                result.add("小米护眼" + (warmthLink ? "二档" : "开关") + (enable ? " · 开启" : " · 原设置")
                        + "（实验，强度由系统决定，请目视确认）");
            } else if (warmth > 0) result.add("已跳过不支持的护眼调色");

            releaseExcept(target);
            EnumMap<Key, Integer> before = new EnumMap<>(Key.class);
            for (Key key : target.keySet()) {
                int current = read(key);
                Entry previous = saved.get(key);
                if (previous != null && !previous.owns(current)) throw changed();
                before.put(key, current);
            }
            // Watch both halves of a setting, even when the switch was already on.
            // A later sensor update must not undo a manual change to that switch.
            for (Key key : target.keySet()) {
                int current = before.get(key);
                if (current == target.get(key)) saved.putIfAbsent(key, new Entry(current, current, current));
            }
            for (Key key : target.keySet()) {
                int current = before.get(key), value = target.get(key);
                if (current != value) {
                    Entry previous = saved.get(key);
                    change(key, previous == null ? current : previous.original, current, value, false);
                }
            }
            if (target.containsKey(Key.TEMP)) verifyNight(target.get(Key.TEMP));
            return String.join(" · ", result);
        } catch (IOException problem) {
            try { restore(); }
            catch (IOException unrestored) {
                if (file.getBaseFile().exists()) throw new IOException("调色中断，请连接本机 ADB 后点一键恢复。");
                throw unrestored;
            }
            throw problem;
        }
    }

    private void verifyNight(int temperature) throws IOException {
        // Secure settings can be writable even when the OEM's display service ignores them.
        for (int attempt = 0; attempt < 3; attempt++) {
            if (attempt > 0) android.os.SystemClock.sleep(65);
            Matcher live = NIGHT.matcher(shell.run(DUMP));
            if (live.find() && "true".equals(live.group(1)) && decimal(live.group(2)) == temperature) return;
        }
        throw new IOException("系统未确认夜间色温已生效。");
    }

    String restore() throws IOException {
        if (!file.getBaseFile().exists()) return "没有待恢复的系统调色。";
        verifyUser();
        load();
        releaseExcept(new EnumMap<>(Key.class));
        return "已恢复原有系统调色。";
    }

    private static IOException changed() {
        return new IOException("检测到外部调色修改，已保留手动设置。");
    }

    private void releaseExcept(EnumMap<Key, Integer> keep) throws IOException {
        Key[] keys = Key.values();
        IOException problem = null;
        EnumSet<Key> blocked = EnumSet.noneOf(Key.class);
        for (int i = keys.length - 1; i >= 0; i--) {
            Key key = keys[i];
            Entry entry = saved.get(key);
            if (entry == null || keep.containsKey(key) || blocked.contains(key)) continue;
            Key paired = key == Key.CORRECTION ? Key.GRAY : key == Key.NIGHT ? Key.TEMP : null;
            try {
                int current = read(key);
                Entry other = saved.get(paired);
                // Do not turn off a color correction just selected in Settings.
                if (paired != null && current == 1 && (other != null ? !other.owns(read(paired))
                        : paired == Key.GRAY && read(paired) != 0)) {
                    saved.remove(paired);
                    saved.remove(key);
                    persist();
                    throw changed();
                }
                if (!entry.owns(current) || current == entry.original) {
                    saved.remove(key);
                    persist();
                    if (!entry.owns(current)) throw changed();
                } else change(key, entry.original, current, entry.original, true);
            } catch (IOException failure) {
                // If turning off the switch failed, keep its value untouched for a retry.
                if (paired != null && saved.containsKey(key)) blocked.add(paired);
                problem = failure;
            }
        }
        if (problem != null) throw problem;
    }

    private void change(Key key, int original, int current, int target, boolean restoring) throws IOException {
        if (!key.accepts(target) || key == Key.PAPER && !xiaomi)
            throw new IOException("不支持此显示设置。");
        saved.put(key, new Entry(original, current, target));
        persist(); // Connection loss before or after the shell write is recoverable.
        if (key == Key.SATURATION) shell.run("cmd color_display set-saturation " + target);
        else if (target == ABSENT) shell.run(settings + "delete " + key.setting);
        else shell.run(settings + "put " + key.setting + " " + target);
        if (read(key) != target) {
            // The display service processes set-saturation asynchronously.
            if (key == Key.SATURATION) android.os.SystemClock.sleep(90);
            if (key != Key.SATURATION || read(key) != target)
                throw new IOException("系统未应用调色，请检查无线调试和系统限制。");
        }
        if (restoring) saved.remove(key);
        else saved.put(key, new Entry(original, target, target));
        persist();
    }

    private static final class Entry {
        final int original, before, after;
        Entry(int original, int before, int after) {
            this.original = original;
            this.before = before;
            this.after = after;
        }
        boolean owns(int value) { return value == before || value == after; }
    }

    private final EnumMap<Key, Entry> saved = new EnumMap<>(Key.class);

    private void load() throws IOException {
        saved.clear();
        if (!file.getBaseFile().exists()) return;
        try (DataInputStream in = new DataInputStream(file.openRead())) {
            if (in.readInt() != VERSION || in.readInt() != user) throw new IOException();
            for (Key key : Key.values()) {
                if (!in.readBoolean()) continue;
                Entry entry = new Entry(in.readInt(), in.readInt(), in.readInt());
                if (!key.accepts(entry.original) || !key.accepts(entry.before) || !key.accepts(entry.after))
                    throw new IOException();
                saved.put(key, entry);
            }
            if (saved.isEmpty() || in.read() != -1) throw new IOException();
        } catch (IOException invalid) { throw new IOException("系统调色备份异常，请到系统设置核对。"); }
    }

    private void persist() throws IOException {
        if (saved.isEmpty()) {
            file.delete();
            if (file.getBaseFile().exists()) throw new IOException("未能清除系统调色记录。");
            return;
        }
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        DataOutputStream out = new DataOutputStream(buffer);
        out.writeInt(VERSION);
        out.writeInt(user);
        for (Key key : Key.values()) {
            Entry entry = saved.get(key);
            out.writeBoolean(entry != null);
            if (entry != null) {
                out.writeInt(entry.original);
                out.writeInt(entry.before);
                out.writeInt(entry.after);
            }
        }
        byte[] bytes = buffer.toByteArray();
        FileOutputStream output = file.startWrite();
        try {
            output.write(bytes);
            file.finishWrite(output);
        } catch (IOException failure) {
            file.failWrite(output);
            throw new IOException("保存系统调色备份失败。");
        }
        // AtomicFile can log a failed rename without throwing. Check the durable record first.
        if (!Arrays.equals(bytes, file.readFully())) throw new IOException("系统调色备份校验失败。");
    }
}
