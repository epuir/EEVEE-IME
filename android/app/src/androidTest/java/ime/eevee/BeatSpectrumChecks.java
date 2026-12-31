package ime.eevee;

import android.content.Context;
import android.content.ContextWrapper;
import android.content.pm.PackageManager;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;

import org.json.JSONObject;

import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.concurrent.atomic.AtomicReference;

/** Synthetic FFT bins and substitute sources only. Never enable a real audio session. */
final class BeatSpectrumChecks {
    private static final String[] LEVELS = {"bass", "mid", "treble", "level", "beat"};

    static void run(Context c) throws Exception {
        check(Looper.myLooper() != Looper.getMainLooper(), "run on instrumentation thread");
        check(BeatSpectrum.capturePeriod(20000, 120) == 50, "vendor callback rate");
        check(BeatSpectrum.capturePeriod(50000, 120) == 20, "faster capture");
        check(BeatSpectrum.capturePeriod(120000, 60) == 17, "match refresh");
        check(BeatSpectrum.capturePeriod(0, 60) == 50, "unknown callback rate");
        check(BeatSpectrum.captureSize(128, 1024, 48000, 50) == 1024, "vendor FFT cap");
        check(BeatSpectrum.captureSize(128, 8192, 48000, 50) == 2048, "latency budget");
        check(BeatSpectrum.captureSize(128, 8192, 96000, 50) == 4096, "high rate FFT");
        check(BeatSpectrum.captureSize(128, 32768, 192000, 50) == 8192, "bounded FFT");
        check(BeatSpectrum.captureSize(4096, 8192, 44100, 20) == 4096, "vendor FFT floor");
        for (int hz : new int[]{44100, 48000, 96000}) {
            for (int i = 0; i < 3; i++) {
                int bin = new int[]{2, 15, 120}[i];
                String json = new BeatSpectrum.Bands().analyze(tone(bin), hz, 0);
                JSONObject frame = validate(json, "live");
                for (int j = 0; j < 3; j++)
                    check(j == i ? frame.getDouble(LEVELS[j]) > .5 : frame.getDouble(LEVELS[j]) == 0,
                            "frequency " + bin + "@" + hz);
            }
        }
        BeatSpectrum.Bands bands = new BeatSpectrum.Bands();
        byte[] quiet = new byte[1024];
        quiet[0] = quiet[1] = 127; // skip DC and the Nyquist endpoint
        quiet[12] = -1;
        validate(bands.analyze(quiet, 48000, 0), "silent");
        JSONObject hit = validate(bands.analyze(tone(2), 48000, 50), "live");
        check(hit.getDouble("beat") > .7, "bass onset");
        JSONObject tail = validate(bands.analyze(tone(15), 48000, 100), "live");
        check(tail.getDouble("bass") > 0 && tail.getDouble("bass") < hit.getDouble("bass")
                && tail.getDouble("beat") < hit.getDouble("beat"), "smooth release");
        BeatSpectrum.Bands fast = new BeatSpectrum.Bands();
        fast.analyze(tone(2), 48000, 50);
        fast.analyze(tone(15), 48000, 75);
        JSONObject fastTail = validate(fast.analyze(tone(15), 48000, 100), "live");
        check(fastTail.getDouble("bass") == tail.getDouble("bass")
                && fastTail.getDouble("beat") == tail.getDouble("beat"), "time based envelope");
        check(validate(new BeatSpectrum.Bands().analyze(tone(400), 48000, 0), "live")
                .getDouble("treble") > 0, "upper band");
        validate(bands.analyze(quiet, 48000, 150), "silent");
        check(validate(bands.analyze(tone(2), 48000, 200), "live").getDouble("beat") == 0,
                "no duplicate within refractory period");
        validate(bands.silence(), "silent");
        check(validate(bands.analyze(tone(2), 48000, 250), "live").getDouble("beat") > .7,
                "next transient");
        for (int i = 0; i < 21; i++) bands.analyze(tone(2), 48000, 300 + i * 50);
        check(validate(bands.analyze(tone(2), 48000, 1400), "live").getDouble("beat") == 0,
                "sustained tone must not create a tempo");

        Handler main = new Handler(Looper.getMainLooper());
        CountDownLatch denied = new CountDownLatch(1);
        AtomicReference<String> result = new AtomicReference<>();
        Context blocked = new ContextWrapper(c) {
            @Override public Context getApplicationContext() { return this; }
            @Override public int checkSelfPermission(String permission) { return PackageManager.PERMISSION_DENIED; }
        };
        BeatSpectrum nodata = new BeatSpectrum(blocked, json -> {
            result.set(json);
            denied.countDown();
        });
        main.post(nodata::start);
        check(denied.await(4, TimeUnit.SECONDS), "permission callback");
        validate(result.get(), "permission");
        main.post(nodata::close);
        lifecycle(main, false);
        lifecycle(main, true);
    }

    private static void lifecycle(Handler main, boolean fail) throws Exception {
        CountDownLatch stopped = new CountDownLatch(1);
        AtomicReference<String> issue = new AtomicReference<>();
        AtomicInteger releases = new AtomicInteger();
        BeatSpectrum.Source fake = new BeatSpectrum.Source() {
            @Override public String read() {
                if (Looper.myLooper() == Looper.getMainLooper()) issue.set("main thread poll");
                if (fail) throw new IllegalStateException();
                return new BeatSpectrum.Bands().analyze(tone(2), 48000, 0);
            }

            @Override public void close() {
                if (Looper.myLooper() == Looper.getMainLooper()) issue.set("main thread release");
                releases.incrementAndGet();
                stopped.countDown();
            }
        };
        CountDownLatch frames = new CountDownLatch(fail ? 1 : 2);
        long[] last = {0};
        BeatSpectrum meter = new BeatSpectrum(fake, json -> {
            long now = SystemClock.uptimeMillis();
            if (Looper.myLooper() != Looper.getMainLooper()) issue.set("off-main callback");
            try { validate(json, fail ? "unavailable" : "live"); }
            catch (Exception | AssertionError e) { issue.set("bad frame " + json); }
            if (last[0] != 0 && now - last[0] < 48) issue.set("unthrottled frames");
            last[0] = now;
            frames.countDown();
        });
        main.post(() -> { meter.start(); meter.start(); });
        check(frames.await(4, TimeUnit.SECONDS), "missing callback");
        main.post(() -> { meter.close(); meter.close(); });
        check(stopped.await(4, TimeUnit.SECONDS), "resource release");
        check(releases.get() == 1, "duplicate release");
        check(issue.get() == null, issue.get());
    }

    private static byte[] tone(int bin) {
        byte[] fft = new byte[1024];
        fft[2 * bin + 1] = -90;
        return fft;
    }

    private static JSONObject validate(String json, String expected) throws Exception {
        JSONObject frame = new JSONObject(json);
        check(expected.equals(frame.getString("status")), "status " + expected);
        check(frame.length() == 6, "summary fields only");
        for (String key : LEVELS) {
            double value = frame.getDouble(key);
            check(value >= 0 && value <= 1, "bounds " + key);
            if (!expected.equals("live")) check(value == 0, "no synthetic signal");
        }
        return frame;
    }

    private static void check(boolean valid, String what) {
        if (!valid) throw new AssertionError("BeatSpectrum " + what);
    }
}
