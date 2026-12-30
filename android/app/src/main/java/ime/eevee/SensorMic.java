package ime.eevee;

import android.Manifest;
import android.content.Context;
import android.content.pm.PackageManager;
import android.media.AudioFormat;
import android.media.AudioManager;
import android.media.AudioRecord;
import android.media.AudioRecordingConfiguration;
import android.media.MediaRecorder;
import android.os.Build;
import android.os.Handler;
import android.os.SystemClock;

import java.util.Arrays;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.function.Consumer;

/** Optional foreground sound meter. Only four rounded levels leave this worker; PCM is never retained. */
final class SensorMic {
    static final int RATE = 16000;
    static final int FRAME = RATE / 20;
    private static final ExecutorService AUDIO = Executors.newSingleThreadExecutor();
    private static Object owner; // main thread only, never retain the view's callback here
    private final Object token = new Object();
    private final Context app;
    private final Handler main;
    private final Consumer<float[]> sink;
    private volatile boolean stopped;
    private final AtomicBoolean pending = new AtomicBoolean();

    SensorMic(Context app, Handler main, Consumer<float[]> sink) {
        this.app = app;
        this.main = main;
        this.sink = sink;
    }

    void start() {
        if (owner != null) {
            main.post(() -> { if (!stopped) sink.accept(new float[0]); });
            return;
        }
        owner = token;
        AUDIO.execute(this::measure);
    }

    void stop() {
        stopped = true;
        if (owner == token) owner = null;
    }

    private void measure() {
        AudioRecord recorder = null;
        short[] frame = new short[FRAME];
        try {
            if (stopped || app.checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) return;
            AudioManager audio = app.getSystemService(AudioManager.class);
            if (audio == null || !audio.getActiveRecordingConfigurations().isEmpty()) return;
            int channel = AudioFormat.CHANNEL_IN_MONO, format = AudioFormat.ENCODING_PCM_16BIT;
            int min = AudioRecord.getMinBufferSize(RATE, channel, format);
            if (min <= 0 || stopped) return;
            recorder = new AudioRecord(MediaRecorder.AudioSource.MIC, RATE, channel, format, Math.max(2 * min, FRAME * 8));
            if (recorder.getState() != AudioRecord.STATE_INITIALIZED || stopped) return;
            recorder.startRecording();
            if (recorder.getRecordingState() != AudioRecord.RECORDSTATE_RECORDING) return;
            Bands bands = new Bands();
            int count = 0;
            long last = SystemClock.elapsedRealtime();
            while (!stopped) {
                int n = recorder.read(frame, count, FRAME - count, AudioRecord.READ_NON_BLOCKING);
                if (n < 0) break;
                if (n == 0) {
                    if (SystemClock.elapsedRealtime() - last > 2000) break;
                    SystemClock.sleep(10);
                    continue;
                }
                last = SystemClock.elapsedRealtime();
                count += n;
                if (count < FRAME) continue;
                count = 0;
                if (Build.VERSION.SDK_INT >= 29) {
                    AudioRecordingConfiguration config = recorder.getActiveRecordingConfiguration();
                    if (config != null && config.isClientSilenced()) break;
                }
                float[] levels = bands.analyze(frame);
                Arrays.fill(frame, (short) 0);
                if (pending.compareAndSet(false, true)) main.post(() -> {
                    pending.set(false);
                    if (!stopped) sink.accept(levels);
                });
            }
        } catch (RuntimeException unavailable) {
            // Revocation, an occupied microphone or an unsupported input all end this subscription.
        } finally {
            Arrays.fill(frame, (short) 0);
            if (recorder != null) {
                try { recorder.release(); } catch (RuntimeException ignored) {}
            }
            main.post(() -> {
                if (stopped) return;
                stop();
                sink.accept(new float[0]);
            });
        }
    }

    /** 50 ms RMS meters split near 250 Hz and 2 kHz by second-order Butterworth sections. */
    static final class Bands {
        private final Filter bass = new Filter(250, false);
        private final Filter upper = new Filter(250, true);
        private final Filter middle = new Filter(2000, false);
        private final Filter treble = new Filter(2000, true);

        float[] analyze(short[] frame) {
            double total = 0, low = 0, mid = 0, high = 0, mean = 0;
            for (short sample : frame) mean += sample;
            mean /= frame.length;
            for (short sample : frame) {
                double v = sample - mean;
                double l = bass.filter(v), m = middle.filter(upper.filter(v)), h = treble.filter(v);
                total += v * v;
                low += l * l;
                mid += m * m;
                high += h * h;
            }
            return new float[]{level(total), level(low), level(mid), level(high)};
        }

        private static float level(double energy) {
            double rms = Math.sqrt(energy / FRAME);
            return Math.min(1f, Math.round(40 * Math.log10(1 + rms / 64)) / 100f);
        }
    }

    private static final class Filter {
        private final double gain, sign, a1, a2;
        private double p, q;

        Filter(int hz, boolean high) {
            double k = Math.tan(Math.PI * hz / RATE);
            double norm = 1 / (1 + Math.sqrt(2) * k + k * k);
            gain = (high ? 1 : k * k) * norm;
            sign = high ? -2 : 2;
            a1 = 2 * (k * k - 1) * norm;
            a2 = (1 - Math.sqrt(2) * k + k * k) * norm;
        }

        double filter(double value) {
            double next = value - a1 * p - a2 * q;
            double out = gain * (next + sign * p + q);
            q = p;
            p = next;
            return out;
        }
    }
}
