package ime.eevee;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.Arrays;

/** Deterministic offline PCM checks. Never open the speaker or microphone. */
final class SynthMixerChecks {
    private static final int RATE = 16000;

    static void run() throws Exception {
        oscillators();
        envelopes();
        modulation();
        effects();
        limits();
    }

    private static void check(boolean ok, String what) {
        if (!ok) throw new AssertionError("SynthMixer " + what);
    }

    private static JSONObject play() throws Exception {
        return new JSONObject().put("op", "play").put("attack", .004).put("sustain", 1)
                .put("duration", .10).put("release", .02);
    }

    private static float[] render(SynthMixer m, int frames) {
        float[] out = new float[frames * 2];
        Arrays.fill(out, Float.NaN);
        m.render(out, frames);
        for (float value : out) check(Float.isFinite(value) && Math.abs(value) <= 1, "bounded stereo samples");
        return out;
    }

    private static double energy(float[] pair, int side) {
        double sum = 0;
        for (int i = side; i < pair.length; i += 2) sum += pair[i] * pair[i];
        return sum;
    }

    private static int crossings(float[] pair, int side) {
        int n = 0;
        for (int i = 2 + side; i < pair.length; i += 2) if (pair[i - 2] <= 0 && pair[i] > 0) n++;
        return n;
    }

    private static void oscillators() throws Exception {
        SynthMixer m = new SynthMixer(RATE);
        for (String wave : new String[]{"sine", "triangle", "square", "saw", "noise", "custom"}) {
            JSONObject p = play().put("wave", wave);
            if (wave.equals("custom")) p.put("table", new JSONArray().put(0).put(.25).put(-1));
            m.clear();
            check(m.command(p), wave);
            float[] a = render(m, 2200);
            check(energy(a, 0) > .01 && energy(a, 1) == energy(a, 0) && !m.active(), wave + " centered");
            m.clear();
            check(m.command(p), "restart");
            float[] start = render(m, 313), end = render(m, 1887);
            check(Arrays.equals(start, Arrays.copyOf(a, start.length))
                    && Arrays.equals(end, Arrays.copyOfRange(a, start.length, a.length)), "block independence");
        }
        m.command(play().put("wave", "custom").put("table", new JSONArray().put(0).put(0)));
        check(energy(render(m, 2200), 0) == 0, "custom table controls the waveform");
        m.command(play().put("freq", 100).put("endFreq", 1800));
        int first = crossings(render(m, 800), 0), last = crossings(render(m, 800), 0);
        check(first > 5 && last > first * 2, "pitch sweep");
    }

    private static void envelopes() throws Exception {
        SynthMixer m = new SynthMixer(RATE);
        JSONObject p = play().put("id", "voice").put("attack", .02).put("decay", .02)
                .put("sustain", .15).put("freq", 500);
        m.command(p);
        double start = energy(render(m, 64), 0);
        render(m, 192);
        double peak = energy(render(m, 64), 0);
        render(m, 320);
        double sustain = energy(render(m, 64), 0);
        check(peak > start * 5 && peak > sustain * 5 && sustain > 0, "attack decay sustain");
        check(m.command(new JSONObject().put("op", "stop").put("id", "voice")), "note off");
        float[] finish = render(m, 319);
        check(m.active() && energy(finish, 0) > 0, "release holds");
        render(m, 1);
        check(!m.active(), "release ended");
        check(m.command(p), "play again");
        render(m, 1599);
        check(m.command(new JSONObject().put("op", "set").put("id", "voice").put("duration", .05)), "extend");
        render(m, 1119);
        check(m.active(), "extended");
        render(m, 1);
        check(!m.active(), "extension timed out");
    }

