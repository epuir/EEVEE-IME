package ime.eevee;

import java.util.EnumSet;

final class VisualCapabilitiesChecks {
    private static void check(boolean value, String message) {
        if (!value) throw new AssertionError("Visual capabilities: " + message);
    }

    static VisualCapabilities full() {
        return new VisualCapabilities(EnumSet.allOf(Signal.class), true, ToneSettings.COLOR | ToneSettings.HEAT,
                true, false, true, true, true);
    }

    static void run() throws Exception {
        VisualCapabilities empty = new VisualCapabilities(EnumSet.noneOf(Signal.class), false,
                ToneSettings.HEAT | ToneSettings.COLOR, false, true, false, false, false);
        String basic = FilterDesign.prompt("夜雨", null, empty);
        check(empty.channels == 0 && !empty.web && basic.contains("禁止输出 system") && !basic.contains("warmth")
                && !basic.contains("saturation") && !basic.contains("LIGHT") && basic.contains("预览"), "no implicit ADB");
        VisualCapabilities gray = new VisualCapabilities(EnumSet.of(Signal.TILT, Signal.MIC), true,
                ToneSettings.GRAY_SWITCH, true, true, true, true, false);
        String filter = FilterDesign.prompt("晚霞", null, gray);
        check(filter.contains("TILT") && !filter.contains("LIGHT") && !filter.contains("MIC")
                && filter.contains("saturation 只能为 0") && !filter.contains("warmth"), "gray only");
        String draw = CreativeProgram.prompt("声控", gray);
        check(draw.contains("f.tiltAvailable") && draw.contains("f.micAvailable") && draw.contains("只用 2d")
                && !draw.contains("f.lux") && !draw.contains("f.cameraLight"), "drawing API scoped");
        VisualCapabilities noProbe = new VisualCapabilities(EnumSet.of(Signal.LIGHT), true, 0, true, false,
                true, true, true);
        check(noProbe.filterGuide().contains("禁止输出 system"), "enhanced requires detection");
        FilterDesign old = FilterDesign.parse("""
                {"title":"流光","strength":70,"layers":[{"type":"glow","signal":"TILT"}],
                 "system":{"saturation":30,"warmth":50}}
                """);
        String revised = FilterDesign.prompt("提高亮度", old, noProbe);
        check(!revised.contains("saturation") && !revised.contains("warmth") && !revised.contains("TILT")
                && revised.contains("glow") && old.tone != null, "revision does not leak unsupported fields");
        FilterCompatibility binary = FilterCompatibility.adapt(old, noProbe.normal, ToneSettings.PAPER_SWITCH);
        check(binary.design.tone.warmth == old.tone.warmth && binary.note.contains("开关"), "switch only");
        CreativeProgram base = CreativeProgram.of("雨", "2d", "function draw(f){f.ctx.clearRect(0,0,f.w,f.h)}");
        String update = EffectChanges.prompt(TaskBook.creative(base), "夜色", true, noProbe);
        check(update.contains("f.lux") && !update.contains("f.micAvailable") && update.contains(base.format()),
                "same capability rules for revisions");
        check(!full().normal.contains(Signal.CAMERA) && !full().normal.contains(Signal.STEPS)
                && !full().normal.contains(Signal.SPEED) && !full().normal.contains(Signal.MIC), "foreground only");
    }
}
