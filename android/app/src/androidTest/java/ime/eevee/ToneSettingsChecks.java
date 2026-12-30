package ime.eevee;

import android.content.Context;
import android.os.Process;
import android.util.AtomicFile;

import java.io.File;
import java.io.IOException;
import java.util.HashMap;
import java.util.Map;

/** In-memory system settings and a separate disposable recovery file. No live ADB operations. */
final class ToneSettingsChecks {
    private static final String MODE = "secure accessibility_display_daltonizer";
    private static final String ON = "secure accessibility_display_daltonizer_enabled";
    private static final String TEMP = "secure night_display_color_temperature";
    private static final String NIGHT = "secure night_display_activated";
    private static final String PAPER = "system screen_paper_mode_enabled";
    private static final int USER = Process.myUid() / 100000;

    private static final class Fake implements DeviceAction.Shell {
        final Map<String, String> data = new HashMap<>();
        boolean supportsNight, ignoreNight, numeric, supportsCommand, disconnected, foreign;
        int writes, dropAfter, denyAt, level = 83;

        @Override public String run(String cmd) throws IOException {
            if (disconnected) throw new IOException("offline");
            if (cmd.equals("am get-current-user")) return Integer.toString(foreign ? USER + 1 : USER);
            if (cmd.equals("dumpsys color_display | head -n 12")) {
                return "Night display:\n    " + (supportsNight ? "Activated: " + (!ignoreNight && "1".equals(data.get(NIGHT)))
                        + "\n    Color temp: " + data.getOrDefault(TEMP, "3200") : "Not available")
                        + "\nGlobal saturation:\n    Activated: true\n" + (numeric ? "    Level: " + level + "\n" : "");
            }
            if (cmd.equals("cmd color_display help")) {
                if (supportsCommand) return "  set-saturation LEVEL\n";
                throw new IOException("unsupported");
            }
            if (cmd.matches("cmd color_display set-saturation (?:100|[0-9]{1,2})")) {
                writes++;
                level = Integer.parseInt(cmd.substring(cmd.lastIndexOf(' ') + 1));
                return "";
            }
            String range = "cmd overlay lookup --user " + USER + " android android:integer/config_nightDisplayColorTemperature";
            if (cmd.equals(range + "Min")) return "@17891797 -> 2600";
            if (cmd.equals(range + "Max")) return "4000";
            String prefix = "settings --user " + USER + " ";
            check(cmd.startsWith(prefix));
            String[] fields = cmd.substring(prefix.length()).split(" ");
            String key = fields[1] + " " + fields[2];
            check(key.equals(MODE) || key.equals(ON) || key.equals(TEMP) || key.equals(NIGHT) || key.equals(PAPER));
            if ("get".equals(fields[0])) {
                check(fields.length == 3);
                return data.getOrDefault(key, "null") + "\n";
            }
            writes++;
            if (writes == denyAt) return "not allowed";
            if ("put".equals(fields[0])) {
                check(fields.length == 4 && fields[3].matches("-?[0-9]{1,5}"));
                data.put(key, fields[3]);
            } else {
                check("delete".equals(fields[0]) && fields.length == 3 && !key.equals(PAPER));
                data.remove(key);
            }
            if (writes == dropAfter) {
                disconnected = true;
                throw new IOException("lost write result");
            }
            return "";
        }
    }

