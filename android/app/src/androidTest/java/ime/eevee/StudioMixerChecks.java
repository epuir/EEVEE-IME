package ime.eevee;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.Arrays;
import java.util.Collections;
import java.util.Map;

/** Offline signal fixtures. No microphone, speaker or user files are involved. */
final class StudioMixerChecks {
    private static final int RATE = 16000, BEAT = RATE / 2;
    private static final Map<String, StudioSample> EMPTY = Collections.emptyMap();

    static void run() throws Exception {
        timeline();
        synthesis();
        samples();
        faders();
        effects();
        limits();
    }

    private static void check(boolean ok, String what) {
        if (!ok) throw new AssertionError("StudioMixer " + what);
    }

    private static JSONObject patch(String wave) throws Exception {
        return new JSONObject().put("wave", wave).put("attack", 0).put("decay", 0)
                .put("sustain", 1).put("release", 0);
    }

    private static JSONObject note(double at, double len, double pitch) throws Exception {
        return new JSONObject().put("at", at).put("len", len).put("note", pitch).put("vel", 1);
    }

    private static JSONObject track(String id, JSONObject patch, JSONObject... notes) throws Exception {
        JSONArray list = new JSONArray();
        for (JSONObject n : notes) list.put(n);
        return new JSONObject().put("id", id).put("instrument", patch).put("notes", list);
    }

    private static JSONObject song(JSONObject... tracks) throws Exception {
        JSONArray list = new JSONArray();
        for (JSONObject t : tracks) list.put(t);
        return new JSONObject().put("bpm", 120).put("beats", 4).put("tracks", list);
    }

    private static StudioMixer mixer(JSONObject project) {
        return new StudioMixer(StudioScore.parse(project.toString()), RATE, EMPTY, true);
    }

    private static float[] render(StudioMixer m, int frames) {
        float[] out = new float[2 * frames];
        Arrays.fill(out, Float.NaN);
        m.render(out, frames);
        for (float v : out) check(Float.isFinite(v) && Math.abs(v) <= 1, "bounded PCM");
        return out;
    }

    private static double energy(float[] out, int channel) {
        double sum = 0;
        for (int i = channel; i < out.length; i += 2) sum += out[i] * out[i];
        return sum;
    }

    private static void timeline() throws Exception {
        JSONObject instrument = patch("custom").put("table", new JSONArray().put(.4).put(.4));
        JSONObject t = track("tick", instrument, note(.5, .05, 67), note(.125, .25, 55));
        JSONObject project = song(t).put("beats", 1).put("loop", true);
        StudioMixer m = mixer(project);
        check(m.active() && m.frame() == 0 && m.lengthFrames() == BEAT, "loop length");
        float[] out = render(m, BEAT * 2 + 19);
        check(m.active() && m.frame() == 19, "loop cursor");
        for (int i = 0; i < BEAT; i++) {
            boolean sound = (i >= 1000 && i < 3000) || (i >= 4000 && i < 4400);
            check((out[2*i] != 0) == sound, "exact note bounds");
            check(out[2*i] == out[2*(BEAT+i)], "loop repeat");
        }
        m = new StudioMixer(StudioScore.parse(project.toString()), RATE, EMPTY, false);
        check(Arrays.equals(render(m, BEAT), Arrays.copyOf(out, BEAT * 2)), "export one pass");
        check(!m.active() && m.frame() == BEAT && energy(render(m, 40), 0) == 0, "end is silent");
        m.seek(.125);
        check(m.frame() == 1000 && render(m, 1)[0] != 0, "seek from end");
        float[] scratch = {7, 7, 7, 7};
        m.render(scratch, 1);
        check(scratch[0] != 7 && scratch[2] == 7, "bounded write");
        project.put("bpm", 137).put("beats", 113.25);
        check(mixer(project).lengthFrames() == Math.round(113.25 * 60 * RATE / 137), "fractional beat clock");
    }

