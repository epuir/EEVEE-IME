package ime.eevee;

import java.io.IOException;
import java.util.ArrayList;
import java.util.EnumSet;
import java.util.List;
import java.util.Set;

import ime.eevee.FilterDesign.Layer;

/** Adapts a validated recipe to a capability snapshot without modifying the saved original. */
final class FilterCompatibility {
    final FilterDesign design;
    final String note;

    private FilterCompatibility(FilterDesign design, String note) {
        this.design = design;
        this.note = note;
    }

    static FilterCompatibility adapt(FilterDesign source, Set<Signal> available, int channels) throws IOException {
        List<String> notes = new ArrayList<>();
        EnumSet<Signal> missing = EnumSet.noneOf(Signal.class);
        List<Layer> layers = new ArrayList<>(source.layers);
        int strength = source.strength;
        SystemTone tone = source.tone;
        if (tone != null) {
            int saturation = tone.saturation;
            int warmth = tone.warmth;
            Signal signal = tone.signal;
            if (signal != null && !available.contains(signal)) {
                missing.add(signal);
                signal = null;
            }
            // A binary gray switch cannot reproduce partial desaturation.
            if (saturation >= 0 && (channels & ToneSettings.COLOR) == 0
                    && !(saturation == 0 && (channels & ToneSettings.GRAY_SWITCH) != 0)) {
                notes.add(saturation == 0 ? "全屏灰度请在系统色彩校正中开启" : "已跳过系统饱和度调整");
                saturation = -1;
            }
            if (warmth > 0 && (channels & (ToneSettings.HEAT | ToneSettings.PAPER_SWITCH)) == 0) {
                // A tone-only recipe contains one transparent placeholder. Never revive muted artwork.
                boolean placeholder = layers.size() == 1 && layers.get(0).opacity == 0;
                if (placeholder || (strength > 0 && layers.size() < FilterDesign.MAX_LAYERS)) {
                    if (placeholder) {
                        layers.clear();
                        if (strength == 0) strength = 80;
                    }
                    Layer tint = FilterDesign.defaultLayer("tint");
                    layers.add(new Layer(tint.type, tint.color, tint.color2, 8 + warmth * 40 / 100,
                            tint.size, tint.angle, tint.speed, signal, signal == null ? 0 : tone.react));
                    notes.add("系统暖色已改用暖色图层");
                } else {
                    notes.add(strength == 0 ? "图层强度为零，已跳过暖色" : "已满 " + FilterDesign.MAX_LAYERS + " 层，未添加暖色图层");
                }
                warmth = 0;
            } else if (warmth > 0 && (channels & ToneSettings.HEAT) == 0 && signal == null) {
                // Preserve the requested value. On a linked switch it controls the trigger threshold.
                notes.add("系统护眼仅支持开关，暖度由系统决定");
            }
            tone = saturation < 0 && warmth == 0 ? null : new SystemTone(saturation, warmth, signal, tone.react);
        }
        for (int i = 0; i < layers.size(); i++) {
            Layer layer = layers.get(i);
            if (layer.signal == null || available.contains(layer.signal)) continue;
            missing.add(layer.signal);
            layers.set(i, new Layer(layer.type, layer.color, layer.color2, layer.opacity, layer.size,
                    layer.angle, layer.speed, null, 0));
        }
        if (!missing.isEmpty()) notes.add(Signal.names(missing) + "不可用，已保留基础效果");
        if (notes.isEmpty()) return new FilterCompatibility(source, "");
        FilterDesign adapted = new FilterDesign(source.title, strength, layers, tone);
        if (source.tone != null && tone == null && !FilterPlan.draws(adapted)) {
            if (source.tone.saturation == 0)
                throw new IOException("悬浮图层无法让全屏变黑白，请在系统色彩校正中选择「灰度」。");
            throw new IOException("本机无法应用这组系统调色，请选择可见图层或前往系统显示设置。");
        }
        return new FilterCompatibility(adapted, String.join("。", notes) + "。");
    }
}
