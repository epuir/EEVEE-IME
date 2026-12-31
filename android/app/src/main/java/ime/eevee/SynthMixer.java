package ime.eevee;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.Arrays;

/** One session on the audio thread. No platform audio I/O or allocations in render(). */
final class SynthMixer {
    static final int POLYPHONY = 16;
    static final int MAX_TABLE = 512;
    private static final float[] SINE = new float[2048];
    static {
        for (int i = 0; i < SINE.length; i++) SINE[i] = (float)Math.sin(2 * Math.PI * i / SINE.length);
    }

    private final int rate;
    private final Voice[] voices = new Voice[POLYPHONY];
    private final int ramp;
    private long sequence;
    private int count;
    private float[] echoes;
    private int echoHead, echoTail;
    private Room room;

    SynthMixer(int sampleRate) {
        if (sampleRate < 8000 || sampleRate > 192000) throw new IllegalArgumentException("sampleRate");
        rate = sampleRate;
        ramp = Math.round(rate * .005f);
    }

    boolean active() { return count > 0 || echoTail > 0 || (room != null && room.tail > 0); }

    void clear() {
        Arrays.fill(voices, null);
        count = echoHead = echoTail = 0;
        sequence = 0;
        if (echoes != null) Arrays.fill(echoes, 0);
        if (room != null) room.clear();
    }

    // Never coerce strings, nulls or booleans into audible parameters.
    private static float bounded(Object raw, float min, float max) {
        if (!(raw instanceof Number)) throw new IllegalArgumentException();
        double value = ((Number)raw).doubleValue();
        if (!Double.isFinite(value)) throw new IllegalArgumentException();
        return (float)Math.max(min, Math.min(max, value));
    }

    private static float param(JSONObject p, String key, float fallback, float min, float max) {
        return p.has(key) ? bounded(p.opt(key), min, max) : fallback;
    }

    private float frequency(JSONObject p, String key, float fallback) {
        return param(p, key, fallback, 20, Math.min(20000, rate * .45f));
    }

    private int duration(JSONObject p) {
        return Math.round(rate * param(p, "duration", .3f, .01f, 8));
    }

    boolean command(JSONObject p) {
        if (p == null || !(p.opt("op") instanceof String)) return false;
        Object raw = p.opt("id");
        if (raw != null && (!(raw instanceof String) || ((String)raw).trim().isEmpty()
                || ((String)raw).length() > 64)) return false;
        String id = (String)raw;
        int slot = -1;
        if (id != null) {
            for (int i = 0; i < voices.length; i++)
                if (voices[i] != null && id.equals(voices[i].id)) { slot = i; break; }
        }
        try {
            switch ((String)p.opt("op")) {
                case "stop":
                    if (id == null) {
                        for (Voice v : voices) if (v != null) v.release();
                    } else if (slot >= 0) voices[slot].release();
                    return true;
                case "set":
                    return slot >= 0 && voices[slot].update(p);
                case "play":
                    // Validate the whole patch before it can steal or restart a voice.
                    Voice next = new Voice(id, p);
                    if (slot < 0) {
                        slot = 0;
                        for (int i = 0; i < voices.length; i++) {
                            if (voices[i] == null) { slot = i; break; }
                            if (voices[i].order < voices[slot].order) slot = i;
                        }
                    }
                    if (voices[slot] == null) count++;
                    else next.splice(voices[slot]);
                    if (next.echo > 0 && echoes == null) echoes = new float[(2 * Math.round(rate * .8f) + 1) * 2];
                    if (next.reverb > 0 && room == null) room = new Room(rate);
                    voices[slot] = next;
                    return true;
                default: return false;
            }
        } catch (IllegalArgumentException rejected) {
            return false;
        }
    }

    private static float[] custom(Object raw) {
        if (!(raw instanceof JSONArray)) throw new IllegalArgumentException();
        JSONArray table = (JSONArray)raw;
        if (table.length() < 2 || table.length() > MAX_TABLE) throw new IllegalArgumentException();
        float[] cycle = new float[table.length()];
        for (int i = 0; i < cycle.length; i++) cycle[i] = bounded(table.opt(i), -1, 1);
        return cycle;
    }

    private static float sample(float[] cycle, double phase) {
        double position = phase * cycle.length;
        int a = (int)position;
        int b = a + 1 == cycle.length ? 0 : a + 1;
        return cycle[a] + (cycle[b] - cycle[a]) * (float)(position - a);
    }

