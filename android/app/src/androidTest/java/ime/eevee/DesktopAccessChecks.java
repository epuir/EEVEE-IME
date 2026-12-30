package ime.eevee;

import android.content.Context;
import android.content.ContextWrapper;
import android.content.SharedPreferences;

import java.util.EnumSet;
import java.util.HashSet;
import java.util.Set;

final class DesktopAccessChecks {
    static void run(Context target) {
        Set<String> files = new HashSet<>();
        String suffix = "_desktop_test_" + System.nanoTime();
        Context c = new ContextWrapper(target) {
            @Override public SharedPreferences getSharedPreferences(String name, int mode) {
                files.add(name + suffix);
                return target.getSharedPreferences(name + suffix, mode);
            }
        };
        String base = "ee.onDesktop(f=>f.icons)";
        String music = base + ";f.music.bass + f.sensors.cameraLight + f.sensors.steps + f.sensors.speedMps";
        String art = base + ";f['art']";
        String sound = base + ";ee.sound.play({})";
        String source = sound + ";f.art && f.sensors.battery";
        String key = SynthBus.key(source);
        try {
            check(!DesktopAccess.needsReview(c, null) && !DesktopAccess.needsReview(c, music),
                    "inactive and sensitive signals");
            check(DesktopAccess.requestedSensors(music + ";f.tiltX + f.sensors['shake'] + f.sensors.lux")
                    .equals(EnumSet.of(Signal.TILT, Signal.ACCEL, Signal.LIGHT)), "requested inputs");
            check(DesktopAccess.needsReview(c, art), "art before review");
            DesktopTask.art(c, art, false);
            check(!DesktopAccess.needsReview(c, art), "legacy art refusal");
            check(DesktopAccess.needsReview(c, sound), "sound before review");
            SynthBus.allow(c, SynthBus.key(sound), "test", true);
            check(!DesktopAccess.needsReview(c, sound), "legacy sound consent");
            String battery = base + ";f.sensors.battery";
            check(DesktopAccess.needsReview(c, battery) == Signal.BATTERY.supported(c), "device support");
            DesktopSensors.save(c, SynthBus.key(battery), EnumSet.noneOf(Signal.class));
            check(!DesktopAccess.needsReview(c, battery), "legacy sensor refusal");

            check(DesktopAccess.needsReview(c, source) && !DesktopTask.art(c, source)
                    && !SynthBus.prefs(c).contains(key) && DesktopSensors.selected(c, source, false) == 0,
                    "inspection grants nothing");
            DesktopAccess.save(c, source, EnumSet.of(Signal.BATTERY, Signal.MIC, Signal.CAMERA), true, true);
            int batteryOnly = Signal.BATTERY.supported(c) ? 1 << Signal.BATTERY.ordinal() : 0;
            check(!DesktopAccess.needsReview(c, source) && DesktopTask.art(c, source)
                    && SynthBus.prefs(c).contains(key) && DesktopSensors.selected(c, source, true) == batteryOnly,
                    "saved choices respect sensor allowlist");
            String edit = source + ";f.time";
            check(DesktopAccess.needsReview(c, edit) && !DesktopTask.art(c, edit)
                    && !SynthBus.prefs(c).contains(SynthBus.key(edit)) && DesktopSensors.selected(c, edit, false) == 0,
                    "edits do not inherit consent");
            DesktopAccess.save(c, source, EnumSet.noneOf(Signal.class), false, false);
            check(!DesktopAccess.needsReview(c, source) && !DesktopTask.art(c, source)
                    && !SynthBus.prefs(c).contains(key) && DesktopSensors.selected(c, source, true) == 0,
                    "decline remembered even with legacy tilt");
        } finally {
            SynthBus.update(target);
            for (String file : files) target.deleteSharedPreferences(file);
        }
    }

    private static void check(boolean ok, String message) {
        if (!ok) throw new AssertionError("desktop access: " + message);
    }
}