    private static void synthesis() throws Exception {
        for (String wave : new String[]{"sine", "triangle", "saw", "square", "custom", "noise"}) {
            JSONObject p = patch(wave);
            if (wave.equals("custom")) p.put("table", new JSONArray().put(-.5).put(.8).put(-.2));
            StudioMixer m = mixer(song(track("a", p, note(0, 3, 71), note(.25, 1, 43))));
            float[] all = render(m, BEAT * 2);
            check(energy(all, 0) > 1 && energy(all, 0) == energy(all, 1), wave + " center");
            m.seek(0);
            render(m, 317);
            check(Arrays.equals(render(m, 257), Arrays.copyOfRange(all, 634, 1148)), "block independence");
            m.seek(.75);
            check(Arrays.equals(render(m, 451), Arrays.copyOfRange(all, 12000, 12902)), "seek sustained chord");
        }
        JSONObject p = patch("custom").put("table", new JSONArray().put(.5).put(.5))
                .put("attack", .01).put("decay", .01).put("sustain", .5).put("release", .01);
        StudioMixer m = mixer(song(track("adsr", p, note(0, .1, 59))));
        float[] a = render(m, 1000);
        check(a[0] < a[318] / 100 && a[638] == a[318] * .5f && a[638] == a[1598], "attack decay sustain");
        check(a[1600] > a[1800] && a[1800] > 0 && a[1918] == 0 && a[1920] == 0, "release");

        JSONObject pitch = patch("sine").put("detune", 1200);
        StudioScore score = StudioScore.parse(song(track("pitch", pitch, note(0, 1, 57))).toString());
        for (int rate : new int[]{44100, 48000}) {
            float[] pcm = render(new StudioMixer(score, rate, EMPTY, false), rate / 10);
            int rising = 0;
            for (int i = 2; i < pcm.length; i += 2) if (pcm[i-2] <= 0 && pcm[i] > 0) rising++;
            check(rising == 44, "detune and playback/export pitch");
        }
    }

    private static void samples() throws Exception {
        JSONObject p = patch("sample").put("sample", "s2").put("root", 57);
        JSONObject t = track("clip", p, note(0, 1, 69)).put("pan", -1).put("gain", 1);
        StudioScore score = StudioScore.parse(song(t).toString());
        check(score.missing(EMPTY).equals("s2"), "missing slot id");
        check(energy(render(new StudioMixer(score, RATE, EMPTY, true), BEAT), 0) == 0, "missing is silent");
        JSONObject live = track("other", patch("sine"), note(0, .5, 54)).put("pan", 1);
        float[] mix = render(mixer(song(t, live)), 500);
        check(energy(mix, 0) == 0 && energy(mix, 1) > 1, "missing sample only silences its own track");
        float[] source = {0, .2f, .4f, .1f, -.3f, 0};
        Map<String, StudioSample> slots = Collections.singletonMap("s2", new StudioSample(8000, source));
        check(score.missing(slots).isEmpty(), "resolved slot");
        StudioMixer m = new StudioMixer(score, RATE, slots, true);
        float[] out = render(m, 10);
        for (int i = 0; i < source.length; i++) check(out[i * 2] == source[i], "pitch and source rate");
        check(out[12] == 0 && out[14] == 0 && energy(out, 1) == 0, "one shot");
        p.put("offset", 2./8000).put("clipEnd", 4./8000);
        float[] slice = render(new StudioMixer(StudioScore.parse(song(t).toString()), RATE, slots, false), 4);
        check(slice[0] == .4f && slice[2] == .1f && slice[4] == 0, "sample trimming in source time");
        p.remove("offset");
        p.remove("clipEnd");
        p.remove("sample");
        p.put("pcm", new JSONArray(source)).put("rate", 8000).put("root", 69);
        m = mixer(song(t));
        out = render(m, 20);
        check(out[2] == .1f && out[4] == .2f && out[8] == .4f, "inline PCM interpolation");
        m.seek(3.0 / BEAT);
        check(render(m, 1)[0] == out[6], "sample cursor");
    }

