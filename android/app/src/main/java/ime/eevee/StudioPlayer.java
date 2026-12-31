package ime.eevee;

import android.media.AudioAttributes;
import android.media.AudioFormat;
import android.media.AudioTrack;
import android.os.Process;

import java.util.concurrent.ArrayBlockingQueue;
import java.util.concurrent.Semaphore;
import java.util.concurrent.atomic.AtomicLong;

/** One native clock per audible arrangement. The sandbox never feeds the audio thread directly. */
final class StudioPlayer implements Runnable {
    static final int RATE = 48000;
    private static final int BLOCK = 480;
    private static final Semaphore outputs = new Semaphore(3);
    private static final AtomicLong frames = new AtomicLong();
    private final StudioMixer mixer;
    private final StudioScore score;
    private final ArrayBlockingQueue<Fader> changes = new ArrayBlockingQueue<>(64);
    private final Runnable ended;
    private volatile boolean cancelled;
    volatile float gain, peak;
    volatile double beat;
    volatile String error = "";
    private record Fader(String id, float gain, float pan, boolean mute) {}

    StudioPlayer(StudioScore score, StudioMixer mixer, double beat, float level, Runnable ended) {
        this.mixer = mixer;
        this.score = score;
        this.beat = beat;
        this.gain = level;
        this.ended = ended;
    }

    static long written() { return frames.get(); }
    void start() { new Thread(this, "EEVEE-Studio").start(); }
    void cancel() { cancelled = true; }
    void control(String id, float gain, float pan, boolean mute) {
        changes.offer(new Fader(id, gain, pan, mute));
    }

    @Override public void run() {
        if (!outputs.tryAcquire()) {
            error = "请先停止其他正在播放的编曲";
            ended.run();
            return;
        }
        AudioTrack track = null;
        try {
            if (cancelled) return;
            Process.setThreadPriority(Process.THREAD_PRIORITY_AUDIO);
            int min = AudioTrack.getMinBufferSize(RATE, AudioFormat.CHANNEL_OUT_STEREO,
                    AudioFormat.ENCODING_PCM_16BIT);
            track = new AudioTrack.Builder().setAudioAttributes(new AudioAttributes.Builder()
                    .setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build())
                    .setAudioFormat(new AudioFormat.Builder().setSampleRate(RATE)
                            .setChannelMask(AudioFormat.CHANNEL_OUT_STEREO)
                            .setEncoding(AudioFormat.ENCODING_PCM_16BIT).build())
                    .setBufferSizeInBytes(Math.max(min, BLOCK * 4 * 5))
                    .setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY)
                    .setTransferMode(AudioTrack.MODE_STREAM).build();
            float[] raw = new float[BLOCK * 2];
            short[] pcm = new short[BLOCK * 2];
            float volume = 0;
            track.play();
            while (!cancelled && mixer.active()) {
                for (Fader f; (f = changes.poll()) != null;)
                    mixer.control(f.id, f.gain, f.pan, f.mute);
                mixer.render(raw, BLOCK);
                float high = 0, target = gain, step = (target - volume) / BLOCK;
                for (int i = 0; i < raw.length; i++) {
                    if ((i & 1) == 0) volume += step;
                    float v = Math.max(-1f, Math.min(1f, raw[i]));
                    high = Math.max(high, Math.abs(v));
                    pcm[i] = (short) (32767 * v * volume);
                }
                volume = target;
                for (int offset = 0; offset < pcm.length && !cancelled;) {
                    int n = track.write(pcm, offset, pcm.length - offset, AudioTrack.WRITE_BLOCKING);
                    if (n <= 0) throw new IllegalStateException();
                    offset += n;
                }
                if (cancelled) break;
                peak = Math.max(high, peak * .91f);
                frames.addAndGet(BLOCK);
                beat = mixer.frame() * score.bpm / (RATE * 60.0);
            }
            if (!cancelled) track.stop();
        } catch (RuntimeException unavailable) {
            error = "音频输出不可用，请检查当前播放设备";
        } finally {
            if (track != null) {
                try {
                    if (cancelled) { track.pause(); track.flush(); }
                } catch (RuntimeException ignored) { /* Route already gone. */ }
                try { track.release(); } catch (RuntimeException ignored) { /* Device disconnected. */ }
            }
            outputs.release();
            ended.run();
        }
    }
}
