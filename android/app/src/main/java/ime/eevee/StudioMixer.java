package ime.eevee;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Comparator;
import java.util.Map;

/** Single audio-thread owner. Playback and WAV export use the same absolute sample clock. */
final class StudioMixer {
    private static final int POLYPHONY = 64;
    private static final float[] SINE = new float[4096];
    static {
        for (int i = 0; i < SINE.length; i++) SINE[i] = (float)Math.sin(2 * Math.PI * i / SINE.length);
    }

    private final boolean loop;
    private final double framesPerBeat;
    private final int length;
    private final Bus[] buses;
    private final Voice[] events, active = new Voice[POLYPHONY];
    private int position, next, count, history;

    StudioMixer(StudioScore score, int sampleRate, Map<String, StudioSample> samples, boolean allowLoop) {
        if (sampleRate < 8000 || sampleRate > 192000) throw new IllegalArgumentException("采样率超出范围");
        loop = allowLoop && score.loop;
        framesPerBeat = sampleRate * 60.0 / score.bpm;
        length = Math.max(1, (int)Math.round(score.beats * framesPerBeat));
        boolean solo = false;
        for (StudioScore.Track t : score.tracks) solo |= t.solo;
        ArrayList<Voice> notes = new ArrayList<>();
        ArrayList<Bus> tracks = new ArrayList<>();
        for (StudioScore.Track t : score.tracks) {
            if (solo && !t.solo || t.notes.isEmpty()) continue;
            StudioSample source = t.wave.equals("sample") ? t.source(samples) : null;
            if (t.wave.equals("sample") && source == null) continue;
            Bus bus = new Bus(t, sampleRate, source);
            tracks.add(bus);
            history = Math.max(history, bus.history);
            for (StudioScore.Note n : t.notes) {
                int start = (int)Math.round(n.at() * framesPerBeat);
                if (start >= length || n.vel() == 0) continue;
                int off = Math.max(start + 1, (int)Math.round((n.at() + n.len()) * framesPerBeat));
                notes.add(new Voice(bus, n, start, off, sampleRate, notes.size() + 1));
            }
        }
        buses = tracks.toArray(new Bus[0]);
        notes.sort(Comparator.comparingInt(v -> v.start));
        events = notes.toArray(new Voice[0]);
        // Compile voice stealing once, so seeking past a dense chord cannot resurrect its stolen notes.
        for (Voice v : events) {
            expire(v.start);
            if (count == POLYPHONY) {
                active[0].end = v.start;
                System.arraycopy(active, 1, active, 0, --count);
            }
            active[count++] = v;
        }
        count = 0;
    }

    boolean active() { return position < length; }
    long frame() { return position; }
    long lengthFrames() { return length; }

    void control(String trackId, float gain, float pan, boolean mute) {
        if (!Float.isFinite(gain) || !Float.isFinite(pan)) return;
        for (Bus b : buses) {
            if (b.track.id.equals(trackId)) {
                b.control(Math.max(0, Math.min(2, gain)), Math.max(-1, Math.min(1, pan)), mute);
                return;
            }
        }
    }

    void seek(double beat) {
        if (!Double.isFinite(beat)) return;
        int target = (int)Math.round(Math.max(0, Math.min(length, beat * framesPerBeat)));
        if (loop && target == length) target = 0;
        // Rebuild just the short filter/effect history, regardless of the age of held notes.
        reset(Math.max(0, target - history));
        while (next < events.length && events[next].start < position) {
            Voice v = events[next++];
            if (v.end > position) active[count++] = v;
        }
        while (position < target) tick(null, 0);
    }

    private void reset(int at) {
        position = at;
        count = next = 0;
        for (Bus b : buses) b.reset();
    }

    void render(float[] stereo, int frames) {
        if (stereo == null || frames <= 0) return;
        int end = Math.min(frames, stereo.length / 2) * 2;
        int i = 0;
        while (i < end && position < length) {
            tick(stereo, i);
            i += 2;
            if (position == length && loop) reset(0);
        }
        Arrays.fill(stereo, i, end, 0);
    }

    private void expire(int frame) {
        int live = 0;
        for (int i = 0; i < count; i++) {
            if (active[i].end > frame) active[live++] = active[i];
        }
        count = live;
    }

    private void tick(float[] out, int i) {
        while (next < events.length && events[next].start == position) {
            Voice v = events[next++];
            if (v.end > position) active[count++] = v;
        }
        int live = 0;
        for (int j = 0; j < count; j++) {
            Voice v = active[j];
            v.bus.input += v.sample(position - v.start);
            if (position + 1 < v.end) active[live++] = v;
        }
        count = live;
        float left = 0, right = 0;
        for (Bus b : buses) {
            float value = b.process();
            left += value * b.left;
            right += value * b.right;
        }
        if (out != null) {
            out[i] = limit(left);
            out[i + 1] = limit(right);
        }
        position++;
    }

    private static float limit(float x) {
        // Keep normal mix levels linear, soft-limit peaks toward full scale.
        float peak = Math.abs(x);
        if (peak <= .8f) return x;
        return Math.copySign(1 - .04f / (peak - .6f), x);
    }

    private static final class Voice {
        final Bus bus;
        final int start, gate, seed;
        final double step;
        final float velocity, releaseLevel;
        int end;