    // Polynomial correction around the discontinuities of a moving saw or pulse.
    private static float edge(float t, float width) {
        if (t < width) {
            float x = t / width - 1;
            return -x * x;
        }
        if (t > 1 - width) {
            float x = (t - 1) / width + 1;
            return x * x;
        }
        return 0;
    }

    private final class Voice {
        final String id, wave;
        final long order;
        final float[] table;
        final int attack, decay, release, delay;
        final float sustain, lowK, highK, echo, reverb;
        int age, gate, leftToRelease = -1, pitchRamp = -1, smoothing, spliceLeft, noise;
        double phase;
        float freq, endFreq, gain, pan, levelL, levelR, targetL, targetR;
        float envelope, releaseStep, low, high, lastL, lastR, carryL, carryR;

        Voice(String key, JSONObject p) {
            id = key;
            Object type = p.has("wave") ? p.opt("wave") : "sine";
            if (!(type instanceof String)) throw new IllegalArgumentException();
            wave = (String)type;
            switch (wave) {
                case "custom": table = custom(p.opt("table")); break;
                case "sine": table = SINE; break;
                case "saw", "triangle", "square", "noise": table = null; break;
                default: throw new IllegalArgumentException();
            }
            freq = frequency(p, "freq", 440);
            endFreq = frequency(p, "endFreq", freq);
            gate = duration(p);
            gain = param(p, "gain", .25f, 0, 1);
            pan = param(p, "pan", 0, -1, 1);
            panTargets();
            levelL = targetL;
            levelR = targetR;
            int minimum = rate / 500; // Keep a 2 ms fade even on instantaneous edges.
            attack = Math.max(minimum, Math.round(rate * param(p, "attack", .01f, 0, 2)));
            decay = Math.max(minimum, Math.round(rate * param(p, "decay", .07f, 0, 2)));
            sustain = param(p, "sustain", .65f, 0, 1);
            release = Math.max(minimum, Math.round(rate * param(p, "release", .13f, 0, 1)));
            float lp = param(p, "lowpass", 12000, 20, 20000);
            float hp = param(p, "highpass", 30, 0, 20000);
            lowK = pole(lp);
            highK = hp == 0 ? 0 : pole(Math.max(20, hp));
            delay = Math.round(rate * param(p, "delay", .15f, .01f, .8f));
            echo = param(p, "echo", 0, 0, 1);
            reverb = param(p, "reverb", 0, 0, 1);
            order = ++sequence;
            noise = (int)order * 0x9e3779b9;
        }

        private float pole(float cutoff) {
            return (float)(1 - Math.exp(-2 * Math.PI * Math.min(cutoff, .45 * rate) / rate));
        }

        private void panTargets() {
            targetL = gain * (float)Math.sqrt((1 - pan) * .5f);
            targetR = gain * (float)Math.sqrt((1 + pan) * .5f);
        }

        void splice(Voice old) {
            carryL = old.lastL;
            carryR = old.lastR;
            spliceLeft = ramp;
        }

        boolean update(JSONObject p) {
            if (leftToRelease >= 0 || !(p.has("freq") || p.has("gain") || p.has("pan")
                    || p.has("duration"))) return false;
            float f = frequency(p, "freq", endFreq);
            float g = param(p, "gain", gain, 0, 1);
            float x = param(p, "pan", pan, -1, 1);
            if (p.has("duration")) gate = duration(p);
            if (p.has("freq")) {
                endFreq = f;
                pitchRamp = ramp;
            }
            gain = g;
            pan = x;
            panTargets();
            smoothing = ramp;
            return true;
        }

        void release() {
            if (leftToRelease >= 0) return;
            leftToRelease = release;
            releaseStep = envelope / release;
        }

        private float oscillator() {
            float t = (float)phase;
            float step = freq / rate;
            float value;
            switch (wave) {
                case "noise":
                    noise ^= noise << 13;
                    noise ^= noise >>> 17;
                    noise ^= noise << 5;
                    value = noise * (1f / 2147483648f);
                    break;
                case "triangle": value = 1 - 4 * Math.abs(t - .5f); break;
                case "saw": value = 2 * t - 1 - edge(t, step); break;
                case "square":
                    value = (t < .5f ? 1 : -1) + edge(t, step) - edge(t < .5f ? t + .5f : t - .5f, step);
                    break;
                default: value = sample(table, phase);
            }
            phase += step;
            if (phase >= 1) phase--;
            return value;
        }