    static void run(Context app) throws Exception {
        File file = new File(app.getCacheDir(), "test-tone-recovery");
        AtomicFile journal = new AtomicFile(file);
        journal.delete();
        try {
            Fake system = new Fake();
            ToneSettings tone = new ToneSettings(file, system, false);
            check(tone.probe().contains("灰度") && system.writes == 0);
            check(tone.channels() == ToneSettings.GRAY_SWITCH);
            Fake continuous = new Fake();
            continuous.numeric = continuous.supportsCommand = continuous.supportsNight = true;
            ToneSettings supported = new ToneSettings(file, continuous, false);
            supported.probe();
            check(supported.channels() == (ToneSettings.HEAT | ToneSettings.COLOR) && continuous.writes == 0);
            Fake protectedColors = new Fake();
            protectedColors.data.put(MODE, "13");
            protectedColors.data.put(ON, "1");
            ToneSettings preserve = new ToneSettings(file, protectedColors, false);
            preserve.probe();
            check(preserve.channels() == 0 && protectedColors.writes == 0);
            rejected(() -> tone.apply(-2, 20));
            rejected(() -> tone.apply(101, 20));
            rejected(() -> tone.apply(10, -1));
            rejected(() -> tone.apply(10, 101));
            // Android only reports Active. A partial saturation must not turn the display gray.
            check(tone.apply(56, 50).contains("跳过") && system.writes == 0 && !file.exists());
            system.data.put(MODE, "12");
            tone.apply(0, 0, true);
            check(file.exists() && "0".equals(system.data.get(MODE)) && "1".equals(system.data.get(ON)));
            int writes = system.writes;
            new ToneSettings(file, system, false).apply(54, 0, true);
            check(system.writes == writes);
            tone.apply(60, 0, true);
            check(system.data.size() == 1 && system.data.get(MODE).equals("12") && !file.exists());
            tone.apply(45, 0, true);
            check(system.writes == writes + 2);
            tone.apply(40, 0, true);
            system.data.put(MODE, "13"); // User selected a different correction mode.
            rejected(tone::restore);
            check(!file.exists() && "13".equals(system.data.get(MODE)) && system.data.get(ON).equals("1"));
            check(tone.apply(0, 0).contains("保留") && !file.exists());

            Fake night = new Fake();
            night.supportsNight = true;
            night.data.put(TEMP, "3100");
            ToneSettings both = new ToneSettings(file, night, false);
            both.apply(0, 50);
            check(night.data.get(TEMP).equals("3300") && night.data.get(NIGHT).equals("1"));
            both.apply(-1, 30);
            check(night.data.size() == 2 && night.data.get(TEMP).equals("3580"));
            new ToneSettings(file, night, false).restore();
            check(night.data.size() == 1 && night.data.get(TEMP).equals("3100") && !file.exists());
            night.ignoreNight = true;
            rejected(() -> both.apply(-1, 50));
            check(!file.exists() && night.data.size() == 1 && night.data.get(TEMP).equals("3100"));
            night.ignoreNight = false;
            night.data.put(NIGHT, "1");
            both.apply(-1, 50);
            night.data.put(NIGHT, "0");
            rejected(() -> new ToneSettings(file, night, false).apply(-1, 80));
            check(night.data.get(NIGHT).equals("0") && night.data.get(TEMP).equals("3100") && !file.exists());
            night.numeric = true;
            check(new ToneSettings(file, night, false).apply(33, 0).contains("跳过"));
            night.supportsCommand = true;
            ToneSettings levels = new ToneSettings(file, night, false);
            levels.apply(35, 40);
            check(night.level == 35);
            levels.apply(55, 0);
            check(night.level == 55 && night.data.get(TEMP).equals("3100"));
            levels.restore();
            check(night.level == 83 && !file.exists());
            levels.apply(30, 0);
            night.level = 88;
            rejected(() -> levels.apply(50, 0));
            check(night.level == 88 && !file.exists());

            Fake mi = new Fake();
            new ToneSettings(file, mi, true).apply(-1, 30);
            mi.data.put(PAPER, "2");
            new ToneSettings(file, mi, true).apply(-1, 30);
            mi.data.put(PAPER, "0");
            new ToneSettings(file, mi, false).apply(-1, 30);
            check(mi.writes == 0);
            ToneSettings xiaomi = new ToneSettings(file, mi, true);
            check(xiaomi.apply(-1, 30).contains("实验") && mi.data.get(PAPER).equals("1"));
            xiaomi.restore();
            check(mi.data.get(PAPER).equals("0") && !file.exists());
            xiaomi.apply(-1, 50, false, true);
            check(mi.data.get(PAPER).equals("0"));
            xiaomi.apply(-1, 60, false, true);
            new ToneSettings(file, mi, true).apply(-1, 41, false, true);
            check(mi.data.get(PAPER).equals("1"));
            xiaomi.apply(-1, 40, false, true);
            check(mi.data.get(PAPER).equals("0") && !file.exists());

            Fake blocked = new Fake();
            blocked.denyAt = 2;
            ToneSettings denied = new ToneSettings(file, blocked, false);
            rejected(() -> denied.apply(0, 0));
            check(blocked.data.isEmpty() && !file.exists());
            blocked.data.put(MODE, "12; echo ignored");
            int safe = blocked.writes;
            rejected(() -> denied.apply(0, 0));
            check(blocked.writes == safe && !file.exists());
            blocked.foreign = true;
            rejected(() -> denied.apply(0, 0));
            check(blocked.writes == safe);

            Fake lost = new Fake();
            lost.dropAfter = 2;
            rejected(() -> new ToneSettings(file, lost, false).apply(0, 0));
            check(file.exists() && lost.data.size() == 2);
            lost.disconnected = false;
            new ToneSettings(file, lost, false).restore();
            check(lost.data.isEmpty() && !file.exists());
        } finally {
            journal.delete();
        }
    }

    private interface Operation { void run() throws IOException; }

    private static void rejected(Operation action) {
        try { action.run(); throw new AssertionError("Unsafe system color action"); }
        catch (IOException expected) { }
    }

    private static void check(boolean value) {
        if (!value) throw new AssertionError("System tone rollback");
    }
}