        Voice(Bus bus, StudioScore.Note note, int start, int off, int rate, int seed) {
            this.bus = bus;
            this.start = start;
            this.seed = seed;
            gate = off - start;
            end = off + bus.release;
            velocity = note.vel();
            releaseLevel = envelope(gate - 1);
            double pitch = note.note() + bus.track.detune / 100;
            if (bus.clip != null) {
                step = bus.clip.rate() * Math.pow(2, (pitch - bus.track.root) / 12) / rate;
                end = Math.min(end, (int)Math.ceil(start + Math.max(0,bus.clipEnd - bus.clipStart) / step));
            } else {
                step = Math.min(.45, 440 * Math.pow(2, (pitch - 69) / 12) / rate);
            }
        }

        private float envelope(int age) {
            if (age < bus.attack) return (age + 1f) / bus.attack;
            if (age < bus.attack + bus.decay)
                return 1 + (bus.track.sustain - 1) * (age - bus.attack + 1f) / bus.decay;
            return bus.track.sustain;
        }

        float sample(int age) {
            float level = age < gate ? envelope(age)
                    : releaseLevel * (1 - (age - gate + 1f) / bus.release);
            return velocity * level * oscillator(age);
        }

        private float oscillator(int age) {
            double phase = age * step;
            if (bus.clip != null) {
                float[] a = bus.clip.mono();
                phase += bus.clipStart;
                int i = (int)phase;
                if (i >= bus.clipEnd) return 0;
                float next = i + 1 < bus.clipEnd ? a[i + 1] : 0;
                float value = a[i] + (next - a[i]) * (float)(phase - i);
                return Float.isFinite(value) ? Math.max(-1, Math.min(1, value)) : 0;
            }
            phase -= (int)phase;
            if (bus.table != null) {
                float[] table = bus.table;
                double at = phase * table.length;
                int i = (int)at;
                int j = i + 1 == table.length ? 0 : i + 1;
                return table[i] + (table[j] - table[i]) * (float)(at - i);
            }
            float t = (float)phase, width = (float)step;
            return switch (bus.track.wave) {
                case "triangle" -> 1 - 4 * Math.abs(t - .5f);
                case "saw" -> 2 * t - 1 - edge(t, width);
                case "square" -> (t < .5f ? 1 : -1) + edge(t, width)
                        - edge(t < .5f ? t + .5f : t - .5f, width);
                default -> noise(age);
            };
        }

        // Stateless noise and phase make each frame independent of render block size or seek order.
        private float noise(int age) {
            int n = age + seed * 0x9e3779b9;
            n = (n ^ (n >>> 16)) * 0x7feb352d;
            n = (n ^ (n >>> 15)) * 0x846ca68b;
            return (n ^ (n >>> 16)) * (1f / 2147483648f);
        }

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
    }

    // Each track has its own send history, before the fader, so mute and pan apply to tails too.
    private static final class Bus {
        final StudioScore.Track track;
        final StudioSample clip;
        final int clipStart, clipEnd;
        final float[] table;
        final int attack, decay, release, history;
        final float lowK, highK;
        final Delay echo;
        final Delay[] room;
        float input, low, high, left, right;

        Bus(StudioScore.Track t, int rate, StudioSample clip) {
            track = t;
            this.clip = clip;
            clipStart = clip == null ? 0 : (int)Math.round(t.offset * clip.rate());
            clipEnd = clip == null ? 0 : t.clipEnd <= 0 ? clip.mono().length :
                    Math.min(clip.mono().length, (int)Math.round(t.clipEnd * clip.rate()));
            table = t.wave.equals("sine") ? SINE : t.wave.equals("custom") ? t.table : null;
            attack = (int)Math.round(t.attack * rate);
            decay = (int)Math.round(t.decay * rate);
            release = (int)Math.round(t.release * rate);
            lowK = pole(t.lowpass, rate);
            highK = pole(t.highpass, rate);
            echo = t.echo == 0 ? null : new Delay(rate, t.delay);
            room = t.reverb == 0 ? null : new Delay[] {
                    new Delay(rate, .0271), new Delay(rate, .0323),
                    new Delay(rate, .0397), new Delay(rate, .0479)
            };
            int filter = lowK == 0 && highK == 0 ? 0 : rate / 5;
            history = filter + Math.max(echo == null ? 0 : echo.data.length, room == null ? 0 : rate);
            control(t.gain, t.pan, t.mute);
        }

        private static float pole(float cutoff, int rate) {
            if (cutoff == 0) return 0;
            return (float)(1 - Math.exp(-2 * Math.PI * Math.max(20, Math.min(cutoff, rate * .45)) / rate));
        }

        void control(float gain, float pan, boolean mute) {
            left = mute ? 0 : gain * (float)Math.sqrt((1 - pan) * .5);
            right = mute ? 0 : gain * (float)Math.sqrt((1 + pan) * .5);
        }

        void reset() {
            input = low = high = 0;
            if (echo != null) echo.reset();
            if (room != null) for (Delay comb : room) comb.reset();
        }

        float process() {
            float dry = input;
            input = 0;
            if (lowK != 0) {
                low += lowK * (dry - low);
                dry = low;
            }
            if (highK != 0) {
                high += highK * (dry - high);
                dry -= high;
            }
            float value = dry;
            if (echo != null) value += echo.tick(dry, 0) * track.echo * .65f;
            if (room != null) {
                float wet = 0;
                for (Delay comb : room) wet += comb.tick(dry, .48f);
                value += wet * track.reverb * .21f;
            }
            return value;
        }
    }

    private static final class Delay {
        final float[] data;
        int head, ready;

        Delay(int rate, double seconds) { data = new float[(int)Math.round(rate * seconds)]; }

        void reset() { head = ready = 0; }

        float tick(float input, float feedback) {
            float value = ready < data.length ? 0 : data[head];
            data[head] = input + feedback * value;
            if (++head == data.length) head = 0;
            if (ready < data.length) ready++;
            return value;
        }
    }
}
