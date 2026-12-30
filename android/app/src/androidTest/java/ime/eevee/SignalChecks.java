package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.content.pm.PackageManager;

import java.util.Collections;
import java.util.EnumSet;
import java.util.HashSet;
import java.util.Set;

final class SignalChecks {
    static void run(Context app) throws Exception {
        for (Class<?> page : new Class<?>[]{SensorCenterActivity.class, HardwareActivity.class}) {
            check(!app.getPackageManager().getActivityInfo(new ComponentName(app, page), 0).exported, "private pages");
        }
        check(Signal.requested("function draw(f){ f.ctx.fillRect(f.x, f.y, f.w, f.h); }").isEmpty(), "no subscriptions");
        check(Signal.requested("function draw(f){ const {shake, lux: l}=f; return f['near'] || f.speed; }")
                .equals(EnumSet.of(Signal.ACCEL, Signal.LIGHT, Signal.NEAR)), "mixed declarations");
        String api = CreativeProgram.api(), defaults = SensorFrame.defaults();
        Set<String> keys = new HashSet<>();
        StringBuilder source = new StringBuilder("function draw(f){");
        for (Signal s : Signal.values()) {
            check(keys.add(s.available) && api.contains("f." + s.available)
                    && defaults.contains(s.available + ":false"), "availability " + s);
            check(s.permissions().length == (s == Signal.SPEED ? 2 : s.permission == null ? 0 : 1), "grants");
            check(!s.format(new float[s.fields.length]).isEmpty(), "meter");
            for (String field : s.fields) {
                check(keys.add(field) && api.contains("f." + field) && defaults.contains(field + ":"), "API " + field);
                check(Signal.requested("f." + field).equals(Collections.singleton(s)), "unique " + field);
                source.append("f.").append(field).append(';');
            }
        }
        CreativeProgram program = CreativeProgram.of("感应", "2d", source.append('}').toString());
        check(program.signals.size() == Signal.values().length, "all signals");
        EnumSet<Signal> safe = EnumSet.allOf(Signal.class);
        safe.removeAll(EnumSet.of(Signal.CAMERA, Signal.SPEED, Signal.MIC, Signal.STEPS));
        check(Signal.overlaySignals(program, -1).equals(safe), "private signals cannot reach overlays");
        check(Signal.overlaySignals(program, 0).isEmpty(), "opt out");
        check(Signal.overlaySignals(program, Signal.overlayMask(EnumSet.of(Signal.BATTERY, Signal.MIC)))
                .equals(EnumSet.of(Signal.BATTERY)), "respect selection");
        check(CreativeExample.SAIL.open(app).creative.signals.containsAll(EnumSet.of(Signal.TILT, Signal.ACCEL,
                Signal.GYRO, Signal.NEAR, Signal.LIGHT)), "sail");
        check(CreativeExample.BLOOM.open(app).creative.signals.contains(Signal.MIC), "audio");
        check(EffectDesigns.looksVisual("摇一摇手机让海水涌出来") && !EffectDesigns.looksVisual("写脚本统计步数"), "routing");
        SensorFrame frame = new SensorFrame();
        frame.sample(Signal.NEAR, 1);
        frame.sample(Signal.BATTERY, .73f, 0, 31f);
        frame.sample(Signal.LIGHT, Float.NaN);
        frame.sample(Signal.SPEED, 1, 2);
        String values = frame.values();
        check(values.contains("near:true") && values.contains("charging:false") && values.contains("battery:0.73")
                && !values.contains("speed") && !values.contains("NaN"), "sanitized values");
        frame.retain(Collections.singleton(Signal.NEAR));
        check(!frame.values().contains("battery"), "revocation");
        frame.clear();
        check(frame.values().equals("{}"), "pause");
        int[] nec = HardwareActivity.nec(1, 2);
        check(nec.length == 67 && nec[0] == 9000 && nec[1] == 4500 && nec[3] == 1688
                && nec[19] == 563 && nec[37] == 1688 && nec[53] == 563, "manual IR packet");
    }

    private static void check(boolean value, String reason) {
        if (!value) throw new AssertionError("Sensor " + reason);
    }
}
