package ime.eevee;

import android.util.JsonReader;
import android.util.JsonToken;

import java.io.IOException;
import java.io.StringReader;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.HashSet;
import java.util.Map;

/** Parsed away from the audio thread. All time positions in the score are in beats. */
final class StudioScore {
    static final int MAX_BYTES = 1536 * 1024, MAX_TRACKS = 24, MAX_NOTES = 8192;
    static final int MAX_TABLE = 4096, MAX_PCM = 96000, MAX_SECONDS = 1800;

    final double bpm, beats;
    final boolean loop;
    final Track[] tracks;

    private StudioScore(double bpm, double beats, boolean loop, ArrayList<Track> tracks) {
        this.bpm = bpm;
        this.beats = beats;
        this.loop = loop;
        this.tracks = tracks.toArray(new Track[0]);
    }

    record Note(double at, double len, double note, float vel) {}

    static final class Track {
        String id;
        boolean mute, solo;
        float gain = .7f, pan;
        String wave = "sine", sample = "";
        double offset, clipEnd;
        double root = 60, detune, attack = .005, decay = .08, release = .1, delay = .2;
        float sustain = .75f, lowpass, highpass, echo, reverb;
        float[] table;
        StudioSample inline;
        final ArrayList<Note> notes = new ArrayList<>();

        StudioSample source(Map<String, StudioSample> samples) {
            if (inline != null) return inline;
            StudioSample clip = samples == null ? null : samples.get(sample);
            return clip == null || clip.rate() <= 0 || clip.mono() == null || clip.mono().length == 0
                    ? null : clip;
        }
    }

    String missing(Map<String, StudioSample> samples) {
        for (Track t : tracks) {
            if (t.wave.equals("sample") && t.source(samples) == null) return t.sample;
        }
        return "";
    }

    static StudioScore parse(String json) {
        if (json == null || json.length() > MAX_BYTES || json.getBytes(StandardCharsets.UTF_8).length > MAX_BYTES)
            throw new IllegalArgumentException("工程 JSON 不能超过 1.5 MiB");
        try (JsonReader in = new JsonReader(new StringReader(json))) {
            return new Parser(in).read();
        } catch (IOException | IllegalStateException | NumberFormatException malformed) {
            throw new IllegalArgumentException("工程 JSON 格式有误，请检查轨道和音符");
        }
    }

    // Stream large PCM arrays straight into floats. Even unrecognized metadata must obey the depth cap.
    private static final class Parser {
        final JsonReader in;
        int notes, pcm;

        Parser(JsonReader in) { this.in = in; }

        StudioScore read() throws IOException {
            double bpm = 120, beats = 16;
            boolean loop = false;
            ArrayList<Track> tracks = new ArrayList<>();
            HashSet<String> ids = new HashSet<>(), fields = new HashSet<>();
            in.beginObject();
            while (in.hasNext()) {
                switch (key(fields)) {
                    case "bpm" -> bpm = number("bpm", 20, 400);
                    case "beats" -> beats = number("beats", .001, 12000);
                    case "loop" -> loop = in.nextBoolean();
                    case "tracks" -> {
                        in.beginArray();
                        while (in.hasNext()) {
                            if (tracks.size() == MAX_TRACKS) throw new IllegalArgumentException("工程最多 24 轨");
                            Track t = track(tracks.size() + 1);
                            if (!ids.add(t.id)) throw new IllegalArgumentException("轨道 id 重复");
                            tracks.add(t);
                        }
                        in.endArray();
                    }
                    default -> skip(1);
                }
            }
            in.endObject();
            if (in.peek() != JsonToken.END_DOCUMENT || !fields.contains("tracks"))
                throw new IllegalArgumentException("请提供含 tracks 数组的工程");
            if (beats * 60 > MAX_SECONDS * bpm) throw new IllegalArgumentException("工程不能超过 30 分钟");
            return new StudioScore(bpm, beats, loop, tracks);
        }

        Track track(int index) throws IOException {
            Track t = new Track();
            t.id = "t" + index;
            HashSet<String> fields = new HashSet<>();
            in.beginObject();
            while (in.hasNext()) {
                switch (key(fields)) {
                    case "id" -> t.id = identifier(false);
                    case "gain" -> t.gain = (float)number("gain", 0, 2);
                    case "pan" -> t.pan = (float)number("pan", -1, 1);
                    case "mute" -> t.mute = in.nextBoolean();
                    case "solo" -> t.solo = in.nextBoolean();
                    case "instrument" -> instrument(t);
                    case "notes" -> {
                        in.beginArray();
                        while (in.hasNext()) {
                            if (++notes > MAX_NOTES) throw new IllegalArgumentException("工程最多 8192 个音符");
                            t.notes.add(note());
                        }
                        in.endArray();
                    }
                    default -> skip(3);
                }
            }
            in.endObject();
            return t;
        }

