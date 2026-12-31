package ime.eevee;

import android.Manifest;
import android.content.Context;
import android.content.pm.PackageManager;
import android.hardware.display.DisplayManager;
import android.media.AudioManager;
import android.media.audiofx.Visualizer;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.view.Display;

import java.util.Arrays;
import java.util.concurrent.Executors;
import java.util.concurrent.ScheduledExecutorService;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicReference;
import java.util.function.Consumer;

/**
 * Session 0 observes Android's output mix. Never open a microphone, retain audio, or pass
 * frequency bins to program code. Native creation, sampling and release are serialized.
 */
final class BeatSpectrum implements AutoCloseable {
    private static final int FALLBACK_MS = 50;
    private static final String SILENT = empty("silent");
    private static final ScheduledExecutorService AUDIO = Executors.newSingleThreadScheduledExecutor();
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Consumer<String> sink;
    private final AtomicReference<String> latest = new AtomicReference<>();
    private final Runnable deliver = this::deliver;
    private long nextDelivery;
    private volatile int periodMs = FALLBACK_MS;
    private long nextSilence;
    private boolean started;
    private volatile boolean closed;
    private Source source; // audio thread only after start()

    BeatSpectrum(Context context, Consumer<String> onJson) {
        this(new Output(context.getApplicationContext()), onJson);
    }

    BeatSpectrum(Source source, Consumer<String> onJson) {
        this.source = source;
        sink = onJson;
    }

    void start() {
        if (started || closed) return;
        started = true;
        AUDIO.execute(this::poll);
    }

    @Override public void close() {
        if (closed) return;
        closed = true;
        main.removeCallbacks(deliver);
        latest.set(null);
        AUDIO.execute(this::release);
    }

    private void release() {
        Source old = source;
        source = null;
        if (old != null) {
            try { old.close(); } catch (RuntimeException | LinkageError ignored) { }
        }
    }

    private void poll() {
        if (closed || source == null) return;
        try {
            String frame = source.read();
            periodMs = source.periodMs();
            boolean quiet = SILENT.equals(frame);
            // Reannounce silence occasionally for new listeners sharing an active session.
            long now = SystemClock.uptimeMillis();
            if (!quiet || now >= nextSilence) {
                publish(frame);
                nextSilence = quiet ? now + 1000 : 0;
            }
            if (!closed) AUDIO.schedule(this::poll, quiet ? Math.max(150, periodMs) : periodMs, TimeUnit.MILLISECONDS);
        } catch (SecurityException denied) {
            release();
            publish(empty("permission"));
        } catch (RuntimeException | LinkageError unsupported) {
            release();
            publish(empty("unavailable"));
        }
    }

    private void publish(String json) {
        if (!closed && latest.getAndSet(json) == null) main.post(deliver);
    }

    // If the main thread stalls, drop stale frames instead of replaying a burst.
    private void deliver() {
        if (closed) return;
        long now = SystemClock.uptimeMillis();
        if (now < nextDelivery) {
            main.postAtTime(deliver, nextDelivery);
            return;
        }
        String json = latest.getAndSet(null);
        nextDelivery = now + periodMs;
        if (json != null) sink.accept(json);
    }

    interface Source {
        String read();
        default int periodMs() { return FALLBACK_MS; }
        void close();
    }

    // The platform reports its callback throughput in milliHertz. Use it as a polling
    // hint, avoiding repeated reads of the same spectrum between display frames.
    static int capturePeriod(int milliHz, float displayHz) {
        if (milliHz <= 0) return FALLBACK_MS;
        if (!Float.isFinite(displayHz) || displayHz < 1) displayHz = 60;
        double hz = Math.max(1d, Math.min(displayHz, milliHz / 1000d));
        return Math.max(5, (int)Math.ceil(1000d / hz));
    }

    static int captureSize(int min, int max, int rate, int period) {
        // Keep a bass-resolution window near 40 ms even at a high capture rate.
        // Oversized windows add onset latency. Accept vendor ranges up to 8192 bytes.
        int limit = Integer.highestOneBit(Math.min(8192, max));
        if (limit < min || limit < 2 || rate <= 0) throw new IllegalArgumentException();
        double target = Math.max(min, rate * .001 * Math.max(40, Math.min(100, period)));
        int size = 2;
        while (size < limit && (size < min || size * 1.5 < target)) size *= 2;
        return size;
    }

    private static final class Output implements Source {
        private final Context app;
        private final Bands bands = new Bands();
        private AudioManager audio;
        private Visualizer visualizer;
        private boolean enabledHere;
        private byte[] bins;
        private int sampleRate, period;

        Output(Context app) { this.app = app; }