    private static void faders() throws Exception {
        JSONObject p = patch("custom").put("table", new JSONArray().put(.5).put(.5));
        JSONObject a = track("a", p, note(0, 2, 58)).put("pan", -1).put("gain", 1);
        JSONObject b = track("b", p, note(0, 2, 64)).put("pan", 1).put("gain", .5);
        StudioMixer m = mixer(song(a, b));
        check(Arrays.equals(render(m, 1), new float[]{.5f, .25f}), "two tracks");
        m.control("b", 1, 0, true);
        m.control("a", .125f, 1, false);
        check(Arrays.equals(render(m, 1), new float[]{0, .0625f}), "live mute gain and pan");
        m.control("a", 0, 0, false);
        check(energy(render(m, 100), 1) == 0, "zero fader");
        m = mixer(song(a.put("solo", true), b));
        check(Arrays.equals(render(m, 1), new float[]{.5f, 0}), "solo");
        m = mixer(song(a.put("mute", true), b.put("solo", true)));
        check(Arrays.equals(render(m, 1), new float[]{0, .25f}), "multi solo and mute");
    }

    private static void effects() throws Exception {
        JSONObject p = patch("sine");
        JSONObject project = song(track("fx", p, note(0, .02, 69)));
        double dry = energy(render(mixer(project), 160), 0);
        p.put("lowpass", 40);
        check(energy(render(mixer(project), 160), 0) < dry * .1, "lowpass");
        p.put("lowpass", 0).put("highpass", 4000);
        check(energy(render(mixer(project), 160), 0) < dry * .1, "highpass");
        p.put("highpass", 0).put("echo", 1).put("delay", .1);
        StudioMixer m = mixer(project);
        render(m, 1600);
        float[] tail = render(m, 160);
        check(energy(tail, 0) > .1 && energy(tail, 0) < dry, "delay tail");
        m.seek(.2);
        check(Arrays.equals(tail, render(m, 160)), "seek into echo");
        p.put("echo", 0).put("reverb", 1);
        m = mixer(project.put("loop", true).put("beats", .5));
        float[] first = render(m, 4000);
        check(energy(Arrays.copyOfRange(first, 500, first.length), 0) > .1, "room tail");
        check(Arrays.equals(first, render(m, 4000)), "loop clears room");
    }

    private static void reject(String json) {
        try {
            StudioScore.parse(json);
            throw new AssertionError("StudioMixer invalid score accepted");
        } catch (IllegalArgumentException expected) { /* whole score rejected */ }
    }

    private static void limits() throws Exception {
        reject("{\"tracks\":[],\"bpm\":\"120\"}");
        reject("{\"tracks\":[],\"loop\":true,\"loop\":false}");
        reject(song().put("beats", 3601).toString());
        reject(song(track("x", patch("saw")), track("x", patch("sine"))).toString());
        reject(song(track("t", patch("custom"))).toString());
        reject(song(track("t", patch("sample").put("pcm", new JSONArray().put(1.1)))).toString());
        reject(song(track("t", patch("sample").put("pcm", new JSONArray().put(0)).put("rate", 8000.5))).toString());
        JSONObject unused = patch("triangle").put("sample", "").put("table", new JSONArray()).put("pcm", JSONObject.NULL);
        JSONArray channels = new JSONArray();
        for (int i = 0; i < StudioScore.MAX_TRACKS; i++) channels.put(track("id" + i, unused));
        JSONObject many = song().put("tracks", channels);
        check(mixer(many).active(), "unused instrument settings");
        channels.put(track("overflow", unused));
        reject(many.toString());
        char[] label = new char[StudioScore.MAX_BYTES / 3];
        Arrays.fill(label, '音');
        reject("{\"tracks\":[],\"name\":\"" + new String(label) + "\"}");
        StringBuilder nesting = new StringBuilder("{\"tracks\":[],\"extra\":");
        for (int i = 0; i < 4000; i++) nesting.append('[');
        for (int i = 0; i < 4000; i++) nesting.append(']');
        reject(nesting.append('}').toString());

        JSONArray table = new JSONArray(), notes = new JSONArray();
        for (int i = 0; i < StudioScore.MAX_TABLE; i++) table.put(i % 2);
        JSONObject t = track("full", patch("custom").put("table", table)).put("notes", notes);
        JSONObject full = song(t).put("beats", 3600);
        JSONObject same = note(0, 3600, 65);
        for (int i = 0; i < StudioScore.MAX_NOTES; i++) notes.put(same);
        StudioMixer m = mixer(full);
        m.seek(3599);
        check(m.lengthFrames() == RATE * 1800 && energy(render(m, 100), 0) > 1, "dense seek and limiting");
        notes.put(same);
        reject(full.toString());
    }
}