        Note note() throws IOException {
            double at = 0, len = 1, note = 60;
            float vel = .8f;
            HashSet<String> fields = new HashSet<>();
            in.beginObject();
            while (in.hasNext()) {
                switch (key(fields)) {
                    case "at" -> at = number("at", 0, 12000);
                    case "len" -> len = number("len", .000001, 12000);
                    case "note" -> note = number("note", 0, 127);
                    case "vel" -> vel = (float)number("vel", 0, 1);
                    default -> skip(5);
                }
            }
            in.endObject();
            return new Note(at, len, note, vel);
        }

        void instrument(Track t) throws IOException {
            int rate = 24000;
            float[] data = null;
            HashSet<String> fields = new HashSet<>();
            in.beginObject();
            while (in.hasNext()) {
                String key = key(fields);
                switch (key) {
                    case "wave" -> t.wave = identifier(false);
                    case "offset" -> t.offset = number(key, 0, 60);
                    case "clipEnd" -> t.clipEnd = number(key, 0, 60);
                    case "root" -> t.root = number(key, 0, 127);
                    case "detune" -> t.detune = number(key, -1200, 1200);
                    case "attack" -> t.attack = number(key, 0, 10);
                    case "decay" -> t.decay = number(key, 0, 10);
                    case "sustain" -> t.sustain = (float)number(key, 0, 1);
                    case "release" -> t.release = number(key, 0, 10);
                    case "lowpass" -> t.lowpass = (float)number(key, 0, 20000);
                    case "highpass" -> t.highpass = (float)number(key, 0, 20000);
                    case "echo" -> t.echo = (float)number(key, 0, 1);
                    case "delay" -> t.delay = number(key, .01, 1);
                    case "reverb" -> t.reverb = (float)number(key, 0, 1);
                    case "sample" -> t.sample = identifier(true);
                    case "rate" -> {
                        double hz = number(key, 8000, 48000);
                        if (hz != (int)hz) throw new IllegalArgumentException("采样率必须为整数");
                        rate = (int)hz;
                    }
                    case "pcm" -> {
                        data = values(key, MAX_PCM - pcm);
                        if (data != null) pcm += data.length;
                    }
                    case "table" -> t.table = values(key, MAX_TABLE);
                    default -> skip(4);
                }
            }
            in.endObject();
            switch (t.wave) {
                case "sample" -> {
                    if (data != null) t.inline = new StudioSample(rate, data);
                    else if (t.sample.isEmpty()) throw new IllegalArgumentException("采样音色需要 sample 或 pcm");
                }
                case "custom" -> {
                    if (t.table == null || t.table.length < 2)
                        throw new IllegalArgumentException("自定义音色需要至少 2 点的 table");
                }
                case "sine", "triangle", "saw", "square", "noise" -> {}
                default -> throw new IllegalArgumentException("未知的波形 wave");
            }
        }

        float[] values(String key, int max) throws IOException {
            if (in.peek() == JsonToken.NULL) {
                in.nextNull();
                return null;
            }
            float[] data = new float[Math.min(256, max)];
            int n = 0;
            in.beginArray();
            while (in.hasNext()) {
                if (n == max) throw new IllegalArgumentException(key.equals("pcm")
                        ? "工程内联 PCM 总计最多 96000 点" : "每个波表最多 4096 点");
                if (n == data.length) data = Arrays.copyOf(data, Math.min(max, 2 * n));
                data[n++] = (float)number(key, -1, 1);
            }
            in.endArray();
            return n == 0 ? null : Arrays.copyOf(data, n);
        }

        String key(HashSet<String> fields) throws IOException {
            String key = in.nextName();
            if (fields.size() >= 64 || !fields.add(key))
                throw new IllegalArgumentException("工程字段过多或重复");
            return key;
        }

        String identifier(boolean optional) throws IOException {
            if (optional && in.peek() == JsonToken.NULL) {
                in.nextNull();
                return "";
            }
            if (in.peek() == JsonToken.STRING) {
                String id = in.nextString();
                if (optional && id.isEmpty()) return "";
                if (!id.trim().isEmpty() && id.length() <= 64) return id;
            }
            throw new IllegalArgumentException("请使用 1 至 64 个字符的标识符");
        }

        double number(String key, double min, double max) throws IOException {
            if (in.peek() == JsonToken.NUMBER) {
                double value = in.nextDouble();
                if (value >= min && value <= max) return value;
            }
            throw new IllegalArgumentException(key + " 需要 " + min + " 到 " + max + " 之间的数字");
        }

        void skip(int depth) throws IOException {
            if (depth > 16) throw new IllegalArgumentException("工程 JSON 嵌套过深");
            switch (in.peek()) {
                case BEGIN_ARRAY -> {
                    in.beginArray();
                    while (in.hasNext()) skip(depth + 1);
                    in.endArray();
                }
                case BEGIN_OBJECT -> {
                    in.beginObject();
                    while (in.hasNext()) {
                        in.nextName();
                        skip(depth + 1);
                    }
                    in.endObject();
                }
                default -> in.skipValue();
            }
        }
    }
}
