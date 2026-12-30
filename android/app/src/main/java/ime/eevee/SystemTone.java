package ime.eevee;

import java.util.Objects;

/** Requested display targets only. Pairing and user consent never belong to a recipe. */
final class SystemTone {
    final int saturation; // -1 leaves saturation untouched.
    final int warmth; // 0 leaves the system's night display untouched.
    final Signal signal;
    final int react;

    SystemTone(int saturation, int warmth, Signal signal, int react) {
        if (saturation < -1 || saturation > 100 || warmth < 0 || warmth > 100
                || (saturation == -1 && warmth == 0) || react < -100 || react > 100) {
            throw new IllegalArgumentException("请检查系统调色范围");
        }
        if (signal != null && signal.sensitive()) throw new IllegalArgumentException("系统调色不支持该感应");
        this.saturation = saturation;
        this.warmth = warmth;
        this.signal = signal;
        this.react = signal == null ? 0 : react;
    }

    /** Fade toward neutral without turning on a channel the user did not select. */
    SystemTone resolved(float[] values) {
        if (signal == null) return this;
        int sat = saturation, warm = warmth;
        if (react != 0 && signal.valid(values)) {
            // Match the overlay's response direction. Quantize input to avoid writing on tiny changes.
            int level = Math.round(signal.level(values) * 20);
            float fade = Math.abs(react) * (react < 0 ? level : 20 - level) / 2000f;
            if (sat >= 0) sat += Math.round((100 - sat) * fade);
            if (warm > 0) warm -= Math.round((warm - 1) * fade);
        }
        return new SystemTone(sat, warm, null, 0);
    }

    String summary() {
        String text = saturation < 0 ? "" : saturation == 0 ? "灰度" : "饱和度 " + saturation + "%";
        if (warmth > 0) text += (text.isEmpty() ? "" : " · ") + "暖度 " + warmth + "%";
        if (signal != null && react != 0) {
            text += " · " + signal.title + (react < 0 ? "反向 " : "联动 ") + Math.abs(react) + "%";
        }
        return text;
    }

    @Override public boolean equals(Object other) {
        return other instanceof SystemTone tone && saturation == tone.saturation && warmth == tone.warmth
                && signal == tone.signal && react == tone.react;
    }

    @Override public int hashCode() { return Objects.hash(saturation, warmth, signal, react); }
}
