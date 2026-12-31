package ime.eevee;

import android.content.Context;
import android.os.CancellationSignal;
import android.os.OperationCanceledException;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.Collections;
import java.util.Map;

/** Offline only. The fixture is a single synthesized test tone, never the user's microphone or files. */
final class StudioMediaChecks {
    static void run(Context context) throws Exception {
        StudioSample sample = wave(context);
        storage(context, sample);
    }

    private static void check(boolean ok, String name) {
        if (!ok) throw new AssertionError("StudioMedia " + name);
    }

    private static StudioSample wave(Context context) throws Exception {
        StudioScore score = StudioScore.parse("""
                {"bpm":120,"beats":2.5,"loop":true,"tracks":[{"pan":-0.6,
                "instrument":{"wave":"sine"},"notes":[{"note":69,"len":2}]}]}
                """);
        Map<String, StudioSample> empty = Collections.emptyMap();
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        int[] progress = {-1};
        StudioFiles.export(out, score, empty, new CancellationSignal(), percent -> {
            check(percent > progress[0] && percent <= 100, "render progress");
            progress[0] = percent;
        });
        byte[] bytes = out.toByteArray();
        int frames = 55125;
        check(progress[0] == 100 && bytes.length == 44 + frames * 4, "one pass without loop padding");
        ByteBuffer wave = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN);
        check(wave.getInt(0) == 0x46464952 && wave.getInt(4) == bytes.length - 8
                && wave.getInt(8) == 0x45564157 && wave.getInt(12) == 0x20746d66
                && wave.getShort(20) == 1 && wave.getShort(22) == 2 && wave.getInt(24) == 44100
                && wave.getInt(28) == 176400 && wave.getShort(32) == 4 && wave.getShort(34) == 16
                && wave.getInt(36) == 0x61746164 && wave.getInt(40) == frames * 4, "stereo PCM16 WAV");
        CancellationSignal cancel = new CancellationSignal();
        out.reset();
        try {
            StudioFiles.export(out, score, empty, cancel, ignored -> cancel.cancel());
            throw new AssertionError("cancelled render completed");
        } catch (OperationCanceledException expected) {
            check(out.size() > 44 && out.size() < bytes.length, "cancellation between blocks");
        }
        StudioScore missing = StudioScore.parse("""
                {"tracks":[{"instrument":{"wave":"sample","sample":"s4"},"notes":[{}]}]}
                """);
        out.reset();
        try {
            StudioFiles.export(out, missing, empty, new CancellationSignal(), p -> {});
            throw new AssertionError("missing sample exported");
        } catch (IOException expected) { check(out.size() == 0, "no incomplete WAV header"); }

        File file = File.createTempFile("studio-test", ".wav", context.getCacheDir());
        try {
            try (FileOutputStream saved = new FileOutputStream(file)) { saved.write(bytes); }
            StudioSample sample;
            try (FileInputStream input = new FileInputStream(file)) {
                sample = StudioInput.decode(input.getFD(), 1, new CancellationSignal());
            }
            check(sample.rate() == 44100 && sample.mono().length == 44100, "bounded WAV import");
            long left = 0, right = 0;
            for (int i = 0; i < sample.mono().length; i++) {
                int l = wave.getShort(44 + i*4), r = wave.getShort(46 + i*4);
                left += Math.abs(l);
                right += Math.abs(r);
                check(Math.abs(sample.mono()[i] - (l+r) / 65536f) < .0001f, "stereo downmix");
            }
            check(left > right && right > 0, "rendered audio and pan");
            return sample;
        } finally { file.delete(); }
    }

    private static void storage(Context context, StudioSample sample) throws Exception {
        String id = CodeBook.create(context, "<html><title>Studio media check</title></html>");
        StudioFiles files = new StudioFiles(context, id);
        try {
            CancellationSignal active = new CancellationSignal();
            for (String unsafe : new String[]{"", "s0", "s9", "s1/../s2", "../s1", "s11"}) {
                try {
                    files.replace(unsafe, sample, active);
                    throw new AssertionError("bad slot accepted");
                } catch (IOException expected) { /* restricted to s1 through s8 */ }
            }
            files.replace("s8", sample, active);
            files.replace("s1", sample, active);
            Map<String, StudioSample> loaded = new StudioFiles(context, id).load();
            StudioSample restored = loaded.get("s8");
            check(loaded.size() == 2 && restored.rate() == sample.rate()
                    && restored.mono().length == sample.mono().length, "private slot reload");
            for (int i = 0; i < restored.mono().length; i++)
                check(Math.abs(restored.mono()[i] - sample.mono()[i]) <= 1f/32768, "PCM16 roundtrip");
            check(new StudioFiles(context, null).load().isEmpty()
                    && new StudioFiles(context, "../" + id).load().isEmpty(), "preview isolation");
            String otherId = CodeBook.create(context, "<html><title>Second studio check</title></html>");
            try {
                StudioFiles other = new StudioFiles(context, otherId);
                check(other.load().isEmpty(), "separate work starts empty");
                StudioSample minute = new StudioSample(8000, new float[8000 * 60]);
                other.replace("s1", minute, active);
                other.replace("s2", minute, active);
                check(StudioFiles.available(other.load(), "s1") == 60, "replace a full slot");
                try {
                    other.replace("s3", sample, active);
                    throw new AssertionError("aggregate budget exceeded");
                } catch (IOException expected) { /* limit applies across slots */ }
            } finally { CodeBook.delete(context, otherId); }
            check(files.load().size() == 2, "deleting another work does not touch these slots");
            CancellationSignal cancelled = new CancellationSignal();
            cancelled.cancel();
            try {
                files.replace("s8", null, cancelled);
                throw new AssertionError("cancelled delete succeeded");
            } catch (OperationCanceledException expected) { /* old clip retained */ }
            files.replace("s1", null, active);
            check(files.load().size() == 1 && files.load().containsKey("s8"), "only selected slot removed");
            CodeBook.delete(context, id);
            check(files.load().isEmpty(), "deleting the work clears its private audio");
            try {
                files.replace("s1", sample, active);
                throw new AssertionError("late save recreated deleted storage");
            } catch (IOException expected) { /* work was deleted */ }
        } finally {
            if (CodeBook.load(context, id) != null) CodeBook.delete(context, id);
            StudioMedia.deleteWork(context, id);
        }
    }
}