        void tick() {
            if (smoothing > 0) {
                levelL += (targetL - levelL) / smoothing;
                levelR += (targetR - levelR) / smoothing;
                smoothing--;
            }
            // A live pitch control takes over from the initial sweep without resetting phase.
            if (pitchRamp > 0) {
                freq += (endFreq - freq) / pitchRamp;
                pitchRamp--;
            } else if (pitchRamp < 0 && gate > 0) {
                freq += (endFreq - freq) / gate;
            }
            if (leftToRelease >= 0) {
                envelope = Math.max(0, envelope - releaseStep);
                leftToRelease--;
            } else {
                if (age < attack) envelope = (age + 1f) / attack;
                else if (age < attack + decay) envelope = 1 + (sustain - 1) * (age - attack + 1f) / decay;
                else envelope = sustain;
                if (age < attack + decay) age++;
                if (--gate == 0) release();
            }
            low += lowK * (oscillator() - low);
            high += highK * (low - high);
            float s = (low - high) * envelope;
            lastL = s * levelL;
            lastR = s * levelR;
            if (spliceLeft > 0) {
                float w = spliceLeft-- / (float)ramp;
                lastL += w * (carryL - lastL);
                lastR += w * (carryR - lastR);
            }
        }
    }

    private void echo(int after, float l, float r) {
        int target = echoHead + after * 2;
        if (target >= echoes.length) target -= echoes.length;
        echoes[target] += l;
        echoes[target + 1] += r;
        echoTail = Math.max(echoTail, after + 1);
    }

    // Four unequal delay lines and a damped orthogonal feedback matrix.
    private static final class Room {
        final float[] a, b, c, d;
        int i, j, k, m, tail;
        float l, r;

        Room(int rate) {
            a = new float[Math.round(rate * .0297f)];
            b = new float[Math.round(rate * .0371f)];
            c = new float[Math.round(rate * .0411f)];
            d = new float[Math.round(rate * .0537f)];
        }

        void clear() {
            Arrays.fill(a, 0);
            Arrays.fill(b, 0);
            Arrays.fill(c, 0);
            Arrays.fill(d, 0);
            i = j = k = m = tail = 0;
            l = r = 0;
        }

        void tick(float input) {
            float x = a[i], y = b[j], z = c[k], w = d[m];
            l = (x + z) * .35f;
            r = (y + w) * .35f;
            a[i] = input + (x + y + z + w) * .29f;
            b[j] = input + (x - y + z - w) * .29f;
            c[k] = input + (x + y - z - w) * .29f;
            d[m] = input + (x - y - z + w) * .29f;
            if (++i == a.length) i = 0;
            if (++j == b.length) j = 0;
            if (++k == c.length) k = 0;
            if (++m == d.length) m = 0;
            if (--tail == 0) clear();
        }
    }

    void render(float[] stereo, int frames) {
        if (frames < 0 || frames > stereo.length / 2) throw new IllegalArgumentException("frames");
        int index = 0;
        for (int n = 0; n < frames && active(); n++) {
            float l = 0, r = 0, send = 0;
            if (count > 0) {
                for (int i = 0; i < voices.length; i++) {
                    Voice v = voices[i];
                    if (v == null) continue;
                    v.tick();
                    l += v.lastL;
                    r += v.lastR;
                    if (v.echo > 0) {
                        echo(v.delay, v.lastL * v.echo * .60f, v.lastR * v.echo * .60f);
                        echo(v.delay * 2, v.lastL * v.echo * .26f, v.lastR * v.echo * .26f);
                    }
                    if (v.reverb > 0) {
                        send += (v.lastL + v.lastR) * .5f * v.reverb;
                        room.tail = rate;
                    }
                    if (v.leftToRelease == 0) {
                        voices[i] = null;
                        count--;
                    }
                }
            }
            if (echoTail > 0) {
                l += echoes[echoHead];
                r += echoes[echoHead + 1];
                echoes[echoHead] = echoes[echoHead + 1] = 0;
                echoHead += 2;
                if (echoHead == echoes.length) echoHead = 0;
                echoTail--;
            }
            if (room != null && room.tail > 0) {
                room.tick(send);
                l += room.l;
                r += room.r;
            }
            stereo[index++] = limit(l);
            stereo[index++] = limit(r);
        }
        Arrays.fill(stereo, index, frames * 2, 0);
    }

    private static float limit(float s) { return s / (1 + Math.abs(s)); }
}