        private void open() {
            audio = app.getSystemService(AudioManager.class);
            if (audio == null) throw new IllegalStateException();
            visualizer = new Visualizer(0);
            DisplayManager displays = app.getSystemService(DisplayManager.class);
            Display screen = displays == null ? null : displays.getDisplay(Display.DEFAULT_DISPLAY);
            try {
                period = capturePeriod(Visualizer.getMaxCaptureRate(), screen == null ? 60 : screen.getRefreshRate());
            } catch (RuntimeException | LinkageError unavailable) {
                period = FALLBACK_MS;
            }
            if (!visualizer.getEnabled()) {
                int[] range = Visualizer.getCaptureSizeRange();
                int hint;
                try { hint = visualizer.getSamplingRate() / 1000; }
                catch (IllegalStateException disabled) { hint = 0; }
                int size = captureSize(range[0], range[1], hint <= 0 ? 48000 : hint, period);
                if (visualizer.setCaptureSize(size) != Visualizer.SUCCESS
                        || visualizer.setEnabled(true) != Visualizer.SUCCESS) throw new IllegalStateException();
                enabledHere = true;
            }
            int size = visualizer.getCaptureSize();
            sampleRate = visualizer.getSamplingRate() / 1000; // milliHertz to Hz
            if (size < 2 || size > 8192 || sampleRate <= 0) throw new IllegalStateException();
            bins = new byte[size];
        }

        @Override public int periodMs() { return period; }

        @Override public String read() {
            if (app.checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED
                    || app.checkSelfPermission(Manifest.permission.MODIFY_AUDIO_SETTINGS) != PackageManager.PERMISSION_GRANTED)
                throw new SecurityException();
            if (visualizer == null) open();
            if (!audio.isMusicActive() || audio.isStreamMute(AudioManager.STREAM_MUSIC))
                return bands.silence();
            try {
                if (visualizer.getFft(bins) != Visualizer.SUCCESS) throw new IllegalStateException();
                return bands.analyze(bins, sampleRate, SystemClock.elapsedRealtime());
            } finally {
                Arrays.fill(bins, (byte) 0);
            }
        }

        @Override public void close() {
            if (visualizer == null) return;
            try {
                if (enabledHere) visualizer.setEnabled(false);
            } finally {
                visualizer.release();
            }
        }
    }

    private static String empty(String status) {
        return "{\"status\":\"" + status + "\",\"bass\":0,\"mid\":0,\"treble\":0,\"level\":0,\"beat\":0}";
    }

    static final class Bands {
        private double bass, mid, treble, level, beat;
        private double previous, flux;
        private long lastBeat = -200, lastSample = -1;

        String silence() {
            bass = mid = treble = level = beat = previous = flux = 0;
            lastSample = -1;
            return SILENT;
        }

        String analyze(byte[] fft, int hz, long now) {
            double low = 0, middle = 0, high = 0;
            // Android packs DC and the Nyquist endpoint into the first two bytes.
            for (int i = 2; i + 1 < fft.length; i += 2) {
                double frequency = (i / 2) * (double) hz / fft.length;
                if (frequency < 20 || frequency > 20000) continue;
                int re = fft[i], im = fft[i + 1];
                int power = Math.max(0, re * re + im * im - 2); // reject one-bit noise
                if (frequency < 250) low += power;
                else if (frequency < 2000) middle += power;
                else high += power;
            }
            if (low + middle + high == 0) return silence();
            double l = energy(low), m = energy(middle), h = energy(high);
            double elapsed = lastSample >= 0 && now > lastSample ? (now - lastSample) / 50d : 1;
            lastSample = now;
            bass = smooth(bass, l, elapsed);
            mid = smooth(mid, m, elapsed);
            treble = smooth(treble, h, elapsed);
            level = smooth(level, energy(low + middle + high), elapsed);
            // A beat is a transient above the running positive flux, not a fixed tempo.
            double drive = .60 * l + .25 * m + .15 * h;
            double rise = Math.max(0, drive - previous);
            if (rise > Math.max(.045, flux * 2.1) && now - lastBeat >= 180) {
                beat = Math.min(1, rise * 5);
                lastBeat = now;
            } else beat *= Math.pow(.62, elapsed);
            previous = drive;
            flux += (1 - Math.pow(.84, elapsed)) * (rise - flux);
            return "{\"status\":\"live\",\"bass\":" + rounded(bass) + ",\"mid\":" + rounded(mid)
                    + ",\"treble\":" + rounded(treble) + ",\"level\":" + rounded(level)
                    + ",\"beat\":" + rounded(beat) + "}";
        }

        private static double energy(double power) {
            return Math.min(1, Math.log1p(Math.sqrt(power) * .5) / Math.log(48));
        }

        private static double smooth(double previous, double next, double elapsed) {
            return previous + (next - previous) * (1 - Math.pow(next > previous ? .22 : .70, elapsed));
        }

        private static float rounded(double value) { return Math.round(value * 1000) / 1000f; }
    }
}