    private static void modulation() throws Exception {
        SynthMixer m = new SynthMixer(RATE);
        JSONObject p = play().put("pan", -1).put("id", "hand").put("freq", 240);
        m.command(p);
        float[] left = render(m, 400);
        check(energy(left, 0) > 1 && energy(left, 1) == 0, "left");
        JSONObject set = new JSONObject().put("op", "set").put("id", "hand").put("freq", 880).put("pan", 1);
        check(m.command(set), "set");
        float[] turn = render(m, 100);
        check(energy(turn, 0) > 0 && energy(turn, 1) > 0, "smooth pan");
        float[] right = render(m, 400);
        check(energy(right, 0) == 0 && energy(right, 1) > 1, "right");
        check(Math.abs(crossings(right, 1) - 22) <= 1, "pitch updated");
        check(m.command(set.put("gain", 0)), "silent control");
        render(m, 100);
        check(energy(render(m, 64), 1) == 0, "silent");
        m.command(p);
        render(m, 100);
        m.command(p.put("duration", .01));
        render(m, 480);
        check(!m.active(), "same id replaces rather than layers");
    }

    private static void effects() throws Exception {
        SynthMixer m = new SynthMixer(RATE);
        m.command(play().put("freq", 4000));
        double dry = energy(render(m, 2000), 0);
        m.command(play().put("freq", 4000).put("lowpass", 200));
        check(energy(render(m, 2000), 0) < dry * .1, "lowpass");
        m.command(play().put("freq", 150).put("highpass", 2000));
        check(energy(render(m, 2000), 0) < dry * .1, "highpass");
        for (String effect : new String[]{"echo", "reverb"}) {
            m.command(play().put("duration", .01).put("release", .005).put("delay", .1).put(effect, 1));
            render(m, 256);
            check(m.active(), "tail remains");
            check(energy(render(m, RATE * 2), 0) > .01 && !m.active(), effect + " tail");
        }
        m.command(play().put("echo", 1).put("reverb", 1).put("delay", .8));
        render(m, 650);
        m.clear();
        m.command(play().put("gain", 0).put("echo", 1).put("reverb", 1).put("delay", .8));
        check(energy(render(m, RATE * 2), 0) == 0 && !m.active(), "clear discards pending effects");
    }

    private static void limits() throws Exception {
        SynthMixer m = new SynthMixer(RATE);
        check(!m.command(null) && !m.command(new JSONObject()) && !m.command(play().put("wave", "bogus"))
                && !m.command(play().put("id", " ")) && !m.command(play().put("wave", "custom"))
                && !m.command(play().put("gain", "nan")) && !m.active(), "invalid shape");
        JSONArray huge = new JSONArray();
        for (int i = 0; i < SynthMixer.MAX_TABLE; i++) huge.put(i % 2);
        check(m.command(play().put("wave", "custom").put("table", huge)), "long wavetable");
        m.clear();
        huge.put(0);
        check(!m.command(play().put("wave", "custom").put("table", huge)), "table limit");
        for (int i = 0; i <= SynthMixer.POLYPHONY; i++)
            check(m.command(play().put("id", "p" + i).put("gain", 1e90)), "stack");
        JSONObject edit = new JSONObject().put("op", "set").put("freq", 330);
        check(!m.command(edit.put("id", "p0")) && m.command(edit.put("id", "p1")), "oldest stolen");
        check(energy(render(m, 200), 0) > 1, "polyphony");
        check(m.command(new JSONObject().put("op", "stop")), "stop all");
        render(m, 320);
        check(!m.active(), "stopped");
        m.command(play().put("duration", 1e90).put("release", 1e90).put("freq", -1e90));
        render(m, 9 * RATE);
        check(!m.active(), "hard timeout");
        for (int rate : new int[]{8000, 44100, 48000, 96000, 192000}) {
            SynthMixer other = new SynthMixer(rate);
            other.command(play().put("freq", 500));
            check(Math.abs(crossings(render(other, rate / 10), 0) - 50) <= 1, "sample rate " + rate);
            other.clear();
            other.command(play().put("freq", 15000));
            double expected = Math.min(rate * .45, 15000) / 10;
            check(Math.abs(crossings(render(other, rate / 10), 0) - expected) <= 1, "upper range " + rate);
        }
    }
}
