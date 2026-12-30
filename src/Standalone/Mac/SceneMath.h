// Pure scalar functions. Positions are in screen points from the top left.
// Time is measured from Run. No per-frame random state or unbounded work.
#pragma once

static inline double Clamp(double n, double lo, double hi) {
    return n < lo ? lo : (n > hi ? hi : n);
}

static inline double Wrap(double n, double width) {
    return n - __builtin_floor(n / width) * width;
}

static inline double Bounce(double center, double size, double width, double distance) {
    if (width <= size) return width / 2;
    double span = width - size;
    double origin = Clamp(center - size / 2, 0, span);
    double phase = Wrap(origin + distance, 2 * span);
    return size / 2 + (phase > span ? 2 * span - phase : phase);
}

static inline double TickValue(double value, double min, double max, double step) {
    double lower = min + __builtin_floor((Clamp(value, min, max) - min) / step) * step;
    double upper = Clamp(lower + step, min, max);
    return Clamp(value - lower < upper - value ? lower : upper, min, max);
}

static inline double Sample(unsigned seed) {
    seed = (seed ^ (seed >> 16)) * 0x7feb352du;
    seed = (seed ^ (seed >> 15)) * 0x846ca68bu;
    return (seed ^ (seed >> 16)) / 4294967296.0;
}
