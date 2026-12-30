package ime.eevee;

import java.io.IOException;

/** Exercises untrusted recipe text and sensor math without touching display settings. */
final class ToneRecipeChecks {
    private static final String PREFIX = "{\"title\":\"暮色\",\"strength\":75,\"layers\":[],\"system\":";

    private static void check(boolean ok, String detail) {
        if (!ok) throw new AssertionError("System tone " + detail);
    }

    private static void reject(String system) {
        try {
            FilterDesign.parse(PREFIX + system + "}");
            throw new AssertionError("Invalid system tone accepted " + system);
        } catch (IOException expected) { }
    }

    static void run() throws IOException {
        FilterDesign plain = FilterDesign.presets().get(0);
        check(plain.tone == null && !plain.encode().contains("\"system\""), "legacy preset");
        FilterDesign combined = FilterDesign.parse("""
                {"title":"暮色","strength":75,"layers":[{"type":"glow","signal":"TILT"}],
                 "system":{"warmth":90,"saturation":25,"react":-100,"signal":"LIGHT"}}
                """);
        SystemTone tone = combined.tone;
        check(tone.equals(new SystemTone(25, 90, Signal.LIGHT, -100))
                && combined.layers.get(0).signal == Signal.TILT, "independent sensors");
        check(combined.encode().equals(FilterDesign.parse(combined.encode()).encode()), "round trip");
        check(plain.withTone(tone).withTone(null).encode().equals(plain.encode()), "remove preserves layers");
        FilterDesign mono = FilterDesign.parse(PREFIX + "{\"saturation\":0}}");
        check(mono.tone.warmth == 0 && mono.tone.saturation == 0 && mono.layers.get(0).opacity == 0
                && !mono.encode().contains("\"warmth\""), "gray only");
        FilterPlan plan = new FilterPlan(combined, mono, 1320, 420, 0);
        FilterPlan restored = FilterPlan.decode(plan.encode());
        FilterPlan overlay = restored.withoutTone();
        check(restored.hasTone() && !overlay.hasTone() && overlay.main.layers.get(0).signal == Signal.TILT
                && overlay.alternate != null && overlay.start == restored.start && overlay.end == restored.end,
                "restore disarms both periods but preserves the overlay");
        check(new FilterPlan(mono, null, 1, 2, 0).withoutTone() == null, "no empty window on restore");
        check(!FilterPlan.draws(mono) && !FilterPlan.draws(null)
                && new FilterPlan(mono, null, 1, 2, 0).trial() == null, "no invisible trial window");
        FilterDesign clear = new FilterDesign("关闭图层", 0, combined.layers, tone);
        check(!FilterPlan.draws(clear) && FilterPlan.draws(combined), "zero strength is transparent");
        FilterPlan trial = new FilterPlan(combined, combined, 1, 2, 3).trial();
        check(trial != null && !trial.hasTone() && trial.alternate == null && trial.blur == 3
                && trial.main.layers.get(0).signal == Signal.TILT, "trial strips ADB and schedule only");
        check(FilterCenterActivity.matches("打开ADB增强调色") && FilterCenterActivity.matches("系统调色随环境光变化"),
                "open tone editor or design from terminal");
        SystemTone off = new SystemTone(80, 10, null, 0);
        SystemTone middle = new SystemTone(50, 50, null, 0);
        SystemTone on = new SystemTone(13, 90, null, 0);
        check(!ToneSettings.needsUpdate(0, off, on), "do not repeat unsupported ADB calls");
        for (int step : new int[]{ToneSettings.GRAY_SWITCH, ToneSettings.PAPER_SWITCH}) {
            check(!ToneSettings.needsUpdate(step, off, middle)
                    && ToneSettings.needsUpdate(step, off, on) && ToneSettings.needsUpdate(step, on, off)
                    && !ToneSettings.needsUpdate(step, on, middle), "sensor hysteresis");
        }
        check(ToneSettings.needsUpdate(ToneSettings.COLOR, off, middle)
                && ToneSettings.needsUpdate(ToneSettings.HEAT, off, middle), "continuous channels");
        check(restored.at(30).tone.equals(mono.tone) && restored.at(600).tone.equals(tone), "schedule");
        String prompt = FilterDesign.prompt("减少颗粒", combined, VisualCapabilitiesChecks.full());
        check(prompt.contains(combined.encode()) && prompt.contains("warmth") && prompt.contains("saturation")
                && prompt.contains("用户确认"), "revision protocol");

        SystemTone base = new SystemTone(25, 90, null, 0);
        check(base.equals(tone.resolved(new float[]{0})) && base.equals(tone.resolved(null))
                && base.equals(tone.resolved(new float[]{Float.NaN}))
                && base.equals(tone.resolved(new float[]{1, 2})), "dark and unavailable readings");
        SystemTone bright = tone.resolved(new float[]{100000});
        check(bright.warmth == 1 && bright.saturation == 100, "reverse light response");
        SystemTone positive = new SystemTone(0, 0, Signal.NEAR, 100);
        check(positive.resolved(new float[]{0}).saturation == 100
                && positive.resolved(new float[]{1}).equals(mono.tone), "saturation only");
        SystemTone warm = new SystemTone(-1, 80, Signal.BATTERY, 80);
        check(warm.resolved(new float[]{.50f, 0, 28}).equals(warm.resolved(new float[]{.51f, 0, 28}))
                && warm.resolved(new float[]{.50f, 0, 28}).saturation == -1, "quantization and omitted axis");
        for (Signal signal : Signal.values()) {
            String json = "{\"warmth\":100,\"signal\":\"" + signal.name() + "\"}";
            if (signal.sensitive()) reject(json);
            else {
                SystemTone linked = FilterDesign.parse(PREFIX + json + "}").tone;
                check(linked.signal == signal && linked.react == 60 && linked.saturation == -1, "link " + signal);
            }
        }
        for (String invalid : new String[]{"null", "[]", "{}", "false", "{\"warmth\":0}", "{\"warmth\":101}",
                "{\"saturation\":-1}", "{\"saturation\":101}", "{\"warmth\":\"50\"}", "{\"warmth\":2.5}",
                "{\"saturation\":true}", "{\"warmth\":10,\"warmth\":11}", "{\"warmth\":1},\"system\":{\"warmth\":2}",
                "{\"react\":10,\"saturation\":1}", "{\"signal\":\"LIGHT\",\"react\":-101,\"warmth\":12}",
                "{\"warmth\":20,\"signal\":\"RAW\"}", "{\"warmth\":20,\"signal\":null,\"signal\":\"LIGHT\"}",
                "{\"saturation\":0,\"command\":\"adb\"}", "{\"warmth\":23,\"approved\":true}",
                "{\"warmth\":32,\"settings\":{}}", "{\"warmth\":12,\"port\":1234}"}) {
            reject(invalid);
        }
    }
}
