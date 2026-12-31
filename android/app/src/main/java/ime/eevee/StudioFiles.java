package ime.eevee;

import android.content.Context;
import android.os.CancellationSignal;
import android.util.AtomicFile;

import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.Map;
import java.util.function.IntConsumer;

/** Private per-work PCM slots. A partial replacement never invalidates the old recording. */
final class StudioFiles {
    static final int MAX_SECONDS = 60, TOTAL_SECONDS = 120, OUTPUT_RATE = 44100;
    private static final int BLOCK = 2048;
    private final Context app;
    private final String workId;
    private File directory;

    StudioFiles(Context context, String id) {
        app = context.getApplicationContext();
        workId = id != null && id.matches("[a-f0-9]{32}") ? id : null;
    }

    static boolean valid(String slot) { return slot != null && slot.matches("s[1-8]"); }

    // getNoBackupFilesDir() can create a directory. Defer it until the first file operation.
    private File directory() {
        if (directory == null) directory = new File(app.getNoBackupFilesDir(), "studio/" + workId);
        return directory;
    }

    private AtomicFile file(String slot) throws IOException {
        if (workId == null || !valid(slot)) throw new IOException();
        return new AtomicFile(new File(directory(), slot + ".pcm"));
    }

    private DataInputStream input(String slot) throws IOException {
        synchronized (StudioFiles.class) {
            return new DataInputStream(file(slot).openRead());
        }
    }

    static double seconds(StudioSample sample) { return (double) sample.mono().length / sample.rate(); }

    static double available(Map<String, StudioSample> samples, String slot) {
        double free = TOTAL_SECONDS;
        for (var entry : samples.entrySet())
            if (!entry.getKey().equals(slot)) free -= seconds(entry.getValue());
        return Math.max(0, Math.min(MAX_SECONDS, free));
    }

    Map<String, StudioSample> load() {
        Map<String, StudioSample> samples = new LinkedHashMap<>();
        if (workId == null || !directory().isDirectory()) return Collections.emptyMap();
        byte[] block = new byte[BLOCK * 2];
        for (int i = 1; i <= 8; i++) {
            if (Thread.currentThread().isInterrupted()) break;
            String slot = "s" + i;
            try (DataInputStream in = input(slot)) {
                int rate = in.readInt(), count = in.readInt();
                if (rate < 8000 || rate > 48000 || count < 1
                        || count > Math.round(available(samples, slot) * rate)) continue;
                float[] data = new float[count];
                for (int at = 0; at < count; at += BLOCK) {
                    int size = Math.min(BLOCK, count - at);
                    in.readFully(block, 0, size * 2);
                    for (int j = 0; j < size; j++)
                        data[at + j] = ((block[j*2] & 255) | (block[j*2+1] << 8)) / 32768f;
                }
                samples.put(slot, new StudioSample(rate, data));
            } catch (IOException unavailable) { /* An absent or damaged slot is local to that slot. */ }
        }
        return Collections.unmodifiableMap(samples);
    }

    // Recheck the on-disk budget in case another window updated this work during a system picker.
    private boolean fits(String slot, StudioSample sample) throws IOException {
        double duration = seconds(sample);
        for (int i = 1; i <= 8; i++) {
            String other = "s" + i;
            if (slot.equals(other)) continue;
            try (DataInputStream in = input(other)) {
                int rate = in.readInt(), count = in.readInt();
                if (rate >= 8000 && rate <= 48000 && count > 0 && count <= MAX_SECONDS * rate)
                    duration += (double)count / rate;
            } catch (java.io.FileNotFoundException | java.io.EOFException empty) { /* no clip */ }
        }
        return duration <= TOTAL_SECONDS + 1e-6;
    }

    // Serialize the commit with CodeBook deletion, including a late recorder/decoder callback.
    void replace(String slot, StudioSample sample, CancellationSignal cancel) throws IOException {
        synchronized (StudioFiles.class) {
            cancel.throwIfCanceled();
            AtomicFile target = file(slot);
            if (CodeBook.load(app, workId) == null) throw new IOException();
            if (sample == null) {
                target.delete();
                if (target.getBaseFile().exists()) throw new IOException();
                return;
            }
            if (sample.rate() < 8000 || sample.rate() > 48000 || sample.mono().length == 0
                    || seconds(sample) > MAX_SECONDS || !fits(slot, sample)) throw new IOException();
            if (!directory().isDirectory() && !directory().mkdirs()) throw new IOException();
            FileOutputStream stream = target.startWrite();
            try {
                DataOutputStream out = new DataOutputStream(stream);
                out.writeInt(sample.rate());
                out.writeInt(sample.mono().length);
                byte[] block = new byte[BLOCK * 2];
                for (int at = 0; at < sample.mono().length; at += BLOCK) {
                    cancel.throwIfCanceled();
                    pcm(out, sample.mono(), at, Math.min(BLOCK, sample.mono().length - at), block);
                }
                cancel.throwIfCanceled();
                target.finishWrite(stream);
            } catch (IOException | RuntimeException error) {
                target.failWrite(stream);
                throw error;
            }
        }
    }

    static synchronized void deleteWork(Context context, String id) {
        StudioFiles files = new StudioFiles(context, id);
        if (files.workId == null || !files.directory().isDirectory()) return;
        File[] children = files.directory().listFiles();
        if (children != null) for (File file : children) file.delete();
        files.directory().delete();
    }

    private static void pcm(OutputStream out, float[] data, int at, int count, byte[] block) throws IOException {
        for (int i = 0; i < count; i++) {
            int value = Math.max(-32768, Math.min(32767, Math.round(data[at+i] * 32768f)));
            block[2*i] = (byte)value;
            block[2*i+1] = (byte)(value >> 8);
        }
        out.write(block, 0, count * 2);
    }

    /** One pass, even for looping arrangements. All sizes in the header are final before writing. */
    static void export(OutputStream out, StudioScore score, Map<String, StudioSample> samples,
                       CancellationSignal cancel, IntConsumer progress) throws IOException {
        cancel.throwIfCanceled();
        if (!score.missing(samples).isEmpty()) throw new IOException();
        StudioMixer mixer = new StudioMixer(score, OUTPUT_RATE, samples, false);
        long frames = mixer.lengthFrames();
        if (frames <= 0 || frames > (Integer.MAX_VALUE - 36) / 4) throw new IOException();
        int size = (int)frames * 4;
        ByteBuffer header = ByteBuffer.allocate(44).order(ByteOrder.LITTLE_ENDIAN);
        header.putInt(0x46464952).putInt(size + 36).putInt(0x45564157).putInt(0x20746d66);
        header.putInt(16).putShort((short)1).putShort((short)2).putInt(OUTPUT_RATE);
        header.putInt(OUTPUT_RATE * 4).putShort((short)4).putShort((short)16).putInt(0x61746164).putInt(size);
        out.write(header.array());
        float[] stereo = new float[BLOCK * 2];
        byte[] block = new byte[BLOCK * 4];
        int percent = -1;
        for (long at = 0; at < frames; at += BLOCK) {
            cancel.throwIfCanceled();
            int count = (int)Math.min(BLOCK, frames - at);
            mixer.render(stereo, count);
            pcm(out, stereo, 0, count * 2, block);
            int next = (int)((at + count) * 100 / frames);
            if (next != percent) progress.accept(percent = next);
        }
    }
}
