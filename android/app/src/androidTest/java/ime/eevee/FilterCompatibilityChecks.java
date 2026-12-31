package ime.eevee;

import java.io.IOException;
import java.util.Collections;
import java.util.EnumSet;

import ime.eevee.FilterDesign.Layer;

/** Exercise the generator's fallback rules without running sensors or changing display settings. */
final class FilterCompatibilityChecks {
    private static void check(boolean ok, String message) {
        if (!ok) throw new AssertionError("Filter compatibility: " + message);
    }

    static void run() throws IOException {
        EnumSet<Signal> both = EnumSet.of(Signal.LIGHT, Signal.TILT);
        EnumSet<Signal> none = EnumSet.noneOf(Signal.class);
        FilterDesign mixed = FilterDesign.parse("""
                {"title":"夜风","strength":82,"layers":[{"type":"glow","signal":"TILT","speed":12}],
                 "system":{"warmth":70,"saturation":45,"signal":"LIGHT","react":-80}}
                """);
        String original = mixed.encode();
        int full = ToneSettings.COLOR | ToneSettings.HEAT;
        FilterCompatibility same = FilterCompatibility.adapt(mixed, both, full);
        check(same.design == mixed && same.note.isEmpty(), "supported recipe");
        FilterCompatibility local = FilterCompatibility.adapt(mixed, both, 0);
        check(local.design.tone == null && local.design.layers.size() == 2
                && local.design.layers.get(0) == mixed.layers.get(0)
                && local.note.contains("饱和度") && local.note.contains("暖色"), "independent fallbacks");
        Layer warm = local.design.layers.get(1);
        check(warm.type.equals("tint") && warm.signal == Signal.LIGHT && warm.react == -80
                && warm.opacity > 0 && warm.opacity < 50, "linked warm tint");
        check(FilterCompatibility.adapt(local.design, both, 0).note.isEmpty(), "no duplicate tints");
        FilterCompatibility basic = FilterCompatibility.adapt(mixed, none, 0);
        for (Layer layer : basic.design.layers) check(layer.signal == null && layer.react == 0, "no sensors");
        check(basic.design.layers.get(0).speed == 12 && basic.design.strength == mixed.strength
                && mixed.encode().equals(original), "animation and original preserved");
        check(FilterDesign.parse(basic.design.encode()).encode().equals(basic.design.encode()), "portable recipe");

        SystemTone heat = FilterCompatibility.adapt(mixed, none, ToneSettings.HEAT | ToneSettings.GRAY_SWITCH).design.tone;
        check(heat != null && heat.saturation == -1 && heat.warmth == 70 && heat.signal == null && heat.react == 0,
                "partial saturation cannot enable a gray switch");
        FilterDesign mono = new FilterDesign("灰度", 100, Collections.emptyList(), new SystemTone(0, 0, null, 0));
        check(FilterCompatibility.adapt(mono, none, ToneSettings.GRAY_SWITCH).design == mono, "hardware gray");
        try {
            FilterCompatibility.adapt(mono, none, 0);
            throw new AssertionError("Cannot fake full-screen grayscale with a tint");
        } catch (IOException expected) {
            check(expected.getMessage().contains("色彩校正"), "gray guidance");
        }
        FilterDesign night = new FilterDesign("夜读", 0, Collections.emptyList(), new SystemTone(-1, 66, Signal.LIGHT, -90));
        check(FilterCompatibility.adapt(night, both, ToneSettings.PAPER_SWITCH).design == night, "warm switch");
        FilterDesign tint = FilterCompatibility.adapt(night, none, 0).design;
        check(tint.tone == null && tint.layers.size() == 1 && FilterPlan.draws(tint), "visible tone-only fallback");
        FilterDesign fullStack = new FilterDesign("细雨", 74,
                Collections.nCopies(FilterDesign.MAX_LAYERS, FilterDesign.defaultLayer("rain")), night.tone);
        FilterCompatibility limited = FilterCompatibility.adapt(fullStack, both, 0);
        check(limited.design.tone == null && limited.design.layers.equals(fullStack.layers)
                && limited.note.contains(FilterDesign.MAX_LAYERS + " 层"), "preserve full stack");
    }
}
